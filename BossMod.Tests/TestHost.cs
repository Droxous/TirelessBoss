using System.Reflection;
using System.Runtime.Loader;

namespace BossMod.Tests;

// the plugin refers to assemblies that Dalamud provides in the game; for the tests they come from the same place the build takes them from
[TestClass]
public static class TestHost
{
    [AssemblyInitialize]
    public static void Initialize(TestContext _)
    {
        var dalamud = Environment.GetEnvironmentVariable("DALAMUD_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher", "addon", "Hooks", "dev");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var path = Path.Combine(dalamud, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        SetUpServices();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void SetUpServices()
    {
        Service.IsMock = true;
        Service.Config = new ConfigRoot(new FileInfo(Path.Combine(Path.GetTempPath(), "tireless-boss-tests-no-such-file.json")));
        Service.Config.Reload([], [typeof(Service).Assembly]);
    }
}
