using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Core.Planning;

/// <summary>Kinds of watchlist opportunity alert.</summary>
public enum OpportunityAlertKind
{
    /// <summary>A watched plot opened for entries.</summary>
    NowOpen,

    /// <summary>A watched plot's projected competition fell materially.</summary>
    CompetitionDropped,

    /// <summary>A watched plot's projected competition rose substantially.</summary>
    CompetitionRose,

    /// <summary>A watched plot became a favourable opportunity, backed by reliable observations.</summary>
    Favourable,

    /// <summary>Another open plot matches the same preferences with clearly better odds.</summary>
    BetterMatch,
}

/// <summary>Which opportunity alerts the player wants. All are off unless the player turns them on.</summary>
/// <param name="NowOpen">Watched plot opens.</param>
/// <param name="Competition">Projected competition falls or rises materially.</param>
/// <param name="Favourable">Watched plot becomes unusually favourable.</param>
/// <param name="BetterMatch">Another plot matches the same preferences with clearly better odds.</param>
public sealed record OpportunityAlertChoices(bool NowOpen, bool Competition, bool Favourable, bool BetterMatch)
{
    /// <summary>Gets a value indicating whether any alert is on.</summary>
    public bool Any => NowOpen || Competition || Favourable || BetterMatch;
}

/// <summary>What has been said about one watched plot in one lottery period. Saved, so restarts don't repeat alerts.</summary>
public sealed class OpportunityAlertState
{
    /// <summary>Gets or sets the watched plot's id.</summary>
    public Guid WatchId { get; set; }

    /// <summary>Gets or sets the start of the lottery period this state is for.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets a value indicating whether the plot has been seen taking entries this period.</summary>
    public bool SeenOpen { get; set; }

    /// <summary>Gets or sets the projected others at the close that competition changes are measured from.</summary>
    public int? Baseline { get; set; }

    /// <summary>Gets or sets when an alert about this plot was last shown.</summary>
    public DateTimeOffset? LastAlertAt { get; set; }

    /// <summary>Gets or sets how many alerts about this plot were shown this period.</summary>
    public int Shown { get; set; }

    /// <summary>Gets or sets the once-per-period alerts already shown this period.</summary>
    public List<OpportunityAlertKind> Sent { get; set; } = [];
}

/// <summary>An alert to show.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="WatchId">The watched plot it is about.</param>
/// <param name="Title">The title.</param>
/// <param name="Body">The message.</param>
public sealed record OpportunityAlert(OpportunityAlertKind Kind, Guid WatchId, string Title, string Body)
{
    /// <summary>Gets the better plot a <see cref="OpportunityAlertKind.BetterMatch"/> alert suggests.</summary>
    public Opportunity? Better { get; init; }
}

/// <summary>
/// Phase 7 watchlist alerts. Everything is optional and off by default. To keep alerts rare and meaningful:
/// a plot seen for the first time sets a baseline silently; "opens", "favourable" and "better match" fire at most once
/// per plot per lottery period; competition changes need a material move on a usable, recent projection and then
/// re-baseline; one plot alerts at most once every <see cref="PlotCooldown"/>; one check shows at most
/// <see cref="MaxPerCheck"/>, and one period at most <see cref="MaxPerCycle"/>.
/// </summary>
public static class OpportunityAlerts
{
    /// <summary>How long before entries close favourable alerts start.</summary>
    public static readonly TimeSpan LastDay = TimeSpan.FromDays(1);

    /// <summary>Shortest gap between two alerts about the same plot.</summary>
    public static readonly TimeSpan PlotCooldown = TimeSpan.FromHours(6);

    /// <summary>Most alerts shown by one check.</summary>
    public const int MaxPerCheck = 2;

    /// <summary>Most alerts in one lottery period, across all plots.</summary>
    public const int MaxPerCycle = 8;

    /// <summary>A drop must take projected competition to this share of the baseline or lower…</summary>
    public const double DropShare = 0.75;

    /// <summary>…and remove at least this many projected entries.</summary>
    public const int DropMinimum = 3;

    /// <summary>A rise must take projected competition to this multiple of the baseline or higher…</summary>
    public const double RiseShare = 1.4;

    /// <summary>…and add at least this many projected entries.</summary>
    public const int RiseMinimum = 5;

    /// <summary>A better match needs at least this multiple of the watched plot's projected odds.</summary>
    public const double BetterBy = 1.5;

    /// <summary>Gets what starts every pair already suggested in the period starting at <paramref name="cycleStart"/>.</summary>
    public static string CycleTag(DateTimeOffset cycleStart) =>
        cycleStart.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture) + "|";

    /// <summary>
    /// Checks the watchlist. <paramref name="watched"/> pairs each watched plot with its opportunity when the plot is open
    /// (null when it isn't listed as open). <paramref name="market"/> is every opportunity on the watched worlds.
    /// Updates <paramref name="states"/> in place and returns the alerts to show.
    /// </summary>
    public static IReadOnlyList<OpportunityAlert> Check(
        IEnumerable<(WatchedPlot Watch, Opportunity? Now)> watched,
        IReadOnlyList<Opportunity> market,
        List<OpportunityAlertState> states,
        DateTimeOffset cycleStart,
        DateTimeOffset now,
        OpportunityAlertChoices choices,
        List<string>? sentPairs = null)
    {
        // Better-match pairs already suggested this lottery, by address (Renomaly, 2026-12-12): unwatching and watching a
        // plot again gives it a new id and a fresh state, which used to repeat the same suggestion minutes later.
        sentPairs ??= [];
        var cycleTag = CycleTag(cycleStart);
        sentPairs.RemoveAll(k => !k.StartsWith(cycleTag, StringComparison.Ordinal));
        ArgumentNullException.ThrowIfNull(watched);
        ArgumentNullException.ThrowIfNull(market);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(choices);
        var list = watched.ToList();
        var ids = list.Select(w => w.Watch.Id).ToHashSet();
        states.RemoveAll(s => !ids.Contains(s.WatchId));
        // The last day of the entry period, when favourable alerts may go out.
        var lastDay = now >= cycleStart + LotteryRules.Default.EntryLength - LastDay;
        var sentThisCycle = states.Where(s => s.CycleStart == cycleStart).Sum(s => s.Shown);
        var alerts = new List<OpportunityAlert>();
        var suggested = new HashSet<LiveKey>();

        foreach (var (watch, opportunity) in list)
        {
            var state = states.FirstOrDefault(s => s.WatchId == watch.Id);
            var open = opportunity is { Open: true };
            if (state is null)
            {
                // First look: remember where things stand without alerting, so turning alerts on (or watching a plot) is quiet.
                states.Add(new OpportunityAlertState { WatchId = watch.Id, CycleStart = cycleStart, SeenOpen = open, Baseline = Projected(opportunity) });
                continue;
            }

            var newCycle = state.CycleStart != cycleStart;
            if (newCycle)
            {
                state.CycleStart = cycleStart;
                state.SeenOpen = false;
                state.Sent.Clear();
                state.Shown = 0;
                state.Baseline = null;
            }

            if (!open)
            {
                state.SeenOpen = false;
                continue;
            }

            var candidate = Next(watch, opportunity!, state, market, choices, suggested, lastDay, sentPairs, cycleTag);
            if (!state.SeenOpen)
            {
                state.SeenOpen = true;
            }

            if (Projected(opportunity) is { } likely && state.Baseline is null)
            {
                state.Baseline = likely;
            }

            if (candidate is null)
            {
                continue;
            }

            var cooling = state.LastAlertAt is { } last && now - last < PlotCooldown && candidate.Kind != OpportunityAlertKind.NowOpen;
            if (cooling || alerts.Count >= MaxPerCheck || sentThisCycle + alerts.Count >= MaxPerCycle)
            {
                continue;
            }

            alerts.Add(candidate);
            if (candidate.Better is { } chosen)
            {
                sentPairs.Add(PairKey(cycleTag, watch, chosen));
            }

            state.LastAlertAt = now;
            state.Shown++;
            if (candidate.Kind is OpportunityAlertKind.CompetitionDropped or OpportunityAlertKind.CompetitionRose)
            {
                state.Baseline = Projected(opportunity);
            }

            if (!state.Sent.Contains(candidate.Kind))
            {
                state.Sent.Add(candidate.Kind);
            }
        }

        return alerts;
    }

    /// <summary>Picks the most important alert for a watched plot right now, or null.</summary>
    private static string PairKey(string cycleTag, WatchedPlot watch, Opportunity better) =>
        $"{cycleTag}{watch.World.ToUpperInvariant()} {watch.District} {watch.Ward} {watch.Plot}>{better.Plot.World.ToUpperInvariant()} {better.Plot.District} {better.Plot.Ward} {better.Plot.Plot}";

    private static OpportunityAlert? Next(WatchedPlot watch, Opportunity o, OpportunityAlertState state, IReadOnlyList<Opportunity> market, OpportunityAlertChoices choices, HashSet<LiveKey> suggested, bool lastDay, List<string> sentPairs, string cycleTag)
    {
        var name = $"{watch.Label}, {watch.World}";
        if (choices.NowOpen && !state.SeenOpen && !state.Sent.Contains(OpportunityAlertKind.NowOpen))
        {
            return new(OpportunityAlertKind.NowOpen, watch.Id, "Watched plot open for entries", $"{name} is taking lottery entries. {Summary(o)}");
        }

        // Everything below needs a projection worth acting on: recent count, at least moderate confidence.
        if (o.Evidence != Evidence.Reliable || o.Eligibility.Status == EligibilityStatus.Ineligible)
        {
            return null;
        }

        // Only on the last day of entries (Renomaly, 2026-12-11): earlier counts are too young for "favourable" to mean much.
        if (choices.Favourable && lastDay && o.StrongOpportunity && !state.Sent.Contains(OpportunityAlertKind.Favourable))
        {
            return new(OpportunityAlertKind.Favourable, watch.Id, "Favourable opportunity", $"{name} looks favourable: {o.Reason.ToLowerInvariant()}. {Summary(o)}");
        }

        if (choices.Competition && Projected(o) is { } likely && state.Baseline is { } baseline)
        {
            if (likely <= baseline * DropShare && baseline - likely >= DropMinimum)
            {
                return new(OpportunityAlertKind.CompetitionDropped, watch.Id, "Competition dropped", $"{name}: projected competition fell from about {baseline} to about {likely} others. {Summary(o)}");
            }

            if (likely >= baseline * RiseShare && likely - baseline >= RiseMinimum)
            {
                return new(OpportunityAlertKind.CompetitionRose, watch.Id, "Competition rising", $"{name}: projected competition rose from about {baseline} to about {likely} others. {Summary(o)}");
            }
        }

        if (choices.BetterMatch && !state.Sent.Contains(OpportunityAlertKind.BetterMatch) && BetterThan(o, market, suggested) is { } better
            && !sentPairs.Contains(PairKey(cycleTag, watch, better)))
        {
            suggested.Add(LiveKey.Of(better));
            return new(OpportunityAlertKind.BetterMatch, watch.Id, "A better match is open",
                $"{better.Plot.Label}, {better.Plot.World} matches the same preferences as {watch.Label} with better projected odds ({better.Odds} vs {o.Odds}).")
            {
                Better = better,
            };
        }

        return null;
    }

    /// <summary>
    /// Finds an open plot matching the watched plot's preferences (the same housing goal, or the same size and buyers
    /// on the same world when no goal covers it) with clearly better, reliable odds that the player can buy and afford.
    /// </summary>
    public static Opportunity? BetterThan(Opportunity watched, IReadOnlyList<Opportunity> market, ISet<LiveKey>? exclude = null)
    {
        ArgumentNullException.ThrowIfNull(watched);
        ArgumentNullException.ThrowIfNull(market);
        if (watched.Outlook?.ProjectedChance is not { } mine)
        {
            return null;
        }

        var group = Opportunities.GroupOf(watched.Plot);
        return market
            .Where(m => !ReferenceEquals(m.Plot, watched.Plot) && m.Open && m.StrongOpportunity
                && m.Eligibility.Status == EligibilityStatus.Eligible && m.Budget.Fits != false
                && (exclude is null || !exclude.Contains(LiveKey.Of(m)))
                && (watched.Goals.Count > 0 ? m.Goals.Intersect(watched.Goals).Any() : Opportunities.GroupOf(m.Plot) == group)
                && m.Outlook?.ProjectedChance is { } theirs && theirs >= Math.Max(Opportunities.GoodOdds, mine * BetterBy))
            .OrderByDescending(m => m.RankingChance)
            .FirstOrDefault();
    }

    private static int? Projected(Opportunity? o) => o?.Open == true && o.Evidence != Evidence.None ? o.Outlook?.OthersAtClose?.Likely : null;

    private static string Summary(Opportunity o) => o.OddsLabel switch
    {
        "Estimated winning chance" => $"Estimated winning chance {o.Odds}{(o.Outlook?.Hypothetical == false || PlotOutlook.AssumptionIsObvious ? string.Empty : " if you enter once")}.",
        "Chance if entries closed now" => $"Chance if entries closed now: {o.Odds}{(o.Outlook?.Hypothetical == false || PlotOutlook.AssumptionIsObvious ? string.Empty : " if you enter once")}.",
        _ => string.Empty,
    };
}

/// <summary>A plot's identity across refreshes.</summary>
/// <param name="World">World.</param>
/// <param name="District">District.</param>
/// <param name="Ward">Ward.</param>
/// <param name="Plot">Plot.</param>
public readonly record struct LiveKey(string World, Housing.ResidentialDistrict District, int Ward, int Plot)
{
    /// <summary>Gets the key for an opportunity's plot.</summary>
    public static LiveKey Of(Opportunity o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return new(o.Plot.World.ToUpperInvariant(), o.Plot.District, o.Plot.Ward, o.Plot.Plot);
    }
}
