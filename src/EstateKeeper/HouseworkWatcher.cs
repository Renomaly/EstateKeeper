using EstateKeeper.Core.Estates;
using EstateKeeper.Reading;

namespace EstateKeeper;

/// <summary>
/// Sees what the player does for their homes, and tells whoever listens (Renomaly, 2026-12-27). It goes by the game's own
/// messages, the windows the player opens and the home they walk into. Read-only: it never opens a window, talks to anyone
/// or sends anything. What the work means is up to the listener: see <see cref="ChoreKeeper"/>.
/// </summary>
internal sealed class HouseworkWatcher : IDisposable
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(5);

    private readonly Plugin plugin;
    private readonly IDayGame day;
    private DateTimeOffset nextLook = DateTimeOffset.MinValue;

    // The home the player is inside, so that a visit counts once.
    private Guid? inside;

    public HouseworkWatcher(Plugin plugin, IDayGame day)
    {
        this.plugin = plugin;
        this.day = day;
        day.Said += OnSaid;
        day.Opened += OnOpened;
    }

    /// <summary>Raised when the player has done something for one or more of their homes.</summary>
    public event Action<HouseworkSeen>? Seen;

    /// <summary>Raised every few seconds with what the character has done since the daily reset.</summary>
    public event Action<DayCount>? Counted;

    /// <summary>Gets the last such count, or null before the first.</summary>
    public DayCount? Today { get; private set; }

    public void Dispose()
    {
        day.Said -= OnSaid;
        day.Opened -= OnOpened;
    }

    /// <summary>Notices when the player walks into one of their homes.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (now < nextLook)
        {
            return;
        }

        nextLook = now + LookEvery;
        if (ReadDay(now) is { } count && GameDay.Trust(Today, count))
        {
            Today = count;
            Counted?.Invoke(count);
        }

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
        if (homes.Count > 0 || !HouseworkSigns.AtHome(work))
        {
            Seen?.Invoke(new HouseworkSeen(work, homes, DateTimeOffset.UtcNow));
        }
    }

    /// <summary>Reads the game's own counts of the day's roulettes and society quests.</summary>
    private DayCount? ReadDay(DateTimeOffset now)
    {
        if (!day.Counts || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId is not (> 0 and var me))
        {
            return null;
        }

        List<byte> done = [];
        foreach (var (id, _) in GameDay.Roulettes)
        {
            if (day.RouletteDone(id))
            {
                done.Add(id);
            }
        }

        return new DayCount(me, done, day.SocietyQuests, now);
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

    private void OnSaid(uint message)
    {
        // The game has a message for nearly everything, so most of them end here.
        if (HouseworkSigns.OfMessage(message) is var work && work != Housework.None)
        {
            Did(work, Here(plugin.Store.Estates));
        }
    }

    private void OnOpened(DayWindow window)
    {
        if (window == DayWindow.Mail)
        {
            Did(Housework.Mail, null);
        }

        // A shopping run opens them for its own purchases, which isn't the player looking after them.
        else if (!plugin.ShoppingBusy)
        {
            Did(Housework.Retainers, null);
        }
    }
}
