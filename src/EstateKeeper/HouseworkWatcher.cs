using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using EstateKeeper.Core.Estates;

namespace EstateKeeper;

/// <summary>
/// Sees what the player does for their homes, and tells whoever listens (Renomaly, 2026-12-27). It goes by the game's own
/// messages, the windows the player opens and the home they walk into. Read-only: it never opens a window, talks to anyone
/// or sends anything. What the work means is up to the listener: see <see cref="ChoreKeeper"/>.
/// </summary>
internal sealed class HouseworkWatcher : IDisposable
{
    private const string MailWindow = "LetterList";
    private const string RetainersWindow = "RetainerList";

    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(5);

    private readonly Plugin plugin;
    private DateTimeOffset nextLook = DateTimeOffset.MinValue;

    // The home the player is inside, so that a visit counts once.
    private Guid? inside;

    public HouseworkWatcher(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, MailWindow, OnMail);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, RetainersWindow, OnRetainers);
    }

    /// <summary>Raised when the player has done something for one or more of their homes.</summary>
    public event Action<HouseworkSeen>? Seen;

    public void Dispose()
    {
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, MailWindow, OnMail);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, RetainersWindow, OnRetainers);
    }

    /// <summary>Notices when the player walks into one of their homes.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (now < nextLook)
        {
            return;
        }

        nextLook = now + LookEvery;
        var home = EstateTracker.HomeInside() is { } at ? plugin.Store.Estates.HomeAt(at.World, at.Address) : null;
        if (home?.Id == inside)
        {
            return;
        }

        inside = home?.Id;
        Did(Housework.Visit, home);
    }

    /// <summary>Tells the listeners what the player did.</summary>
    /// <param name="work">What the player did.</param>
    /// <param name="here">The home they did it at, for work that is done at one home.</param>
    internal void Did(Housework work, Estate? here)
    {
        if (work == Housework.None || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId is not (> 0 and var me))
        {
            return;
        }

        IReadOnlyList<Estate> homes = HouseworkSigns.AtHome(work) ? here is null ? [] : [here] : [.. plugin.Store.Estates.HomesOf(me)];
        if (homes.Count > 0)
        {
            Seen?.Invoke(new HouseworkSeen(work, homes, DateTimeOffset.UtcNow));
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
        if (HouseworkSigns.OfMessage(message.LogMessageId) is var work && work != Housework.None)
        {
            Did(work, Here(plugin.Store.Estates));
        }
    }

    private void OnMail(AddonEvent type, AddonArgs args) => Did(Housework.Mail, null);

    private void OnRetainers(AddonEvent type, AddonArgs args)
    {
        // A shopping run opens them for its own purchases, which isn't the player looking after them.
        if (!plugin.ShoppingBusy)
        {
            Did(Housework.Retainers, null);
        }
    }
}
