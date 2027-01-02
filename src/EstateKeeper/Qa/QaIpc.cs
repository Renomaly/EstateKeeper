// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Text.Json;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace EstateKeeper.Qa;

/// <summary>
/// The QA build's DalamudQA hooks, over Dalamud IPC (in-process only; nothing listens on the network):
/// <c>EstateKeeperQA.Qa.Snapshot</c> returns markers and read-only state as JSON,
/// <c>EstateKeeperQA.Qa.ReloadFixtures</c> reloads the simulated web answers and shopping scenarios from the QA folder,
/// <c>EstateKeeperQA.Qa.SimulateShopping</c> loads a shopping scenario (or "off"), and
/// <c>EstateKeeperQA.Qa.Command</c> uses one of this build's own controls or places its windows without the mouse
/// (<see cref="QaCommands"/>), moves the lottery on (<see cref="QaLottery"/>) or shows the build a placard's words, and <c>EstateKeeperQA.Qa.Replay</c> has the
/// real gardening code work through a recording of the game (<see cref="GardenReplay"/>). The Dev build has the snapshot and the commands (Dev/DevIpc.cs); a published build has none.
/// </summary>
internal sealed class QaIpc : IDisposable
{
    /// <summary>IPC name suffix for reloading fixtures.</summary>
    public const string ReloadFixturesSuffix = ".Qa.ReloadFixtures";

    /// <summary>IPC name suffix for loading a shopping scenario (or "off").</summary>
    public const string SimulateShoppingSuffix = ".Qa.SimulateShopping";

    /// <summary>IPC name suffix for playing a recording.</summary>
    public const string ReplaySuffix = ".Qa.Replay";

    private readonly ICallGateProvider<string> snapshot;
    private readonly ICallGateProvider<string> reload;
    private readonly ICallGateProvider<string, string> simulate;
    private readonly ICallGateProvider<string, string> command;
    private readonly ICallGateProvider<string, Func<Type, object>, Func<string, string[], string?>?> replay;

    public QaIpc(IDalamudPluginInterface pi, Func<object> state, Func<string, string> simulateShopping, Func<string, Window?> window, Func<string, bool> open, Func<QaCommandRequest, string?> pretend)
    {
        snapshot = pi.GetIpcProvider<string>(pi.InternalName + QaCommandDesk.SnapshotSuffix);
        snapshot.RegisterFunc(() => QaProbe.Snapshot(state()));
        reload = pi.GetIpcProvider<string>(pi.InternalName + ReloadFixturesSuffix);
        reload.RegisterFunc(Reload);
        simulate = pi.GetIpcProvider<string, string>(pi.InternalName + SimulateShoppingSuffix);
        simulate.RegisterFunc(name => JsonSerializer.Serialize(new { message = simulateShopping(name ?? string.Empty), active = ShoppingSimulation.Game.Scenario?.Name }));
        command = pi.GetIpcProvider<string, string>(pi.InternalName + QaCommandDesk.CommandSuffix);
        command.RegisterFunc(json => QaCommandDesk.Run(json, window, _ => QaMode.Halted, open, pretend));
        replay = pi.GetIpcProvider<string, Func<Type, object>, Func<string, string[], string?>?>(pi.InternalName + ReplaySuffix);
        replay.RegisterFunc(GardenReplay.Play);
    }

    public void Dispose()
    {
        snapshot.UnregisterFunc();
        reload.UnregisterFunc();
        simulate.UnregisterFunc();
        command.UnregisterFunc();
        replay.UnregisterFunc();
        QaProbe.Commands.SetBackground(false);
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
