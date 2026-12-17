// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace EstateKeeper.Qa;

/// <summary>
/// The QA build's two DalamudQA hooks, over Dalamud IPC (in-process only; nothing listens on the network):
/// <c>EstateKeeperQA.Qa.Snapshot</c> returns markers and read-only state as JSON, and
/// <c>EstateKeeperQA.Qa.ReloadFixtures</c> reloads the simulated web answers from the QA folder. Neither exists in
/// any other build.
/// </summary>
internal sealed class QaIpc : IDisposable
{
    /// <summary>IPC name suffix for the snapshot.</summary>
    public const string SnapshotSuffix = ".Qa.Snapshot";

    /// <summary>IPC name suffix for reloading fixtures.</summary>
    public const string ReloadFixturesSuffix = ".Qa.ReloadFixtures";

    private readonly ICallGateProvider<string> snapshot;
    private readonly ICallGateProvider<string> reload;

    public QaIpc(IDalamudPluginInterface pi, Func<object> state)
    {
        snapshot = pi.GetIpcProvider<string>(pi.InternalName + SnapshotSuffix);
        snapshot.RegisterFunc(() => QaProbe.Snapshot(state()));
        reload = pi.GetIpcProvider<string>(pi.InternalName + ReloadFixturesSuffix);
        reload.RegisterFunc(Reload);
    }

    public void Dispose()
    {
        snapshot.UnregisterFunc();
        reload.UnregisterFunc();
    }

    private static string Reload()
    {
        try
        {
            var loaded = QaMode.LoadFixtures();
            Plugin.Log.Information($"QA MODE: reloaded {loaded} simulated web answers from {QaMode.FixtureFiles.Count} fixture file(s).");
            return JsonSerializer.Serialize(new { loaded, files = QaMode.FixtureFiles });
        }
        catch (Exception e)
        {
            Plugin.Log.Warning($"QA MODE: fixtures not loaded ({e.GetType().Name}); no simulated web answers are active.");
            return JsonSerializer.Serialize(new { loaded = 0, error = e.GetType().Name + ": " + e.Message });
        }
    }
}
#endif
