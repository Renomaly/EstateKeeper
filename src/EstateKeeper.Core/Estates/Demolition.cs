using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Estates;

/// <summary>How EstateKeeper knows when a house was last visited.</summary>
public enum VisitSource
{
    /// <summary>
    /// No visit has been seen. The clock started when EstateKeeper found the house, so the real last visit may be
    /// earlier and the real deadline closer.
    /// </summary>
    Assumed,

    /// <summary>EstateKeeper saw a character whose visit counts inside the house.</summary>
    Seen,

    /// <summary>Worked out from the game's own demolition notice (the Timers window), which counts every visit.</summary>
    Game,
}

/// <summary>What the game's Timers window says about one kind of estate.</summary>
public enum GameNoticeState
{
    /// <summary>Couldn't be read.</summary>
    Unknown,

    /// <summary>No demolition is scheduled.</summary>
    NotScheduled,

    /// <summary>The game has scheduled the house for demolition at a set time.</summary>
    Scheduled,
}

/// <summary>One reading of the game's demolition notice for the logged-in character.</summary>
/// <param name="Kind">The kind of house: personal or Free Company.</param>
/// <param name="State">What the game says.</param>
/// <param name="Deadline">When the game will demolish it, if scheduled.</param>
/// <param name="WindowOpen">Whether the Timers window was open, so the game had just refreshed the data.</param>
public sealed record GameNotice(EstateKind Kind, GameNoticeState State, DateTimeOffset? Deadline, bool WindowOpen);

/// <summary>Where a house stands on the auto-demolition timer.</summary>
public enum DemolitionState
{
    /// <summary>Apartments and private chambers: never demolished for staying away.</summary>
    Exempt,

    /// <summary>Under 30 days counted since the last visit EstateKeeper saw.</summary>
    Counting,

    /// <summary>EstateKeeper hasn't seen a visit yet, so the timer is a guess.</summary>
    Unconfirmed,

    /// <summary>30 days or more: the game's own Timers notice should be showing.</summary>
    Warning,

    /// <summary>40 days or more.</summary>
    Urgent,

    /// <summary>45 days or more without a visit EstateKeeper saw.</summary>
    PastDeadline,

    /// <summary>The player recorded a suspension of auto-demolition that covers this house now.</summary>
    Suspended,

    /// <summary>None of the player's characters can reset the timer any more (they left the company).</summary>
    NoMembers,

    /// <summary>The game stopped listing the house for its owner: it may be gone.</summary>
    NotListed,
}

/// <summary>
/// A suspension of auto-demolition that Square Enix announced, recorded by the player. The game stops counting
/// while it lasts and carries on from the time that was left when it ends.
/// </summary>
public sealed class DemolitionPause
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the data centre it covers, or empty for every data centre.</summary>
    public string DataCentre { get; set; } = string.Empty;

    /// <summary>Gets or sets when counting stopped.</summary>
    public DateTimeOffset From { get; set; }

    /// <summary>Gets or sets when counting resumes, or null while Square Enix hasn't said.</summary>
    public DateTimeOffset? Until { get; set; }

    /// <summary>Gets a value indicating whether it covers a house on <paramref name="dataCentre"/>.</summary>
    public bool Covers(string? dataCentre) =>
        string.IsNullOrWhiteSpace(DataCentre) || string.Equals(DataCentre.Trim(), dataCentre?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a value indicating whether counting is stopped at <paramref name="now"/>.</summary>
    public bool IsActive(DateTimeOffset now) => From <= now && (Until is null || Until > now);
}

/// <summary>A house's demolition timer, worked out honestly from what EstateKeeper actually knows.</summary>
/// <param name="Estate">The estate.</param>
/// <param name="State">Where it stands.</param>
/// <param name="Counted">Time counted towards demolition since the last visit (suspensions excluded).</param>
/// <param name="EarliestAt">
/// The earliest the game could demolish it if nobody visits, or null while an open-ended suspension holds the
/// timer (or for an exempt home). Only an earliest date: visits EstateKeeper can't see, server maintenance and
/// outages can only make the real date later.
/// </param>
/// <param name="Pause">The suspension holding the timer now, if any.</param>
/// <param name="Official">Whether the date comes from the game's own demolition notice rather than EstateKeeper's count.</param>
public sealed record DemolitionStatus(Estate Estate, DemolitionState State, TimeSpan Counted, DateTimeOffset? EarliestAt, DemolitionPause? Pause, bool Official = false)
{
    /// <summary>Gets the days counted since the last visit.</summary>
    public double Days => Counted.TotalDays;

    /// <summary>Gets the time left on the timer (zero once it has run out).</summary>
    public TimeSpan Remaining => Counted >= Estate.DemolitionAfter ? TimeSpan.Zero : Estate.DemolitionAfter - Counted;

    /// <summary>Gets a value indicating whether the last visit was seen (false: the timer is EstateKeeper's guess).</summary>
    public bool Confirmed => Official || Estate.LastVisitSource != VisitSource.Assumed;

    /// <summary>Gets a value indicating whether visits EstateKeeper can't see (other company members) also reset the timer.</summary>
    public bool OthersMayReset => Estate.Kind == EstateKind.FreeCompanyHouse && !Official;

    /// <summary>Gets a value indicating whether the player should do something about it.</summary>
    public bool NeedsAttention => State is DemolitionState.Unconfirmed or DemolitionState.Warning or DemolitionState.Urgent
        or DemolitionState.PastDeadline or DemolitionState.NoMembers or DemolitionState.NotListed
        || (State == DemolitionState.Suspended && Days >= EstateBook.WarningDays[0]);

    /// <summary>Gets a value indicating whether it is serious (40 days or more, past the deadline, or possibly gone).</summary>
    public bool IsUrgent => State is DemolitionState.Urgent or DemolitionState.PastDeadline or DemolitionState.NotListed
        || (State == DemolitionState.Unconfirmed && Days >= 40);

    /// <summary>
    /// Gets what the timer means for the player: red when the house may be lost, orange when it's time for a visit, green while
    /// all is well, and no colour while nothing counts.
    /// </summary>
    public Tone Tone => State == DemolitionState.Exempt ? Tone.Plain
        : IsUrgent ? Tone.Lost
        : NeedsAttention ? Tone.Attention
        : State == DemolitionState.Suspended ? Tone.Plain
        : Tone.Good;

    /// <summary>Gets the sort order for lists: most serious first.</summary>
    public int Rank => State switch
    {
        DemolitionState.PastDeadline => 0,
        DemolitionState.NotListed => 1,
        DemolitionState.Urgent => 2,
        DemolitionState.NoMembers => 3,
        DemolitionState.Warning => 4,
        DemolitionState.Unconfirmed => 5,
        DemolitionState.Suspended => 6,
        DemolitionState.Counting => 7,
        _ => 8,
    };
}

/// <summary>Works out demolition timers, taking recorded suspensions into account.</summary>
public static class DemolitionClock
{
    /// <summary>Works out an estate's status at <paramref name="now"/>.</summary>
    public static DemolitionStatus StatusOf(Estate estate, IReadOnlyList<DemolitionPause> pauses, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(estate);
        ArgumentNullException.ThrowIfNull(pauses);
        if (!estate.CanBeDemolished)
        {
            return new DemolitionStatus(estate, DemolitionState.Exempt, TimeSpan.Zero, null, null);
        }

        if (estate.GameDeadline is { } deadline && estate.NotListedSince is null)
        {
            // The game's own notice counts every visit and any suspension, so it wins over EstateKeeper's count.
            var left = deadline - now;
            var gameCounted = Estate.DemolitionAfter - (left < TimeSpan.Zero ? TimeSpan.Zero : left);
            var gameState = left <= TimeSpan.Zero ? DemolitionState.PastDeadline
                : gameCounted.TotalDays >= 40 ? DemolitionState.Urgent
                : DemolitionState.Warning;
            return new DemolitionStatus(estate, gameState, gameCounted, deadline, null, Official: true);
        }

        var covering = pauses.Where(p => p.Covers(estate.DataCentre)).ToList();
        var counted = Counted(estate.LastVisitAt, covering, now);
        var earliest = WhenCounted(estate.LastVisitAt, covering, Estate.DemolitionAfter);
        var pause = covering.Where(p => p.IsActive(now)).OrderBy(p => p.Until ?? DateTimeOffset.MaxValue).LastOrDefault();
        var days = counted.TotalDays;

        var state = estate.NotListedSince is not null ? DemolitionState.NotListed
            : estate.Kind == EstateKind.FreeCompanyHouse && estate.Members.Count == 0 ? DemolitionState.NoMembers
            : pause is not null ? DemolitionState.Suspended
            : counted >= Estate.DemolitionAfter ? DemolitionState.PastDeadline
            : days >= 40 ? DemolitionState.Urgent
            : days >= EstateBook.WarningDays[0] ? DemolitionState.Warning
            : estate.LastVisitSource == VisitSource.Assumed ? DemolitionState.Unconfirmed
            : DemolitionState.Counting;
        return new DemolitionStatus(estate, state, counted, earliest, pause);
    }

    /// <summary>Gets the time counted towards demolition between <paramref name="since"/> and <paramref name="now"/>, leaving out suspensions.</summary>
    public static TimeSpan Counted(DateTimeOffset since, IEnumerable<DemolitionPause> pauses, DateTimeOffset now)
    {
        if (now <= since)
        {
            return TimeSpan.Zero;
        }

        var total = now - since;
        foreach (var (from, until) in Merge(pauses))
        {
            var start = from > since ? from : since;
            var end = until < now ? until : now;
            if (end > start)
            {
                total -= end - start;
            }
        }

        return total < TimeSpan.Zero ? TimeSpan.Zero : total;
    }

    /// <summary>
    /// Gets when <paramref name="target"/> will have been counted since <paramref name="since"/>, skipping suspensions,
    /// or null if an open-ended suspension holds the timer first.
    /// </summary>
    public static DateTimeOffset? WhenCounted(DateTimeOffset since, IEnumerable<DemolitionPause> pauses, TimeSpan target)
    {
        var at = since;
        var counted = TimeSpan.Zero;
        foreach (var (from, until) in Merge(pauses))
        {
            if (until <= at)
            {
                continue;
            }

            if (from > at)
            {
                var gap = from - at;
                if (counted + gap >= target)
                {
                    return at + (target - counted);
                }

                counted += gap;
            }

            if (until == DateTimeOffset.MaxValue)
            {
                return null;
            }

            at = until > at ? until : at;
        }

        return at + (target - counted);
    }

    private static List<(DateTimeOffset From, DateTimeOffset Until)> Merge(IEnumerable<DemolitionPause> pauses)
    {
        var merged = new List<(DateTimeOffset From, DateTimeOffset Until)>();
        foreach (var p in pauses.OrderBy(p => p.From))
        {
            var until = p.Until ?? DateTimeOffset.MaxValue;
            if (until <= p.From)
            {
                continue;
            }

            if (merged.Count > 0 && p.From <= merged[^1].Until)
            {
                if (until > merged[^1].Until)
                {
                    merged[^1] = (merged[^1].From, until);
                }

                continue;
            }

            merged.Add((p.From, until));
        }

        return merged;
    }
}

/// <summary>
/// Decodes the estate records the game keeps for its Timers window (five slots: 0 = Free Company house,
/// 2 = personal house, 3 and 4 = shared houses; 1 is not an estate). Status 4 means scheduled for demolition,
/// with the deadline in Unix seconds; 0 to 3 mean nothing is scheduled. Anything else is treated as unreadable.
/// </summary>
public static class GameNoticeDecoder
{
    /// <summary>The number of estate slots.</summary>
    public const int Slots = 5;

    /// <summary>The status value for a scheduled demolition.</summary>
    public const int ScheduledStatus = 4;

    /// <summary>Decodes the personal and Free Company slots.</summary>
    public static IReadOnlyList<GameNotice> Decode(IReadOnlyList<int> statuses, IReadOnlyList<ulong> deadlines, bool windowOpen)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        ArgumentNullException.ThrowIfNull(deadlines);
        if (statuses.Count < Slots || deadlines.Count < Slots)
        {
            return [];
        }

        return
        [
            Slot(EstateKind.FreeCompanyHouse, statuses[0], deadlines[0], windowOpen),
            Slot(EstateKind.PersonalHouse, statuses[2], deadlines[2], windowOpen),
        ];
    }

    private static GameNotice Slot(EstateKind kind, int status, ulong deadline, bool windowOpen)
    {
        if (status == ScheduledStatus)
        {
            return deadline is > 0 and < 253402300799UL
                ? new GameNotice(kind, GameNoticeState.Scheduled, DateTimeOffset.FromUnixTimeSeconds((long)deadline), windowOpen)
                : new GameNotice(kind, GameNoticeState.Unknown, null, windowOpen);
        }

        return status is >= 0 and < ScheduledStatus
            ? new GameNotice(kind, GameNoticeState.NotScheduled, null, windowOpen)
            : new GameNotice(kind, GameNoticeState.Unknown, null, windowOpen);
    }
}
