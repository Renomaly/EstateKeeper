using System.Globalization;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Live;

/// <summary>What EstateKeeper believes about a listed plot right now, from PaissaDB's last observation and the lottery schedule.</summary>
public enum PlotAvailabilityStatus
{
    /// <summary>For sale without a lottery. Nobody can say whether another player is faster, so that isn't promised.</summary>
    ForSale,

    /// <summary>Confirmed: PaissaDB saw it taking entries in this entry period.</summary>
    TakingEntries,

    /// <summary>Confirmed: it is in the lottery being drawn now.</summary>
    InDraw,

    /// <summary>Inferred: the evidence says it should be taking entries again, but nobody has scanned it this period.</summary>
    ExpectedRelist,

    /// <summary>Confirmed not taking entries now, with a known time it joins the lottery.</summary>
    Upcoming,

    /// <summary>The last observation is too old to say: it may have been won, or may be taking entries.</summary>
    AwaitingConfirmation,

    /// <summary>Confirmed not taking entries, with no known time it opens.</summary>
    Unavailable,
}

/// <summary>Why EstateKeeper reached an <see cref="PlotAvailabilityStatus"/>, so the plot can explain itself.</summary>
public enum AvailabilityReason
{
    /// <summary>PaissaDB lists it without a lottery.</summary>
    FirstCome,

    /// <summary>A scan this entry period showed it taking entries.</summary>
    SeenTakingEntries,

    /// <summary>A scan showed it in the current draw.</summary>
    SeenInDraw,

    /// <summary>A scan this cycle showed it unavailable until the next entry period.</summary>
    SeenUnavailable,

    /// <summary>It was unavailable until entries opened, and plots like that join the lottery.</summary>
    UnavailableEnded,

    /// <summary>It had no entries in the lottery that just finished (a final count from the results period).</summary>
    NoEntriesLastDraw,

    /// <summary>It was for sale before entries opened and was still for sale after, so it wasn't claimed.</summary>
    StillForSale,

    /// <summary>It had entries in a lottery that has finished, so it was probably won.</summary>
    ProbablyWon,

    /// <summary>It was in the lottery being drawn now, but nobody scanned its placard, so its count is unknown.</summary>
    DrawUnscanned,

    /// <summary>Nobody has scanned its placard, or the last scan is from an older lottery.</summary>
    NoRecentScan,
}

/// <summary>A plot's resolved availability.</summary>
/// <param name="Status">What EstateKeeper believes.</param>
/// <param name="Reason">Why.</param>
/// <param name="ObservedAt">When PaissaDB last saw the plot, if known.</param>
/// <param name="OpensAt">When it joins the lottery, for upcoming plots.</param>
/// <param name="CountIsCurrent">Whether its entry count belongs to the current lottery, so it may feed odds.</param>
/// <param name="EntryPeriod">Whether the schedule is in an entry period.</param>
/// <param name="LastEntries">The entry count from an earlier lottery, kept only to explain the status.</param>
public sealed record PlotStatus(
    PlotAvailabilityStatus Status,
    AvailabilityReason Reason,
    DateTimeOffset? ObservedAt,
    DateTimeOffset? OpensAt,
    bool CountIsCurrent,
    bool EntryPeriod,
    int? LastEntries = null)
{
    /// <summary>Gets a value indicating whether the status comes from a scan rather than an inference.</summary>
    public bool Confirmed => Status is PlotAvailabilityStatus.ForSale or PlotAvailabilityStatus.TakingEntries or PlotAvailabilityStatus.InDraw or PlotAvailabilityStatus.Upcoming or PlotAvailabilityStatus.Unavailable;

    /// <summary>Gets a value indicating whether the plot is confirmed in the current lottery, so it has a count and odds of its own.</summary>
    public bool InCurrentLottery => Status is PlotAvailabilityStatus.TakingEntries or PlotAvailabilityStatus.InDraw;

    /// <summary>Gets a value indicating whether the plot can be entered now: confirmed or expected.</summary>
    public bool Enterable => Status is PlotAvailabilityStatus.TakingEntries or PlotAvailabilityStatus.ExpectedRelist;

    /// <summary>
    /// Gets the Plots cycle this plot belongs to, or null when it shows only under All. This cycle holds confirmed and
    /// expected plots for the current lottery; Next cycle holds plots that join the next one.
    /// </summary>
    public PlotCycle? Cycle(bool includeUnconfirmed = false) => Status switch
    {
        PlotAvailabilityStatus.ForSale or PlotAvailabilityStatus.TakingEntries or PlotAvailabilityStatus.InDraw => PlotCycle.This,
        PlotAvailabilityStatus.ExpectedRelist => EntryPeriod ? PlotCycle.This : PlotCycle.Next,
        PlotAvailabilityStatus.Upcoming => PlotCycle.Next,
        PlotAvailabilityStatus.AwaitingConfirmation when includeUnconfirmed => EntryPeriod ? PlotCycle.This : PlotCycle.Next,
        _ => null,
    };

    /// <summary>
    /// Gets the status as every window says it, so one plot never reads two ways. It only says what is happening: how
    /// reliable that is, and what the player can do about it, are said beside it (see <see cref="Hunt.PlotReading"/>).
    /// </summary>
    public StatusText Text => new(Label, Tone, Explanation, ShortLabel);

    /// <summary>
    /// Gets what the status means for the player. Green can be had now, light blue opens later, lilac is EstateKeeper's
    /// guess, orange needs a look at the placard, and what only has to be waited for has no colour.
    /// </summary>
    public Tone Tone => Status switch
    {
        PlotAvailabilityStatus.TakingEntries or PlotAvailabilityStatus.ForSale => Tone.Good,
        PlotAvailabilityStatus.Upcoming => Tone.Pending,
        PlotAvailabilityStatus.ExpectedRelist => Tone.Estimate,
        PlotAvailabilityStatus.AwaitingConfirmation => Tone.Attention,
        _ => Tone.Plain,
    };

    /// <summary>
    /// Gets a short status, such as "Taking entries" or "Unconfirmed". "For sale" is a plot without a lottery: that says
    /// whether it can be had, where "No lottery" would only say how it's sold (Renomaly, 2026-12-24).
    /// </summary>
    public string Label => Status switch
    {
        PlotAvailabilityStatus.ForSale => "For sale",
        PlotAvailabilityStatus.TakingEntries => "Taking entries",
        PlotAvailabilityStatus.InDraw => "In this draw",
        PlotAvailabilityStatus.ExpectedRelist => EntryPeriod ? "Expected to take entries" : "Expected next cycle",
        PlotAvailabilityStatus.Upcoming => "Opens next cycle",
        PlotAvailabilityStatus.AwaitingConfirmation => "Unconfirmed",
        _ => "Unavailable",
    };

    /// <summary>Gets a one-word status for narrow columns, such as "Expected" or "Unconfirmed".</summary>
    public string ShortLabel => Status switch
    {
        PlotAvailabilityStatus.ForSale => "For sale",
        PlotAvailabilityStatus.TakingEntries => "Taking entries",
        PlotAvailabilityStatus.InDraw => "In draw",
        PlotAvailabilityStatus.ExpectedRelist => "Expected",
        PlotAvailabilityStatus.Upcoming => "Opens next cycle",
        PlotAvailabilityStatus.AwaitingConfirmation => "Unconfirmed",
        _ => "Unavailable",
    };

    /// <summary>Gets one plain sentence on why the plot has this status.</summary>
    public string Explanation => Reason switch
    {
        AvailabilityReason.FirstCome => "PaissaDB lists it for sale without a lottery. Its placard says how it's sold, and whether it still is.",
        AvailabilityReason.SeenTakingEntries => "Its placard was opened since entries opened, and it was taking entries.",
        AvailabilityReason.SeenInDraw => "Its placard showed it in the lottery being drawn now.",
        AvailabilityReason.SeenUnavailable => "Its placard said it isn't for sale yet. It joins the lottery when entries open again.",
        AvailabilityReason.UnavailableEnded => "It wasn't for sale until entries opened, so it should be taking entries now. Nobody has opened its placard since then to confirm.",
        AvailabilityReason.NoEntriesLastDraw => "Nobody entered for it in the last lottery, so it should be taking entries again. Nobody has opened its placard since entries opened to confirm.",
        AvailabilityReason.StillForSale => "It was for sale before entries opened and still was afterwards, so it should be in this lottery. Nobody has opened its placard since then to confirm.",
        AvailabilityReason.ProbablyWon => LastEntries is { } n
            ? $"It had {n} {(n == 1 ? "entry" : "entries")} in a lottery that has finished, so it was probably won. It stays here until somebody sees whether the winner claimed it."
            : "It was in a lottery that has finished, so it may have been won. It stays here until somebody sees whether the winner claimed it.",
        AvailabilityReason.DrawUnscanned => "It was in this lottery, but nobody opened its placard, so nobody knows whether it had entries.",
        _ => "Nobody has opened its placard in this lottery, so nobody knows whether it's taking entries.",
    };

    /// <summary>
    /// Gets what is known about a plot that isn't in this lottery, in one line, such as "61 previous entries · May have been
    /// claimed" (Renomaly's words, 2026-12-24). It speaks of the placard, because the plot itself may have been seen on the
    /// ward's list hours ago.
    /// </summary>
    public string Brief => Reason switch
    {
        AvailabilityReason.UnavailableEnded => "Unavailable in the last lottery · Likely taking entries now",
        AvailabilityReason.NoEntriesLastDraw => "No previous entries · Likely taking entries again",
        AvailabilityReason.StillForSale => "Not claimed after the last lottery · Likely taking entries again",
        AvailabilityReason.ProbablyWon when LastEntries is { } n => $"{n.ToString("N0", CultureInfo.InvariantCulture)} previous {(n == 1 ? "entry" : "entries")} · May have been claimed",
        AvailabilityReason.DrawUnscanned => "Placard not checked in this lottery · May have been claimed",
        _ => "Placard not checked since the last lottery · May have been claimed",
    };
}

/// <summary>
/// The one place that decides whether a listed plot is taking entries, in the current draw, coming up, or unknown.
/// PaissaDB keeps each plot's phase from its last placard scan, and only drops a sold plot once someone scans its
/// ward, so an expired phase is never proof of anything. Every screen, count, alert and odds calculation reads this.
/// </summary>
/// <remarks>
/// Facts from PaissaDB and the collector data (EstateKeeper-Data, 11-18 Dec 2026) this relies on:
/// <list type="bullet">
/// <item>An "unavailable" plot's phase end is the end of the cycle it was scanned in: it joins the next lottery.</item>
/// <item>Results-period counts are final (they never changed during the results period, and were at or above the last
/// entry-period count), so a results-period 0 is reliable. An entry-period 0 is not: entries can still arrive.</item>
/// <item>Of 1,194 plots in the draw that closed on 12 Dec, only 64 were later seen taking entries, 25 of them with no
/// entries. A plot with entries in a finished draw was almost always won.</item>
/// <item>PaissaDB moves a plot's "last seen" time on a ward scan only once its phase has ended, and a sold plot becomes a
/// new state. So a plot listed since before entries opened and seen after they opened was not claimed.</item>
/// </list>
/// </remarks>
public static class PlotAvailability
{
    /// <summary>How far a phase end may be from the schedule and still mean the same boundary (cycles are 9 days apart).</summary>
    public static readonly TimeSpan BoundaryTolerance = TimeSpan.FromDays(1);

    /// <summary>How long after a boundary a scan must be to count as after it, for clock differences.</summary>
    public static readonly TimeSpan ScanSlack = TimeSpan.FromMinutes(10);

    /// <summary>Resolves a plot's availability now.</summary>
    public static PlotStatus Resolve(LivePlot plot, LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(clock);
        var cycle = clock.CycleAt(now);
        var entryPeriod = cycle.PhaseAt(now) == LotteryPhase.Entry;
        DateTimeOffset? observed = plot.LastUpdated > ObservationCheck.EarliestPlausible ? plot.LastUpdated : null;
        PlotStatus Status(PlotAvailabilityStatus status, AvailabilityReason reason, DateTimeOffset? opens = null, bool count = false, int? last = null) =>
            new(status, reason, observed, opens, count && ObservationCheck.CountIsCurrent(plot, clock, now), entryPeriod, last);

        if (!plot.IsLottery)
        {
            return Status(PlotAvailabilityStatus.ForSale, AvailabilityReason.FirstCome);
        }

        var until = plot.PhaseUntil;
        var live = until is { } u && u > now;
        switch (plot.Phase)
        {
            case LottoPhase.Entry when live || until is null && SeenSince(plot, cycle.EntryStartsAt) && entryPeriod:
                return Status(PlotAvailabilityStatus.TakingEntries, AvailabilityReason.SeenTakingEntries, count: true);
            case LottoPhase.Entry when !entryPeriod && until is { } closed && Near(closed, cycle.ResultsStartAt):
            case LottoPhase.Results when live:
                return Status(PlotAvailabilityStatus.InDraw, AvailabilityReason.SeenInDraw, count: true);
            case LottoPhase.Unavailable when live:
                return Near(until!.Value, cycle.EndsAt)
                    // By the schedule, which every other date goes by: PaissaDB's own time is a minute later.
                    ? Status(PlotAvailabilityStatus.Upcoming, AvailabilityReason.SeenUnavailable, opens: cycle.EndsAt)
                    : Status(PlotAvailabilityStatus.Unavailable, AvailabilityReason.SeenUnavailable, opens: until);
        }

        // Nothing current: work out from the last observation whether the plot is in this lottery.
        var inThisLottery = InThisLottery(plot, cycle, out var reason);
        if (inThisLottery)
        {
            return entryPeriod
                ? Status(PlotAvailabilityStatus.ExpectedRelist, reason)
                : Status(PlotAvailabilityStatus.AwaitingConfirmation, AvailabilityReason.DrawUnscanned);
        }

        return plot.Phase is LottoPhase.Entry or LottoPhase.Results && plot.Entries is > 0
            ? Status(PlotAvailabilityStatus.AwaitingConfirmation, AvailabilityReason.ProbablyWon, last: plot.Entries)
            : Status(PlotAvailabilityStatus.AwaitingConfirmation, AvailabilityReason.NoRecentScan);
    }

    /// <summary>
    /// Gets a value indicating whether the evidence says the plot joined the lottery that opened at the start of the
    /// current cycle, although nobody has scanned it since.
    /// </summary>
    private static bool InThisLottery(LivePlot plot, LotteryCycle cycle, out AvailabilityReason reason)
    {
        var opened = cycle.EntryStartsAt;
        if (plot.Phase == LottoPhase.Unavailable && plot.PhaseUntil is { } ended && Near(ended, opened))
        {
            reason = AvailabilityReason.UnavailableEnded;
            return true;
        }

        // Only a results-period count is final, so only it can say nobody entered.
        if (plot.Phase == LottoPhase.Results && plot.PhaseUntil is { } drawn && Near(drawn, opened) && plot.Entries == 0)
        {
            reason = AvailabilityReason.NoEntriesLastDraw;
            return true;
        }

        // Listed since before entries opened (a sale would have started a new listing) and seen after the last claim
        // window closed: nobody claimed it, so it relisted.
        if (plot.FirstSeen < opened && SeenSince(plot, opened))
        {
            reason = AvailabilityReason.StillForSale;
            return true;
        }

        reason = AvailabilityReason.NoRecentScan;
        return false;
    }

    /// <summary>Gets the plot's availability for a quick yes/no: whether it's confirmed taking entries now.</summary>
    public static bool IsTakingEntries(LivePlot plot, LotteryClock clock, DateTimeOffset now) =>
        Resolve(plot, clock, now).Status == PlotAvailabilityStatus.TakingEntries;

    private static bool SeenSince(LivePlot plot, DateTimeOffset boundary) => plot.LastUpdated >= boundary + ScanSlack;

    private static bool Near(DateTimeOffset a, DateTimeOffset b) => (a - b).Duration() <= BoundaryTolerance;
}
