using System.IO;
using System.Threading.Tasks;

namespace BossMod.Survival;

// keeps the running fight in memory, so that a death can be watched again even if nothing was being recorded
// it has to start with the fight: without the beginning, the module would be in the wrong phase and the radar would show the wrong mechanics
public sealed class DeathClips : IDisposable
{
    public const float Before = 15; // where to start watching
    private const float After = 3;
    private const int KeepFiles = 20;
    private const long MaxSize = 64 << 20;
    private const long BigEnemy = 10; // times the health of the player

    private readonly WorldState _ws;
    private readonly SurvivalConfig _config;
    private readonly ReplayManagementConfig _replayConfig;
    private readonly DirectoryInfo _directory;
    private readonly EventSubscriptions _subscriptions;
    private readonly List<Task> _writing = [];
    private MemoryStream? _memory;
    private ReplayRecorder? _recorder;
    private DateTime _finishAt;
    private Action<string>? _finished;

    public DeathClips(WorldState ws, ConfigRoot configRoot, DirectoryInfo directory)
    {
        _ws = ws;
        _config = configRoot.Get<SurvivalConfig>();
        _replayConfig = configRoot.Get<ReplayManagementConfig>();
        _directory = directory;
        _subscriptions = new(ws.CurrentZoneChanged.Subscribe(_ => Stop()));
    }

    public void Dispose()
    {
        Stop();
        _subscriptions.Dispose();
        Task.WaitAll([.. _writing], TimeSpan.FromSeconds(5));
    }

    public bool IsRunning => _recorder != null;

    public void Update()
    {
        _writing.RemoveAll(t => t.IsCompleted);
        if (_finishAt != default && _ws.CurrentTime >= _finishAt)
            Write();

        // the fight goes on without us; and dying ends it only after the last seconds are in
        var fighting = _finishAt != default || _ws.Party.WithoutSlot(true).Any(p => p.InCombat) && (IsRunning || IsWorthIt());
        if (!_config.RecordDeaths || !fighting || _memory?.Length > MaxSize)
            Stop();
        else
            _recorder ??= new(_ws, _memory = new(), _replayConfig.Anonymize);
    }

    // writing everything down takes time on every frame, and nobody watches a fight against a marmot again
    private bool IsWorthIt() => _ws.CurrentCFCID != 0
        || _ws.Party.Player() is { } player && _ws.Actors.Any(a => a.Type == ActorType.Enemy && !a.IsAlly && a.InCombat && a.HPMP.MaxHP >= player.HPMP.MaxHP * BigEnemy);

    // calls back with the path of the file as soon as it is there
    public void Keep(Action<string> finished)
    {
        if (_recorder == null)
            return;
        Write(); // the one before, if the player came back and died again at once
        _finishAt = _ws.FutureTime(After);
        _finished = finished;
    }

    private void Stop()
    {
        Write();
        _recorder?.Dispose();
        _recorder = null;
        _memory = null;
    }

    private void Write()
    {
        if (_finishAt == default)
            return;
        _finishAt = default;
        var finished = _finished;
        _finished = null;
        if (_recorder == null || _memory == null)
            return;

        var content = _recorder.Snapshot(_memory);
        var file = new FileInfo(Path.Combine(_directory.FullName, $"Death_{_ws.CurrentTime:yyyy_MM_dd_HH_mm_ss}.log"));
        _writing.Add(Task.Run(() =>
        {
            try
            {
                _directory.Create();
                File.WriteAllBytes(file.FullName, content);
                foreach (var old in _directory.GetFiles("Death_*.log").OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(KeepFiles))
                    old.Delete();
                finished?.Invoke(file.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Service.Log($"[DeathClips] Could not save {file.Name}: {ex.Message}");
            }
        }));
    }
}
