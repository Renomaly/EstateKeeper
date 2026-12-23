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
/// (<see cref="QaCommands"/>). None exists in any other build.
/// </summary>
internal sealed class QaIpc : IDisposable
{
    /// <summary>IPC name suffix for the snapshot.</summary>
    public const string SnapshotSuffix = ".Qa.Snapshot";

    /// <summary>IPC name suffix for reloading fixtures.</summary>
    public const string ReloadFixturesSuffix = ".Qa.ReloadFixtures";

    /// <summary>IPC name suffix for loading a shopping scenario (or "off").</summary>
    public const string SimulateShoppingSuffix = ".Qa.SimulateShopping";

    /// <summary>IPC name suffix for test commands to this build's own controls and windows.</summary>
    public const string CommandSuffix = ".Qa.Command";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ICallGateProvider<string> snapshot;
    private readonly ICallGateProvider<string> reload;
    private readonly ICallGateProvider<string, string> simulate;
    private readonly ICallGateProvider<string, string> command;

    public QaIpc(IDalamudPluginInterface pi, Func<object> state, Func<string, string> simulateShopping, Func<string, Window?> window, Func<string, bool> open)
    {
        snapshot = pi.GetIpcProvider<string>(pi.InternalName + SnapshotSuffix);
        snapshot.RegisterFunc(() => QaProbe.Snapshot(state()));
        reload = pi.GetIpcProvider<string>(pi.InternalName + ReloadFixturesSuffix);
        reload.RegisterFunc(Reload);
        simulate = pi.GetIpcProvider<string, string>(pi.InternalName + SimulateShoppingSuffix);
        simulate.RegisterFunc(name => JsonSerializer.Serialize(new { message = simulateShopping(name ?? string.Empty), active = ShoppingSimulation.Game.Scenario?.Name }));
        command = pi.GetIpcProvider<string, string>(pi.InternalName + CommandSuffix);
        command.RegisterFunc(json => Run(json, window, open));
    }

    public void Dispose()
    {
        snapshot.UnregisterFunc();
        reload.UnregisterFunc();
        simulate.UnregisterFunc();
        command.UnregisterFunc();
        QaProbe.Commands.SetBackground(false);
    }

    private static string Run(string json, Func<string, Window?> window, Func<string, bool> open)
    {
        try
        {
            var request = QaCommandRequest.Parse(json ?? string.Empty);
            if (request.Op == "read" && QaMode.Halted is null)
            {
                // Read only, so it needs no background mode. The page asked for now is in a later answer.
                var asked = QaStage.Ask();
                return JsonSerializer.Serialize(new { accepted = true, seq = 0L, reason = (string?)null, asked, page = QaStage.Page }, Json);
            }

            var (seq, refused) = QaMode.Halted is { } halted ? (0, halted) : Do(request, window, open);
            if (refused is null)
            {
                Plugin.Log.Information($"QA MODE: test command {request.Op} {request.Id}");
            }

            return JsonSerializer.Serialize(new { accepted = refused is null, seq, reason = refused });
        }
        catch (JsonException)
        {
            return JsonSerializer.Serialize(new { accepted = false, seq = 0L, reason = "not a command" });
        }
    }

    private static (long Seq, string? Refused) Do(QaCommandRequest request, Func<string, Window?> window, Func<string, bool> open)
    {
        var commands = QaProbe.Commands;
        switch (request.Op)
        {
            case "background":
                if (request.On is not { } on)
                {
                    return (0, "say on or off");
                }

                commands.SetBackground(on);
                if (on && window("whats-new") is { } news)
                {
                    news.IsOpen = false; // It opened when the build loaded, over the page a test is about to check.
                }

                return (0, null);

            case "window":
                if (!commands.Background)
                {
                    return (0, "background mode is off");
                }

                if (window(request.Id ?? string.Empty) is not { } target)
                {
                    return (0, "no such window");
                }

                if (request.Width is null != request.Height is null
                    || request.Width is < QaWindows.MinSize or > QaWindows.MaxSize || request.Height is < QaWindows.MinSize or > QaWindows.MaxSize)
                {
                    return (0, $"give a width and a height from {QaWindows.MinSize} to {QaWindows.MaxSize}");
                }

                QaWindows.Place(target, request.Open, request.Width, request.Height);
                return (0, null);

            case "page":
                if (!commands.Background)
                {
                    return (0, "background mode is off");
                }

                return (0, open(request.Page ?? string.Empty) ? null : "no such page");

            case "scale":
                return commands.Background ? (0, QaStage.SetScale(request.Scale)) : (0, "background mode is off");

            case "click" or "hover" or "drag" or "scroll" or "leave":
                return commands.QueuePointer(new QaCommand(0, request.Op, request.Id ?? string.Empty, request.Text, false, 0)
                {
                    Window = request.Window, Nth = request.Nth, X = request.X, Y = request.Y, Dx = request.Dx, Dy = request.Dy,
                });

            default:
                return commands.Queue(request.Op ?? string.Empty, request.Id ?? string.Empty, request.Text, request.Submit);
        }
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
