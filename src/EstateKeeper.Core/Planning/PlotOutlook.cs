using System.Globalization;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Planning;

/// <summary>What is known about a plot's entry count this period.</summary>
/// <param name="Reported">The last reported count this period, or null when none has been seen.</param>
/// <param name="ReportedAt">When it was reported.</param>
/// <param name="EntriesOpen">Whether entries are open now (false in the results period).</param>
public sealed record CountReport(int? Reported, DateTimeOffset? ReportedAt, bool EntriesOpen);

/// <summary>
/// Everything EstateKeeper shows about a lottery plot's competition and odds, worked out in one place so the plot
/// browser, watchlist, Lottery tab, Overview and property details always agree.
/// <list type="bullet">
/// <item>Last reported total entries: the count PaissaDB last had (everyone's, the player's included), with its age.</item>
/// <item>Expected competing entries: other players' projected final count, never including the player's own.</item>
/// <item>Chance at last reported count: the chance if entries closed now, with the player's entries (or one entry, if they have none yet).</item>
/// <item>Estimated winning chance: the chance at the real close, averaged over every possible final count.</item>
/// </list>
/// </summary>
public sealed record PlotOutlook
{
    /// <summary>Gets the count report this was built from.</summary>
    public required CountReport Count { get; init; }

    /// <summary>Gets whether the count is recent, stale or unavailable.</summary>
    public required CountFreshness Freshness { get; init; }

    /// <summary>Gets how old the count is, when there is one.</summary>
    public TimeSpan? CountAge { get; init; }

    /// <summary>Gets the player's entries used for odds.</summary>
    public required YourEntries Yours { get; init; }

    /// <summary>Gets whether the odds are for a hypothetical single entry because the player has none on this plot.</summary>
    public bool Hypothetical => Yours.Total == 0;

    /// <summary>Gets how many entries the odds are for.</summary>
    public int OddsEntries => Hypothetical ? 1 : Yours.Total;

    /// <summary>Gets the other players' entries in the reported count.</summary>
    public int? OthersNow { get; init; }

    /// <summary>Gets other players' projected final count.</summary>
    public ProjectedEntries? OthersAtClose { get; init; }

    /// <summary>Gets the projected final count shown to the player: other players plus the player's own entries.</summary>
    public ProjectedEntries? Projected => OthersAtClose?.Plus(Yours.Total);

    /// <summary>Gets the chance if entries closed now (or, in the results period, the chance in the draw).</summary>
    public double? CurrentChance { get; init; }

    /// <summary>Gets the chance at the close, averaged over the projected spread.</summary>
    public double? ProjectedChance { get; init; }

    /// <summary>Gets the chance at the busy end of the projected range.</summary>
    public double? ProjectedChanceLow { get; init; }

    /// <summary>Gets the chance at the quiet end of the projected range.</summary>
    public double? ProjectedChanceHigh { get; init; }

    /// <summary>Gets the plot's historical popularity.</summary>
    public Popularity Popularity { get; init; }

    /// <summary>Gets this period's bidding trend.</summary>
    public BiddingTrend Trend { get; init; }

    /// <summary>Gets the prediction confidence.</summary>
    public required PredictionConfidence Confidence { get; init; }

    /// <summary>Gets one line on what the prediction is based on, such as "Based on previous lotteries for this exact plot".</summary>
    public required string Basis { get; init; }

    /// <summary>Gets the past lotteries behind it, such as "12 past lotteries", or null when none.</summary>
    public string? BasisCount { get; init; }

    /// <summary>Gets this period's housing supply for plots like this one.</summary>
    public SupplyPicture? Supply { get; init; }

    /// <summary>Gets unusual conditions this period, in plain sentences (high or low availability, scarce category, quieter than usual).</summary>
    public IReadOnlyList<string> Conditions { get; init; } = [];

    /// <summary>Gets the comparable-supply line, such as "3 open (usually 5)", or "Not fully known".</summary>
    public string SupplyText => Supply is not { Known: true } p ? "Not fully known"
        : string.Create(CultureInfo.InvariantCulture, $"{p.Comparable} other{(p.UsualComparable is { } u ? $" (usually {u:0.#})" : string.Empty)}");

    /// <summary>Gets short caveats, such as "Limited historical data available."</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Builds the outlook for one plot.</summary>
    /// <param name="projection">The projection model.</param>
    /// <param name="plot">The plot.</param>
    /// <param name="count">What is known about this period's count.</param>
    /// <param name="cycle">The current lottery cycle.</param>
    /// <param name="now">Now.</param>
    /// <param name="yours">The player's entries on this plot.</param>
    public static PlotOutlook Build(EntryProjection projection, PlotTraits plot, CountReport count, LotteryCycle cycle, DateTimeOffset now, YourEntries? yours = null)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(count);
        yours ??= YourEntries.None;

        var hoursLeft = Math.Max(0, (cycle.ResultsStartAt - now).TotalHours);
        TimeSpan? age = count.Reported is not null && count.ReportedAt is { } at ? now - at : null;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        var freshness = count.Reported is null ? CountFreshness.Unavailable
            : count.EntriesOpen ? PredictionConfidence.FreshnessOf(age?.TotalHours ?? double.MaxValue, hoursLeft)
            : CountFreshness.Recent;
        int? othersNow = count.Reported is { } reported ? LotteryOdds.OthersIn(reported, yours) : null;
        var popularity = projection.PopularityOf(plot);
        var k = yours.Total == 0 ? 1 : yours.Total;

        if (!count.EntriesOpen)
        {
            // Results period: the count is final, so there is nothing to project. Odds are only for entries actually made.
            double? draw = othersNow is { } o && yours.Submitted > 0 ? LotteryOdds.Chance(o, yours.Submitted) : null;
            return new PlotOutlook
            {
                Count = count,
                Freshness = freshness,
                CountAge = age,
                Yours = yours with { Planned = 0 },
                OthersNow = othersNow,
                CurrentChance = draw,
                Popularity = popularity,
                Trend = BiddingTrend.InsufficientData,
                Confidence = new PredictionConfidence(ConfidenceLevel.InsufficientData, ["Entries have closed."]),
                Basis = "Entries have closed; this is the final count.",
            };
        }

        var others = othersNow is { } n
            ? projection.Project(n, EntryProjection.Progress(cycle, now), plot, count.ReportedAt is { } seen ? EntryProjection.Progress(cycle, seen) : null)
            : projection.ProjectUnknown(plot, now);
        var (usable, flagged) = projection.ObservationsThisPeriod(plot);
        var confidence = PredictionConfidence.Assess(new ConfidenceFactors(
            others,
            othersNow is not null,
            age?.TotalHours ?? 0,
            hoursLeft,
            usable,
            flagged,
            projection.Performance?.For(hoursLeft),
            now));

        if (confidence.Level == ConfidenceLevel.InsufficientData)
        {
            others = null;
        }

        var (basis, basisCount, notes) = Explain(others, freshness, age);
        var picture = projection.Supply.Picture(plot);
        var conditions = Describe(projection.Supply.Conditions(plot), picture, plot);
        if (projection.SegmentPace(plot, now) is { } pace)
        {
            var kind = $"{plot.Size?.ToString().ToLowerInvariant() ?? string.Empty} {(plot.Personal && !plot.FreeCompany ? "private" : !plot.Personal && plot.FreeCompany ? "Free Company" : string.Empty)} plots".Replace("  ", " ", StringComparison.Ordinal).Trim();
            if (pace.Ratio <= 0.6)
            {
                conditions.Add($"Bidding on {kind} on {plot.World} is well below what their history expects by now ({pace.Plots} plots).");
            }
            else if (pace.Ratio >= 1.6)
            {
                conditions.Add($"Bidding on {kind} on {plot.World} is well above what their history expects by now ({pace.Plots} plots).");
            }
        }

        if (others?.Supply is { Applied: true } adjusted)
        {
            notes.Add(adjusted.Reason);
        }

        return new PlotOutlook
        {
            Count = count,
            Freshness = freshness,
            CountAge = age,
            Yours = yours,
            OthersNow = othersNow,
            OthersAtClose = others,
            CurrentChance = othersNow is { } current ? LotteryOdds.Chance(current, k) : null,
            ProjectedChance = others is null ? null : others.Distribution.Count > 0 ? LotteryOdds.Expected(others.Distribution, k) : LotteryOdds.Chance(others.Likely, k),
            ProjectedChanceLow = others is null ? null : LotteryOdds.Chance(others.High, k),
            ProjectedChanceHigh = others is null ? null : LotteryOdds.Chance(others.Low, k),
            Popularity = popularity,
            Trend = projection.TrendOf(plot, now),
            Confidence = confidence,
            Basis = basis,
            BasisCount = basisCount,
            Notes = notes,
            Supply = picture,
            Conditions = conditions,
        };
    }

    private static List<string> Describe(IReadOnlyList<SupplyCondition> conditions, SupplyPicture p, PlotTraits plot)
    {
        var size = plot.Size?.ToString().ToLowerInvariant() ?? "this size";
        var buyers = (plot.Personal, plot.FreeCompany) switch { (true, false) => "private buyers", (false, true) => "Free Companies", _ => "these buyers" };
        return conditions.Select(c => c switch
        {
            SupplyCondition.HighAvailability => string.Create(CultureInfo.InvariantCulture, $"Unusually many plots are open on {plot.World} this period ({p.OpenOnWorld}, usually about {p.UsualOpenOnWorld:0}), which tends to spread bidders out."),
            SupplyCondition.LowAvailability => string.Create(CultureInfo.InvariantCulture, $"Unusually few plots are open on {plot.World} this period ({p.OpenOnWorld}, usually about {p.UsualOpenOnWorld:0}), which tends to concentrate bidders."),
            SupplyCondition.ScarceCategory => string.Create(CultureInfo.InvariantCulture, $"This is the only {size} plot open to {buyers} on {plot.World} this period (usually about {p.UsualComparable:0.#} others)."),
            _ => string.Create(CultureInfo.InvariantCulture, $"{p.Comparable} other {size} plots are open to {buyers} on {plot.World} this period (usually about {p.UsualComparable:0.#})."),
        }).ToList();
    }

    private static (string Basis, string? Count, List<string> Notes) Explain(ProjectedEntries? p, CountFreshness freshness, TimeSpan? age)
    {
        var notes = new List<string>();
        if (freshness == CountFreshness.Unavailable)
        {
            notes.Add("Recent observations are unavailable.");
        }
        else if (freshness == CountFreshness.Stale && age is { } a)
        {
            notes.Add($"Recent observations are unavailable: the latest count was scanned {OddsFormat.Ago(a)}.");
        }

        if (p is null)
        {
            notes.Add("Limited historical data available.");
            return ("Not enough data for a prediction yet.", null, notes);
        }

        var history = p.History is { Confidence: >= 0.3 } h ? h : null;
        if (history is null)
        {
            notes.Add("Limited historical data available.");
        }

        var lotteries = history?.Layers.Where(l => l.Influence >= 0.05).Sum(l => l.Lotteries) ?? 0;
        string? count = lotteries > 0 ? string.Create(CultureInfo.InvariantCulture, $"{lotteries} comparable {(lotteries == 1 ? "lottery" : "lotteries")}") : null;
        if (p.CountKnown && (history is null || p.CurrentWeight >= 0.7))
        {
            return ("Based primarily on current lottery activity.", count, notes);
        }

        var main = history?.Layers.OrderByDescending(l => l.Influence).FirstOrDefault()?.Layer;
        var source = main switch
        {
            DemandLayer.Plot => "previous lotteries for this exact plot",
            DemandLayer.EquivalentPlots => "equivalent plots across other wards",
            DemandLayer.Comparable or DemandLayer.World => "comparable properties on this world",
            DemandLayer.DataCentre => "similar plots across your data centre",
            _ => "similar plots seen anywhere",
        };
        var both = p.CountKnown && p.CurrentWeight >= 0.3 ? " and current lottery activity" : string.Empty;
        return ($"Based on {source}{both}.", count, notes);
    }

    /// <summary>Gets the plain label for a popularity level.</summary>
    public static string Label(Popularity popularity) => popularity switch
    {
        Popularity.HighlySought => "Highly sought-after",
        Popularity.Popular => "Popular",
        Popularity.Average => "Average",
        Popularity.Quiet => "Quiet",
        Popularity.VeryQuiet => "Very quiet",
        _ => "Not enough historical data",
    };

    /// <summary>Gets the plain label for a bidding trend.</summary>
    public static string Label(BiddingTrend trend) => trend switch
    {
        BiddingTrend.Accelerating => "Accelerating",
        BiddingTrend.Steady => "Steady",
        BiddingTrend.SlowerThanExpected => "Slower than expected",
        BiddingTrend.LateSurgeExpected => "Late surge expected",
        _ => "Insufficient data",
    };

    /// <summary>Gets the plain label for a confidence level.</summary>
    public static string Label(ConfidenceLevel level) => level switch
    {
        ConfidenceLevel.High => "High",
        ConfidenceLevel.Moderate => "Moderate",
        ConfidenceLevel.Low => "Low",
        _ => "Insufficient data",
    };

    /// <summary>Gets "14", "14 (stale)" or "Unavailable".</summary>
    public string ReportedText => Count.Reported is not { } r ? "Unavailable"
        : Freshness == CountFreshness.Stale ? string.Create(CultureInfo.InvariantCulture, $"{r} (may be out of date)")
        : r.ToString(CultureInfo.InvariantCulture);

    /// <summary>Gets "Scanned 8 minutes ago" or "Entry count unavailable".</summary>
    public string UpdatedText => CountAge is { } a ? OddsFormat.Updated(a) : "Entry count unavailable";

    /// <summary>Gets "8 minutes ago", or "Unavailable" when there is no count.</summary>
    public string AgoText => CountAge is { } a ? OddsFormat.Ago(a) : "Unavailable";

    /// <summary>
    /// Gets the one thing most worth knowing about this plot's prediction, in a sentence, such as a late surge,
    /// unusual pace, a stale count or thin data. Falls back to what the prediction is based on.
    /// </summary>
    public string Insight
    {
        get
        {
            if (!Count.EntriesOpen)
            {
                return "Entries have closed, so this is the final count.";
            }

            if (Confidence.Level == ConfidenceLevel.InsufficientData)
            {
                return "There isn't enough data for a prediction yet. A projection appears once this period's count or past lotteries for plots like this are seen.";
            }

            if (Freshness == CountFreshness.Stale && CountAge is { } age)
            {
                return $"The last count was scanned {OddsFormat.Ago(age)}. The real count is probably higher, so the current chance is likely a best case.";
            }

            return Trend switch
            {
                BiddingTrend.LateSurgeExpected => "Similar properties historically receive a significant share of their entries in the final day or two, so expect the count to climb late.",
                BiddingTrend.Accelerating => "Entries are arriving faster than usual for this point in the lottery, so the final count may land toward the top of the range.",
                BiddingTrend.SlowerThanExpected => "Entries are arriving more slowly than usual for this point in the lottery, so the final count may land toward the bottom of the range.",
                _ when Conditions.Count > 0 => Conditions[0],
                _ when Count.Reported is null => "This period's entry count hasn't been seen yet, so the projection comes from past lotteries alone.",
                _ when OthersAtClose?.History is not { Confidence: >= 0.3 } => "There is little history for plots like this, so the range is wide. It narrows as more counts come in.",
                _ => Basis,
            };
        }
    }

    /// <summary>Gets the projected final range, such as "30–45", or "Not enough data".</summary>
    public string ProjectedText => ExpectedTotal is { } p ? OddsFormat.CountRange(p.Low, p.High) : "Not enough data";

    /// <summary>
    /// Gets the expected total at the close (everyone's entries, the player's included), never below the reported
    /// count: entries can't be withdrawn, so a total lower than what's already reported is impossible.
    /// </summary>
    public (int Low, int High)? ExpectedTotal
    {
        get
        {
            if (Projected is not { } p)
            {
                return null;
            }

            var floor = Count.EntriesOpen ? Count.Reported ?? 0 : 0;
            var low = Math.Max(p.Low, floor);
            return (low, Math.Max(p.High, low));
        }
    }

    /// <summary>Gets other players' projected final entries as a range, such as "29–44", or "Not enough data". Never includes the player's own.</summary>
    public string CompetingText => OthersAtClose is { } p ? OddsFormat.CountRange(p.Low, p.High) : "Not enough data";

    /// <summary>
    /// Gets or sets whether "Assuming you enter once" goes without saying: with only one character, one entry is all
    /// they can make (a Free Company's entry is for the simulator). Set by the plugin from the tracked characters.
    /// </summary>
    public static bool AssumptionIsObvious { get; set; }

    /// <summary>
    /// Gets what the chances assume about the player's own entries: "Assuming you enter once" with none, otherwise
    /// their submitted and planned entries, such as "With your 2 submitted entries and 1 planned".
    /// </summary>
    public string EntriesBasis
    {
        get
        {
            if (Hypothetical)
            {
                return AssumptionIsObvious ? string.Empty : "Assuming you enter once";
            }

            static string Of(int n) => n == 1 ? "1 entry" : string.Create(CultureInfo.InvariantCulture, $"{n} entries");
            return (Yours.Submitted, Yours.Planned) switch
            {
                (> 0, > 0) => string.Create(CultureInfo.InvariantCulture, $"With your {Of(Yours.Submitted).Replace("entr", "submitted entr", StringComparison.Ordinal)} and {Yours.Planned} planned"),
                (> 0, _) => $"With your {Of(Yours.Submitted).Replace("entr", "submitted entr", StringComparison.Ordinal)}",
                _ => $"With your {Of(Yours.Planned).Replace("entr", "planned entr", StringComparison.Ordinal)}",
            };
        }
    }

    /// <summary>Gets the current odds, such as "6.7%", or "—".</summary>
    public string CurrentOddsText => CurrentChance is { } c ? OddsFormat.Current(c, Count.EntriesOpen) : "—";

    /// <summary>Gets the projected odds range, such as "2.2–3.3%", or "—".</summary>
    public string ProjectedOddsText => ProjectedChanceLow is { } lo && ProjectedChanceHigh is { } hi ? OddsFormat.PercentRange(lo, hi) : "—";

    /// <summary>
    /// Gets the chance at the last reported count in words, such as "25% at last count if you enter once",
    /// "uncontested if you enter now" or "8.3% in the draw"; empty when there's no count.
    /// </summary>
    public string CurrentLine => CurrentChance switch
    {
        { } c when Count.EntriesOpen && c >= 1 => Hypothetical ? "uncontested if you enter now" : "currently uncontested",
        { } c when Count.EntriesOpen => Hypothetical ? $"{OddsFormat.Percent(c)} at last count{(AssumptionIsObvious ? string.Empty : " if you enter once")}" : $"{OddsFormat.Percent(c)} at last count",
        { } d => $"{OddsFormat.Current(d, entriesOpen: false)} in the draw",
        _ => string.Empty,
    };

    /// <summary>
    /// Gets the short pieces of the one-line summary used in lists, most important first: the estimated winning
    /// chance, the reported entries, the expected competing entries, then how old the count is (a caution when
    /// stale). The chance at last count is left to the tooltip (<see cref="CurrentLine"/>) unless there's no
    /// projection to lead with.
    /// </summary>
    public IReadOnlyList<SummaryPiece> Summary
    {
        get
        {
            var parts = new List<SummaryPiece>();
            if (Count.EntriesOpen && OthersAtClose is not null && ProjectedChanceLow is not null)
            {
                parts.Add(new($"{ProjectedOddsText} winning chance", SummaryTone.Prediction));
            }
            else if (CurrentLine.Length > 0)
            {
                parts.Add(new(CurrentLine, SummaryTone.Neutral));
            }

            if (Count.Reported is { } r)
            {
                var entries = string.Create(CultureInfo.InvariantCulture, $"{r} {(r == 1 ? "entry" : "entries")}");
                parts.Add(new(Count.EntriesOpen ? entries : $"{entries} (final)", SummaryTone.Neutral));
            }
            else
            {
                parts.Add(new("Entry count unavailable", SummaryTone.Faint));
            }

            if (Count.EntriesOpen && OthersAtClose is not null)
            {
                parts.Add(new($"{ProjectedText} expected", SummaryTone.Neutral));
            }

            if (Count.EntriesOpen && CountAge is { } age)
            {
                parts.Add(new($"scanned {OddsFormat.Ago(age)}", Freshness == CountFreshness.Stale ? SummaryTone.Caution : SummaryTone.Faint, Scan: true));
            }

            return parts;
        }
    }

    /// <summary>Gets the one-line summary as plain text, such as "2.2–3.3% winning chance · 14 entries · 29–44 expected · 8m ago".</summary>
    public string CompactLine => string.Join(" · ", Summary.Select(p => p.Text));
}

/// <summary>How a piece of a plot's summary line reads.</summary>
public enum SummaryTone
{
    /// <summary>A prediction: shown in the prediction colour, emphasised.</summary>
    Prediction,

    /// <summary>Plain information.</summary>
    Neutral,

    /// <summary>Quiet detail.</summary>
    Faint,

    /// <summary>A reason for caution, such as a stale count.</summary>
    Caution,
}

/// <summary>One piece of a plot's summary line.</summary>
/// <param name="Text">The text.</param>
/// <param name="Tone">How it reads.</param>
/// <param name="Scan">Whether this piece is the count's age ("scanned 2 hours ago"), drawn with a clock.</param>
public sealed record SummaryPiece(string Text, SummaryTone Tone, bool Scan = false);
