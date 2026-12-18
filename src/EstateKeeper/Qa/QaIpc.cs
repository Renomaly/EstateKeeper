// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace EstateKeeper.Qa;

/// <summary>
/// The QA build's DalamudQA hooks, over Dalamud IPC (in-process only; nothing listens on the network):
/// <c>EstateKeeperQA.Qa.Snapshot</c> returns markers and read-only state as JSON, and
/// <c>EstateKeeperQA.Qa.ReloadFixtures</c> reloads the simulated web answers and shopping scenarios from the QA folder,
/// and <c>EstateKeeperQA.Qa.SimulateShopping</c> loads a shopping scenario (or "off"). None exists in any other build.
/// </summary>
internal sealed class QaIpc : IDisposable
{
    /// <summary>IPC name suffix for the snapshot.</summary>
    public const string SnapshotSuffix = ".Qa.Snapshot";

    /// <summary>IPC name suffix for reloading fixtures.</summary>
    public const string ReloadFixturesSuffix = ".Qa.ReloadFixtures";

    /// <summary>IPC name suffix for loading a shopping scenario (or "off").</summary>
    public const string SimulateShoppingSuffix = ".Qa.SimulateShopping";

    private readonly ICallGateProvider<string> snapshot;
    private readonly ICallGateProvider<string> reload;
    private readonly ICallGateProvider<string, string> simulate;

    public QaIpc(IDalamudPluginInterface pi, Func<object> state, Func<string, string> simulateShopping)
    {
        snapshot = pi.GetIpcProvider<string>(pi.InternalName + SnapshotSuffix);
        snapshot.RegisterFunc(() => QaProbe.Snapshot(state()));
        reload = pi.GetIpcProvider<string>(pi.InternalName + ReloadFixturesSuffix);
        reload.RegisterFunc(Reload);
        simulate = pi.GetIpcProvider<string, string>(pi.InternalName + SimulateShoppingSuffix);
        simulate.RegisterFunc(name => JsonSerializer.Serialize(new { message = simulateShopping(name ?? string.Empty), active = ShoppingSimulation.Game.Scenario?.Name }));
    }

    public void Dispose()
    {
        snapshot.UnregisterFunc();
        reload.UnregisterFunc();
        simulate.UnregisterFunc();
    }

    private static string Reload()
    {
        try
        {
            var loaded = QaMode.LoadFixtures();
            Plugin.Log.Information($"QA MODE: reloaded {loaded} simulated web answers from {QaMode.FixtureFiles.Count} fixture file(s).");
            return JsonSerializer.Serialize(new { loaded, files = QaMode.FixtureFiles, scenarios = ShoppingSimulation.Available, scenarioError = QaMode.ScenarioError });
        }
        catch (Exception e)
        {
            Plugin.Log.Warning($"QA MODE: fixtures not loaded ({e.GetType().Name}); no simulated web answers are active.");
            return JsonSerializer.Serialize(new { loaded = 0, error = e.GetType().Name + ": " + e.Message });
        }
    }
}
#endif
