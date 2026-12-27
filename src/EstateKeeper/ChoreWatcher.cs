using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using EstateKeeper.Core.Estates;

namespace EstateKeeper;

/// <summary>
/// Ticks a home's chores when the player does them (Renomaly, 2026-12-27). It listens for the game's own messages and for
/// the windows the player opens. Read-only: it never opens a window, talks to anyone or sends anything.
/// </summary>
internal sealed class ChoreWatcher : IDisposable
{
    private const string MailWindow = "LetterList";
    private const string RetainersWindow = "RetainerList";

    private readonly Plugin plugin;

    public ChoreWatcher(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, MailWindow, OnMail);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, RetainersWindow, OnRetainers);
    }

    public void Dispose()
    {
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, MailWindow, OnMail);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, RetainersWindow, OnRetainers);
    }

    /// <summary>Ticks the chores this was the work of.</summary>
    /// <param name="work">What the player did.</param>
    /// <param name="here">The home they did it at, for work that is done at one home.</param>
    internal void Did(ChoreWork work, Estate? here)
    {
        if (work == ChoreWork.None || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId is not (> 0 and var me))
        {
            return;
        }

        IEnumerable<Estate> homes = ChoreTicks.AtHome(work) ? here is null ? [] : [here] : plugin.Store.Estates.HomesOf(me);
        if (ChoreTicks.Seen(homes, work, DateTimeOffset.UtcNow))
        {
            Plugin.Log.Information($"Chores: saw {work}, and noted it.");
            plugin.Store.Save();
        }
    }

    private static Estate? Here(EstateBook estates)
    {
        if ((EstateTracker.HomeInside() ?? EstateTracker.PlotOutside()) is { } at)
        {
            return estates.HomeAt(at.World, at.Address);
        }

        // An apartment building's stable stands in the ward, on no plot.
        return EstateTracker.WardOutside() is { } ward ? estates.ApartmentIn(ward.World, ward.District, ward.Ward, Plugin.PlayerState.ContentId) : null;
    }

    private void OnLogMessage(ILogMessage message)
    {
        // The game has a message for nearly everything, so most of them end here.
        if (ChoreTicks.OfMessage(message.LogMessageId) is var work && work != ChoreWork.None)
        {
            Did(work, Here(plugin.Store.Estates));
        }
    }

    private void OnMail(AddonEvent type, AddonArgs args) => Did(ChoreWork.Mail, null);

    private void OnRetainers(AddonEvent type, AddonArgs args)
    {
        // A shopping run opens them for its own purchases, which isn't the player looking after them.
        if (!plugin.ShoppingBusy)
        {
            Did(ChoreWork.Retainers, null);
        }
    }
}
