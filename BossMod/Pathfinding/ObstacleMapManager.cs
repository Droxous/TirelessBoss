using Autofac.Features.AttributeFilters;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace BossMod.Pathfinding;

public sealed class ObstacleMapManager : IDisposable
{
    public readonly record struct BitmapQuality(
        float BlockedFraction, // amount of cells blocked (higher = less navigable)
        float LargestPassableComponentFraction, // amount of valid cells clustered in one area (higher = more navigable)
        float TinyPassableComponentFraction, // amount of valid cells in tiny clusters (higher = more fragmented)
        float SpeckleFraction, // amount of isolated cells with no neighbors of the same type (higher = noiser)
        int PassableComponents // count of passable regions (higher = more fragmented)
    );

    public readonly WorldState World;
    public readonly ObstacleMapDatabase Database = new();
    private readonly DeveloperConfig _config = Service.Config.Get<DeveloperConfig>();
    private readonly EventSubscriptions _subscriptions;
    private readonly List<(ObstacleMapDatabase.Entry entry, Bitmap data)> _entries = [];
    private readonly Lock _tempMapLock = new();
    private readonly Lock _resetLock = new();
    private (ObstacleMapDatabase.Entry entry, Bitmap data)? _tempMap;
    private Task? _generationTask;
    private Vector3? _offGround; // where no map could be made, because nobody can stand there

    public readonly DirectoryInfo UserRoot;
    public readonly FileInfo UserList;

    public readonly string SourceRoot;

    public ObstacleMapManager(WorldState ws)
    {
        World = ws;
        _subscriptions = new(
            _config.Modified.Subscribe(ReloadDatabase),
            ws.CurrentZoneChanged.Subscribe(op => LoadMaps(op.Zone, op.CFCID))
        );

        UserRoot = Service.BitmapDirectory;
        SourceRoot = _config.MapSourcePath;
        UserList = new(Path.Join(UserRoot.FullName, "maplist.json"));
        Directory.CreateDirectory(UserRoot.FullName);

        ReloadDatabase();
    }

    public void Dispose()
    {
        ClearTempMap();
        _subscriptions.Dispose();
    }

    public string SourceFilename(string filename) => Path.Join(SourceRoot, filename);
    public string GeneratedFilename(string filename) => Path.Join(UserRoot.FullName, filename);
    public string EntryFilename(ObstacleMapDatabase.Entry e) => e.Embedded ? SourceFilename(e.Filename) : GeneratedFilename(e.Filename);

    public void ClearGenerated()
    {
        lock (_resetLock)
        {
            if (UserRoot.Exists)
            {
                UserRoot.Delete(true);
                UserRoot.Create();
            }
            ReloadDatabase();
        }
    }

    public (ObstacleMapDatabase.Entry? entry, Bitmap? data) Find(Vector3 pos)
    {
        (ObstacleMapDatabase.Entry entry, Bitmap data)? found = null;
        lock (_tempMapLock)
        {
            if (_tempMap is { } temp && temp.entry.Contains(pos))
                found = temp;
        }
        if (found is { } own && !IsDeepInWall(own.entry, own.data, pos))
            return own;
        // the boxes of rooms next to each other overlap, and only one of the maps knows the ground here
        foreach (var e in _entries)
        {
            if (!e.entry.Contains(pos))
                continue;
            if (!IsDeepInWall(e.entry, e.data, pos))
                return e;
            found ??= e;
        }
        return found ?? default;
    }

    // whoever stands there stands on ground that this map doesn't know
    public static bool IsDeepInWall(ObstacleMapDatabase.Entry entry, Bitmap data, Vector3 pos)
    {
        var cell = ((new WPos(pos.XZ()) - entry.Origin) / data.PixelSize).Floor();
        var (x, y) = ((int)cell.X, (int)cell.Z);
        return x >= 0 && y >= 0 && x < data.Width && y < data.Height && data[x, y] && (x == 0 || data[x - 1, y]) && (y == 0 || data[x, y - 1]) && (x == data.Width - 1 || data[x + 1, y]) && (y == data.Height - 1 || data[x, y + 1]);
    }

    public uint ZoneKey(ushort zoneId, ushort cfcId) => ((uint)zoneId << 16) | cfcId;
    public uint CurrentKey() => ZoneKey(World.CurrentZone, World.CurrentCFCID);
    public TaskStatus GenerationStatus => _generationTask?.Status ?? TaskStatus.RanToCompletion;
    public bool IsOffGround(Vector3 pos) => _offGround is { } off && (off - pos).LengthSquared() < 9;
    public bool HasTempMap()
    {
        lock (_tempMapLock)
            return _tempMap != null;
    }

    public (string Filename, int Width, int Height)? TempMapMeta
    {
        get
        {
            lock (_tempMapLock)
                return _tempMap is { } t ? (t.entry.Filename, t.data.Width, t.data.Height) : null;
        }
    }

    public bool TryCloneTempMap([NotNullWhen(true)] out ObstacleMapDatabase.Entry? entry, [NotNullWhen(true)] out Bitmap? bitmap)
    {
        lock (_tempMapLock)
        {
            if (_tempMap is not { } t)
            {
                entry = null;
                bitmap = null;
                return false;
            }

            entry = new ObstacleMapDatabase.Entry(t.entry.MinBounds, t.entry.MaxBounds, t.entry.Origin, t.entry.ViewWidth, t.entry.ViewHeight, t.entry.Filename);
            bitmap = t.data.Clone();
            return true;
        }
    }

    public static BitmapQuality EvaluateBitmapQuality(Bitmap bitmap)
    {
        var totalCells = bitmap.Width * bitmap.Height;
        if (totalCells <= 0)
            return new(1, 0, 1, 0, 0);

        var blockedCells = 0;
        for (var y = 0; y < bitmap.Height; ++y)
            for (var x = 0; x < bitmap.Width; ++x)
                if (bitmap[x, y])
                    ++blockedCells;

        var passableCells = totalCells - blockedCells;
        var blockedFraction = (float)blockedCells / totalCells;
        if (passableCells <= 0)
            return new(blockedFraction, 0, 1, 0, 0);

        var visited = new bool[totalCells];
        var queue = new Queue<int>();
        var passableClusters = 0;
        var largestCluster = 0;
        var tinyPassableClusters = 0;
        var tinyThreshold = Math.Max(8, totalCells / 500); // ~0.2% map area

        int toIndex(int x, int y) => y * bitmap.Width + x;

        for (var y = 0; y < bitmap.Height; ++y)
        {
            for (var x = 0; x < bitmap.Width; ++x)
            {
                if (bitmap[x, y])
                    continue; // blocked

                var start = toIndex(x, y);
                if (visited[start])
                    continue;

                ++passableClusters;
                visited[start] = true;
                queue.Enqueue(start);
                var clusterSize = 0;

                while (queue.Count > 0)
                {
                    var idx = queue.Dequeue();
                    var cy = idx / bitmap.Width;
                    var cx = idx - cy * bitmap.Width;
                    ++clusterSize;

                    if (cx > 0)
                    {
                        var n = idx - 1;
                        if (!visited[n] && !bitmap[cx - 1, cy])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }
                    if (cx + 1 < bitmap.Width)
                    {
                        var n = idx + 1;
                        if (!visited[n] && !bitmap[cx + 1, cy])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }
                    if (cy > 0)
                    {
                        var n = idx - bitmap.Width;
                        if (!visited[n] && !bitmap[cx, cy - 1])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }
                    if (cy + 1 < bitmap.Height)
                    {
                        var n = idx + bitmap.Width;
                        if (!visited[n] && !bitmap[cx, cy + 1])
                        {
                            visited[n] = true;
                            queue.Enqueue(n);
                        }
                    }
                }

                largestCluster = Math.Max(largestCluster, clusterSize);
                if (clusterSize <= tinyThreshold)
                    tinyPassableClusters += clusterSize;
            }
        }

        var isolatedCells = 0;
        for (var y = 0; y < bitmap.Height; ++y)
        {
            for (var x = 0; x < bitmap.Width; ++x)
            {
                var v = bitmap[x, y];
                var hasNeighbor = false;
                var hasSameNeighbor = false;

                if (x > 0)
                {
                    hasNeighbor = true;
                    hasSameNeighbor |= bitmap[x - 1, y] == v;
                }
                if (x + 1 < bitmap.Width)
                {
                    hasNeighbor = true;
                    hasSameNeighbor |= bitmap[x + 1, y] == v;
                }
                if (y > 0)
                {
                    hasNeighbor = true;
                    hasSameNeighbor |= bitmap[x, y - 1] == v;
                }
                if (y + 1 < bitmap.Height)
                {
                    hasNeighbor = true;
                    hasSameNeighbor |= bitmap[x, y + 1] == v;
                }

                if (hasNeighbor && !hasSameNeighbor)
                    ++isolatedCells;
            }
        }

        var largestPassableComponentFraction = (float)largestCluster / passableCells;
        var tinyPassableComponentFraction = (float)tinyPassableClusters / passableCells;
        var speckleFraction = (float)isolatedCells / totalCells;

        return new(blockedFraction, largestPassableComponentFraction, tinyPassableComponentFraction, speckleFraction, passableClusters);
    }

    public BitmapQuality? EvaluateTempMapQuality()
    {
        lock (_tempMapLock)
            return _tempMap is { } t ? EvaluateBitmapQuality(t.data) : null;
    }

    public void ReloadDatabase()
    {
        Database.Entries.Clear();
        try
        {
            using var builtin = GetEmbeddedResource("maplist.json");
            Database.Load(builtin, true);
        }
        catch (Exception ex)
        {
            Service.Log($"Failed to load obstacle database: {ex}");
            Database.Entries.Clear();
        }

        try
        {
            if (File.Exists(UserList.FullName))
            {
                using var user = UserList.OpenShareable();
                Database.Load(user, false);
            }
        }
        catch (Exception ex)
        {
            // the maps that come with the plugin still work, and the others are made again
            Service.Log($"Failed to load the list of generated obstacle maps: {ex}");
        }

        LoadMaps(World.CurrentZone, World.CurrentCFCID);
    }

    public void SaveDatabase(bool local)
    {
        if (local)
            Database.Save(Path.Join(_config.MapSourcePath, "maplist.json"), true);
        Database.Save(UserList.FullName, false);
        LoadMaps(World.CurrentZone, World.CurrentCFCID);
    }

    private void LoadMaps(ushort zoneId, ushort cfcId)
    {
        ClearTempMap();
        _entries.Clear();
        _offGround = null;
        // what went wrong in the last zone says nothing about this one
        if (_generationTask is { IsCompleted: true })
            _generationTask = null;
        if (Database.Entries.TryGetValue(ZoneKey(zoneId, cfcId), out var entries))
        {
            foreach (var e in entries)
            {
                try
                {
                    using var eStream = e.Embedded
                        ? (Service.IsDev && SourceRoot.Length > 0
                            ? File.OpenRead(Path.Join(SourceRoot, e.Filename))
                            : GetEmbeddedResource(e.Filename))
                        : File.OpenRead(Path.Join(UserRoot.FullName, e.Filename));
                    var bitmap = new Bitmap(eStream);
                    _entries.Add((e, bitmap));
                }
                catch (Exception ex)
                {
                    Service.Log($"Failed to load map {e.Filename} from {(e.Embedded ? "manifest" : UserRoot)} for {zoneId}.{cfcId}: {ex}");
                }
            }
        }
    }

    // vnavmesh makes complete maps itself. Tireless Navigation answers for it too, but not this call; it tells the height of the ground instead
    private ICallGateSubscriber<Vector3, string, float, Vector3, Vector3, (Vector3, Vector3)> BuildBitmap => field ??= Service.PluginInterface.GetIpcSubscriber<Vector3, string, float, Vector3, Vector3, (Vector3, Vector3)>("vnavmesh.Nav.BuildBitmapBounded");
    private ICallGateSubscriber<Vector3, float, float, CancellationToken, Task<(Vector2 Origin, int Size, float[] Heights)?>> GetGrid => field ??= Service.PluginInterface.GetIpcSubscriber<Vector3, float, float, CancellationToken, Task<(Vector2 Origin, int Size, float[] Heights)?>>("MappingTheRealm.GetWalkableGrid");
    private ICallGateSubscriber<Vector3, float, float, float, CancellationToken, Task<(Vector2 Origin, int Size, float[] Heights)?>> GetTurnedGrid => field ??= Service.PluginInterface.GetIpcSubscriber<Vector3, float, float, float, CancellationToken, Task<(Vector2 Origin, int Size, float[] Heights)?>>("MappingTheRealm.GetWalkableGrid");
    public bool UsesTirelessNavigation => !BuildBitmap.HasFunction && GetGrid.HasFunction;

    // since Tireless Navigation 2.12 the grid can be turned, which older versions don't know
    private Task<(Vector2 Origin, int Size, float[] Heights)?> AskForGrid(Vector3 center, float radius)
    {
        try
        {
            return GetTurnedGrid.InvokeFunc(center, radius, WalkableMap.CellSize, 0, CancellationToken.None);
        }
        catch (IpcLengthMismatchError)
        {
            return GetGrid.InvokeFunc(center, radius, WalkableMap.CellSize, CancellationToken.None);
        }
    }

    public bool GenerateMap(Vector3 centerWorld, float radius, bool writeToFile, bool insertAtFront)
    {
        if (_resetLock.IsHeldByCurrentThread)
            return false;

        if (_generationTask is { IsFaulted: true })
        {
            var exc = _generationTask.Exception;
            _generationTask = null;
            throw exc;
        }
        if (_generationTask is { IsCompleted: false })
            return false;

        if (UsesTirelessNavigation)
        {
            _generationTask = GenerateFromNavigation(centerWorld, radius, writeToFile, insertAtFront);
            return true;
        }

        _generationTask = Service.Framework.RunOnTick(() =>
        {
            var minBounds = new Vector3(centerWorld.X - radius, -1024, centerWorld.Z - radius);
            var maxBounds = new Vector3(centerWorld.X + radius, 1024, centerWorld.Z + radius);
            var pixelSize = 0.5f;
            var filename = writeToFile ? GeneratePersistentMapName() : Path.GetRandomFileName() + ".bmp";
            var fullPath = writeToFile ? Path.Join(UserRoot.FullName, filename) : Path.Combine(Path.GetTempPath(), filename);

            try
            {
                var (actualMin, actualMax) = BuildBitmap.InvokeFunc(centerWorld, fullPath, pixelSize, minBounds, maxBounds);

                using var stream = File.OpenRead(fullPath);
                // make y bounds permissive for jumping + bits of terrain that are slightly lower than the rasterized mesh
                var min = new Vector3(actualMin.X, actualMin.Y - 4, actualMin.Z);
                var max = new Vector3(actualMax.X, actualMax.Y + 6, actualMax.Z);
                Service.Log($"generating mesh with bounds {actualMin} <-> {actualMax}");
                var vw = Math.Min(60, (int)(max.X - min.X));
                var vh = Math.Min(60, (int)(max.Z - min.Z));
                var entry = new ObstacleMapDatabase.Entry(min, max, new(actualMin.XZ()), vw, vh, filename);
                var bitmap = new Bitmap(stream);
                AddMap(entry, bitmap, writeToFile, insertAtFront);
            }
            catch (Exception ex)
            {
                Service.Log($"Obstacle map generation failed: {ex}");
                throw;
            }
            finally
            {
                if (!writeToFile)
                {
                    try
                    {
                        File.Delete(fullPath);
                    }
                    catch (Exception ex)
                    {
                        Service.Log($"Failed to delete temporary obstacle map '{fullPath}': {ex}");
                    }
                }
            }
        }, delayTicks: 1);
        return true;
    }

    private async Task GenerateFromNavigation(Vector3 centerWorld, float radius, bool writeToFile, bool insertAtFront)
    {
        try
        {
            var key = CurrentKey();
            var name = writeToFile ? GeneratePersistentMapName() : Path.GetRandomFileName() + ".bmp";
            var gridRadius = Math.Min(radius, WalkableMap.MaxRadius);
            var grid = await Service.Framework.RunOnTick(() => AskForGrid(centerWorld, gridRadius), delayTicks: 1).ConfigureAwait(false);
            if (grid is not { } g)
                return; // its map of the zone isn't ready yet

            var margin = radius > gridRadius || !writeToFile ? WalkableMap.Margin : 0;
            var map = await Task.Run(() =>
            {
                var built = WalkableMap.Build(g.Origin, g.Size, g.Heights, centerWorld, margin, name);
                if (writeToFile)
                    built?.Data.Save(GeneratedFilename(name));
                return built;
            }).ConfigureAwait(false);

            await Service.Framework.RunOnTick(() =>
            {
                if (CurrentKey() != key)
                {
                    if (writeToFile && map != null)
                        File.Delete(GeneratedFilename(name));
                    return;
                }
                if (map is not { } m)
                {
                    _offGround = centerWorld;
                    return;
                }
                Service.Log($"obstacle map from Tireless Navigation with bounds {m.Entry.MinBounds} <-> {m.Entry.MaxBounds}");
                AddMap(m.Entry, m.Data, writeToFile, insertAtFront);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Service.Log($"Obstacle map generation failed: {ex}");
            throw;
        }
    }

    private void AddMap(ObstacleMapDatabase.Entry entry, Bitmap bitmap, bool writeToFile, bool insertAtFront)
    {
        if (writeToFile)
        {
            // reading all the others again would take longer with every new one
            var entryList = Database.Entries.GetOrAdd(CurrentKey());
            entryList.Insert(insertAtFront ? 0 : entryList.Count, entry);
            _entries.Insert(insertAtFront ? 0 : _entries.Count, (entry, bitmap));
            Database.Save(UserList.FullName, false);
            ClearTempMap();
        }
        else
        {
            lock (_tempMapLock)
            {
                _tempMap = (entry, bitmap);
            }
        }
    }

    public bool ClearTempMap()
    {
        lock (_tempMapLock)
        {
            var has = _tempMap != null;
            _tempMap = null;
            return has;
        }
    }

    private string GeneratePersistentMapName()
    {
        for (var i = 1; ; ++i)
        {
            if (i > 100)
                throw new InvalidOperationException($"More than 100 bitmaps have been generated for {World.CurrentZone}.{World.CurrentCFCID}, this means something is wrong!");

            var name = $"{World.CurrentZone}.{World.CurrentCFCID}.auto.{i}.bmp";
            if (!File.Exists(GeneratedFilename(name)))
                return name;
        }
    }

    private Stream GetEmbeddedResource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream($"BossMod.Pathfinding.ObstacleMaps.{name}") ?? throw new InvalidDataException($"Missing embedded resource {name}");
}
