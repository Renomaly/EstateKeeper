// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace EstateKeeper.Dev;

/// <summary>
/// The Dev build's DalamudQA hooks, over Dalamud IPC (in-process only): the same snapshot and commands as the QA build,
/// but here a shopping run really buys and travels. Commands are only taken within <see cref="RealRunLimit"/>.
/// </summary>
internal sealed class DevIpc : IDisposable
{
    private readonly ICallGateProvider<string> snapshot;
    private readonly ICallGateProvider<string, string> command;
    private readonly RealRunLimit limit;
    private readonly string folder;
    private readonly Func<bool> running;
    private readonly Action<string> stopRun;

    public DevIpc(IDalamudPluginInterface pi, RealRunLimit limit, Func<object> state, Func<string, Window?> window, Func<bool> running, Action<string> stopRun)
    {
        this.limit = limit;
        this.running = running;
        this.stopRun = stopRun;
        folder = pi.GetPluginConfigDirectory();
        snapshot = pi.GetIpcProvider<string>(pi.InternalName + Qa.QaCommandDesk.SnapshotSuffix);
        snapshot.RegisterFunc(() => Qa.QaProbe.Snapshot(state()));
        command = pi.GetIpcProvider<string, string>(pi.InternalName + Qa.QaCommandDesk.CommandSuffix);
        command.RegisterFunc(json => Qa.QaCommandDesk.Run(json, window, Refuse));
    }

    public void Dispose()
    {
        snapshot.UnregisterFunc();
        command.UnregisterFunc();
        Qa.QaProbe.Commands.SetBackground(false);
        limit.TurnOff();
    }

    // What a small shopping run needs, and nothing else: the QA build names every page's controls, and here they act on
    // the player's own Dev data. Turning automatic shopping on stays the player's.
    private static readonly string[] Areas = ["places.", "list-views.", "side-list.", "new-list-popup.", "buy-search.", "quick-buy.", "buy.", "plan.", "shopping.", "shopping-run."];
    private static readonly string[] Names = ["list-menu.delete", "question.Delete"];

    /// <summary>Whether a real run may use a control.</summary>
    /// <param name="id">Its stable name.</param>
    internal static bool MayUse(string? id) => id is not null
        && (Names.Contains(id) || Areas.Any(a => id.StartsWith(a, StringComparison.Ordinal)));

    private string? Refuse(Qa.QaCommandRequest request) => Refuse(request, limit, () => RealRunLimit.Load(folder), running(), stopRun);

    /// <summary>Why the Dev build won't take a command, or null. Turning commands off also stops the run they started.</summary>
    internal static string? Refuse(Qa.QaCommandRequest request, RealRunLimit limit, Func<RealRunLimit.Settings?> load, bool running, Action<string> stopRun)
    {
        if (request is { Op: "background", On: false })
        {
            // Also how an emergency stop or a test tool that died ends a run: nothing keeps buying unattended.
            limit.TurnOff();
            if (running && limit.RunLimited)
            {
                stopRun("the test session ended");
            }

            return null;
        }

        if (request is { Op: "background", On: true })
        {
            return limit.TurnOn(load(), running);
        }

        if (!limit.On)
        {
            return "background mode is off";
        }

        return limit.WrongCharacter() ?? (request.Op is "press" or "text" or "show" && !MayUse(request.Id) ? "the Dev build doesn't take that name" : null);
    }
}
#endif
