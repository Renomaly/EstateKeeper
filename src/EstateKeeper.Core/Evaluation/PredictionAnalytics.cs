using System.Globalization;
using System.Text;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Evaluation;

/// <summary>Historical data collected for one world.</summary>
/// <param name="World">The world.</param>
/// <param name="DataCentre">Its data centre, when known.</param>
/// <param name="Plots">Distinct plots seen.</param>
/// <param name="Observations">Entry counts kept.</param>
/// <param name="ConfirmedFinals">Confirmed final counts.</param>
/// <param name="Lotteries">Lottery periods with at least one confirmed final count.</param>
public sealed record WorldCoverage(string World, string? DataCentre, int Plots, int Observations, int ConfirmedFinals, int Lotteries);

/// <summary>
/// Phase 8: what EstateKeeper has collected, learned and measured, in three separate parts so they're never confused:
/// data collection (what has been seen), learning (what the model uses) and evaluation (how past projections did on
/// finished lotteries). Every figure is counted from real data on this computer; nothing is estimated or filled in.
/// </summary>
public sealed record PredictionAnalytics
{
    /// <summary>Gets the projection model version in use.</summary>
    public required string ModelVersion { get; init; }

    /// <summary>Gets the storage schema version (separate from the model version).</summary>
    public int SchemaVersion { get; init; } = EstateData.CurrentSchemaVersion;

    /// <summary>Gets the history file format.</summary>
    public int HistoryFormat { get; init; } = LotteryHistoryData.CurrentFormat;

    // ---- Collection ----

    /// <summary>Gets the finished lottery periods with at least one confirmed final count.</summary>
    public int CompletedLotteries { get; init; }

    /// <summary>Gets the distinct plots seen in counts or results.</summary>
    public int UniquePlots { get; init; }

    /// <summary>Gets the entry counts kept.</summary>
    public int Observations { get; init; }

    /// <summary>Gets the counts flagged as unreliable (kept, never learned from).</summary>
    public int FlaggedObservations { get; init; }

    /// <summary>Gets the confirmed final counts from the player's own data.</summary>
    public int ConfirmedFinals { get; init; }

    /// <summary>Gets the confirmed final counts shipped with EstateKeeper (0 until a history file ships).</summary>
    public int SharedFinals { get; init; }

    /// <summary>Gets the oldest count kept.</summary>
    public DateTimeOffset? OldestObservation { get; init; }

    /// <summary>Gets coverage by world, most data first.</summary>
    public IReadOnlyList<WorldCoverage> Worlds { get; init; } = [];

    /// <summary>Gets housing supply snapshots kept.</summary>
    public int SupplyCensuses { get; init; }

    // ---- Learning ----

    /// <summary>Gets the confirmed final counts the demand model learns from now (finished periods only).</summary>
    public int LearningFinals { get; init; }

    /// <summary>Gets a value indicating whether bidding growth has been learned from logged periods.</summary>
    public bool GrowthLearned { get; init; }

    /// <summary>Gets a value indicating whether housing-supply adjustments are switched on.</summary>
    public bool SupplyOn { get; init; }

    // ---- Evaluation ----

    /// <summary>Gets the measured performance, or null before the first measurement (or after a model change).</summary>
    public PredictionPerformance? Performance { get; init; }

    /// <summary>Gets data quality warnings, in plain words.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Gets a value indicating whether any projection has been evaluated.</summary>
    public bool Evaluated => Performance is { Forecasts: > 0 };

    /// <summary>Counts everything from the history. <paramref name="projection"/> says what the model learned.</summary>
    public static PredictionAnalytics Build(
        LotteryHistoryData history,
        IReadOnlyCollection<CycleOutcome> shared,
        EntryProjection? projection,
        PredictionPerformance? performance,
        LotteryClock clock,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(shared);
        ArgumentNullException.ThrowIfNull(clock);
        var observations = history.Observations ?? [];
        var outcomes = history.Outcomes ?? [];
        var confirmed = outcomes.Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null).ToList();
        var finished = confirmed.Where(o => clock.CycleFrom(o.CycleStart).ResultsStartAt <= now).ToList();
        var sharedFinished = shared.Count(o => o.Status == OutcomeStatus.Confirmed && clock.CycleFrom(o.CycleStart).ResultsStartAt <= now);

        static string Place(string world, Housing.ResidentialDistrict district, int ward, int plot) =>
            string.Create(CultureInfo.InvariantCulture, $"{world.Trim().ToUpperInvariant()}|{district}|{ward}|{plot}");

        var worlds = observations.Select(o => (World: o.World.Trim(), o.DataCenter, Place: Place(o.World, o.District, o.Ward, o.Plot), Obs: 1, Final: (DateTimeOffset?)null))
            .Concat(confirmed.Select(o => (World: o.World.Trim(), o.DataCenter, Place: Place(o.World, o.District, o.Ward, o.Plot), Obs: 0, Final: (DateTimeOffset?)o.CycleStart)))
            .GroupBy(x => x.World, StringComparer.OrdinalIgnoreCase)
            .Select(g => new WorldCoverage(
                g.First().World,
                g.Select(x => x.DataCenter).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d)),
                g.Select(x => x.Place).Distinct(StringComparer.Ordinal).Count(),
                g.Sum(x => x.Obs),
                g.Count(x => x.Final is not null),
                g.Where(x => x.Final is not null).Select(x => x.Final).Distinct().Count()))
            .OrderByDescending(w => w.ConfirmedFinals)
            .ThenByDescending(w => w.Observations)
            .ThenBy(w => w.World, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var flagged = observations.Count(o => !o.IsUsable);
        var warnings = new List<string>();
        if (observations.Count >= 50 && flagged > observations.Count / 10)
        {
            warnings.Add($"{Percent((double)flagged / observations.Count)} of entry counts were flagged as unreliable (for example a count that went down). They are kept but not learned from.");
        }

        var unfinished = outcomes.Count(o => o.Status != OutcomeStatus.Confirmed && clock.CycleFrom(o.CycleStart).EndsAt <= now);
        if (unfinished > 0)
        {
            warnings.Add($"{unfinished} finished lotteries have no confirmed final count (no count was seen during their results period). They are never used to learn or to score projections.");
        }

        var noFinals = worlds.Where(w => w.Observations > 0 && w.ConfirmedFinals == 0).Select(w => w.World).ToList();
        if (noFinals.Count > 0 && finished.Count > 0)
        {
            warnings.Add($"No confirmed results yet for {string.Join(", ", noFinals.Take(5))}{(noFinals.Count > 5 ? " and others" : string.Empty)}: projections there lean on other worlds.");
        }

        if (performance is not null && performance.ModelVersion != EntryProjection.ModelVersion)
        {
            warnings.Add($"The last measurement was for model {performance.ModelVersion}; it is measured again for {EntryProjection.ModelVersion} automatically.");
        }

        return new PredictionAnalytics
        {
            ModelVersion = EntryProjection.ModelVersion,
            CompletedLotteries = finished.Select(o => o.CycleStart).Distinct().Count(),
            UniquePlots = observations.Select(o => Place(o.World, o.District, o.Ward, o.Plot)).Concat(outcomes.Select(o => Place(o.World, o.District, o.Ward, o.Plot))).Distinct(StringComparer.Ordinal).Count(),
            Observations = observations.Count,
            FlaggedObservations = flagged,
            ConfirmedFinals = confirmed.Count,
            SharedFinals = sharedFinished,
            OldestObservation = observations.Count == 0 ? null : observations.Min(o => o.ObservedAt),
            Worlds = worlds,
            SupplyCensuses = (history.Supply ?? []).Count,
            LearningFinals = finished.Count + sharedFinished,
            GrowthLearned = projection?.HasLearned ?? false,
            SupplyOn = projection?.UsesSupply ?? false,
            Performance = performance is { } p && p.ModelVersion == EntryProjection.ModelVersion ? p : null,
            Warnings = warnings,
        };
    }

    /// <summary>"12%".</summary>
    public static string Percent(double share) => share.ToString("0%", CultureInfo.InvariantCulture);

    /// <summary>
    /// Describes a measured result in plain words, or why there isn't one yet: "about 18% off on average, final inside
    /// the range 47% of the time (aim 50%)", or "Not enough yet: 12 of 30 projections, 1 of 3 lotteries".
    /// </summary>
    public static string Describe(PerformanceBucket? bucket)
    {
        if (bucket is null || bucket.Forecasts == 0)
        {
            return "No finished lotteries to check yet";
        }

        if (!bucket.Reliable)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"Not enough yet: {bucket.Forecasts} of {MetricSet.ReliableCount} projections, {bucket.Lotteries} of {MetricSet.ReliableCycles} lotteries");
        }

        return $"{ErrorText(bucket.MeanLogError)}, final inside the range {(bucket.Coverage is { } c ? Percent(c) : "—")} of the time (aim 50%)";
    }

    /// <summary>"about 18% off on average" from a mean log error.</summary>
    public static string ErrorText(double? meanLogError) =>
        meanLogError is not { } e ? "—" : $"about {Percent(Math.Exp(e) - 1)} off on average";

    /// <summary>
    /// Writes a diagnostics report a player can choose to share when asking for help: versions, settings that
    /// affect predictions, data counts, measured results and warnings. It never includes character names, gil,
    /// entries, houses or anything else personal; only counts and world names (public game data).
    /// </summary>
    public string Diagnostics(IReadOnlyDictionary<string, string> settings, HistoryStats storage, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(storage);
        var md = new StringBuilder();
        void Line(string text) => md.AppendLine(text);
        Line("# EstateKeeper diagnostics");
        Line(string.Empty);
        Line($"Created {now.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC. Contains no character names, gil, entries or houses.");
        Line(string.Empty);
        Line("## Versions");
        Line($"- Prediction model: {ModelVersion}");
        Line($"- Storage schema: {SchemaVersion}");
        Line($"- History file format: {HistoryFormat}");
        foreach (var (key, value) in settings.Where(kv => kv.Key.StartsWith("version.", StringComparison.Ordinal)))
        {
            Line($"- {key["version.".Length..]}: {value}");
        }

        Line(string.Empty);
        Line("## Settings");
        foreach (var (key, value) in settings.Where(kv => !kv.Key.StartsWith("version.", StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            Line($"- {key}: {value}");
        }

        Line(string.Empty);
        Line("## Data collected");
        Line($"- Completed lotteries recorded: {CompletedLotteries}");
        Line($"- Unique plots observed: {UniquePlots}");
        Line($"- Entry counts kept: {Observations} ({FlaggedObservations} flagged as unreliable)");
        Line($"- Confirmed final results: {ConfirmedFinals} (plus {SharedFinals} shipped)");
        Line($"- Housing supply snapshots: {SupplyCensuses}");
        Line($"- Oldest count: {(OldestObservation is { } o ? o.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "none")}");
        Line($"- Recorded projections: {storage.Predictions}");
        Line($"- History file: {(storage.FileBytes is { } b ? Size(b) : "not written yet")}");
        Line(string.Empty);
        Line("| World | Data centre | Plots | Counts | Confirmed finals | Lotteries |");
        Line("|---|---|---|---|---|---|");
        foreach (var w in Worlds)
        {
            Line($"| {w.World} | {w.DataCentre ?? "?"} | {w.Plots} | {w.Observations} | {w.ConfirmedFinals} | {w.Lotteries} |");
        }

        Line(string.Empty);
        Line("## Learning");
        Line($"- Final results learned from: {LearningFinals}");
        Line($"- Bidding growth learned: {(GrowthLearned ? "yes" : "not yet (built-in curve)")}");
        Line($"- Supply adjustments: {(SupplyOn ? "on" : "off")}{(Performance is { } sp ? $" ({sp.SupplyNote})" : string.Empty)}");
        Line(string.Empty);
        Line("## Evaluation (finished lotteries only)");
        if (Performance is not { } p)
        {
            Line("- Not measured yet for this model.");
        }
        else
        {
            Line($"- Measured {p.MeasuredAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC on {p.Lotteries} lotteries, {p.Forecasts} projections.");
            Line($"- Overall: {Describe(p.Overall)}");
            foreach (var group in new[] { ("By time left", p.Buckets), ("By size", p.BySize), ("By buyers", p.ByBuyers), ("Baselines (same projections)", p.Baselines) })
            {
                Line(string.Empty);
                Line($"### {group.Item1}");
                foreach (var bucket in group.Item2)
                {
                    Line(string.Create(CultureInfo.InvariantCulture,
                        $"- {bucket.Name}: {bucket.Forecasts} projections, {bucket.Lotteries} lotteries, mean log error {bucket.MeanLogError?.ToString("0.000", CultureInfo.InvariantCulture) ?? "—"}, coverage {(bucket.Coverage is { } c ? Percent(c) : "—")}, scale {bucket.IntervalScale:0.00}, {(bucket.Reliable ? "reliable" : "not enough data")}"));
                }
            }
        }

        Line(string.Empty);
        Line("## Data quality");
        if (Warnings.Count == 0)
        {
            Line("- No warnings.");
        }

        foreach (var warning in Warnings)
        {
            Line($"- {warning}");
        }

        return md.ToString();
    }

    /// <summary>"12.3 MB".</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024.0:0.0} MB"),
        >= 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0} KB"),
        _ => $"{bytes} bytes",
    };
}
