using System.Globalization;
using System.Text;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Evaluation;

/// <summary>One model's results on the evaluation lotteries.</summary>
/// <param name="Model">The model.</param>
/// <param name="Overall">All its forecasts.</param>
/// <param name="Ranking">How well it orders plots by competition.</param>
/// <param name="Breakdowns">Results by dimension, then by bucket.</param>
public sealed record ModelResult(string Model, MetricSet Overall, RankingScore Ranking, IReadOnlyDictionary<string, IReadOnlyList<(string Bucket, MetricSet Metrics)>> Breakdowns);

/// <summary>One tried setting and its tuning score.</summary>
/// <param name="Setting">What was changed.</param>
/// <param name="TuningLogError">Mean log error on the tuning lotteries (lower is better).</param>
public sealed record TuningTrial(string Setting, double? TuningLogError);

/// <summary>What tuning found. Settings are only recommended when they also do better on lotteries held back from tuning.</summary>
/// <param name="Ran">Whether there was enough data to tune.</param>
/// <param name="Trials">Each setting tried.</param>
/// <param name="Recommended">The recommended changes (empty to keep the defaults).</param>
/// <param name="IntervalScale">The range width multiplier that brings tuning coverage closest to 50%, or null.</param>
/// <param name="Note">Plain-language outcome.</param>
public sealed record TuningResult(bool Ran, IReadOnlyList<TuningTrial> Trials, IReadOnlyList<string> Recommended, double? IntervalScale, string Note);

/// <summary>The full evaluation.</summary>
public sealed record BacktestReport
{
    /// <summary>Gets when it was run.</summary>
    public required DateTimeOffset RunAt { get; init; }

    /// <summary>Gets finished lotteries with counts and final counts.</summary>
    public required int Cycles { get; init; }

    /// <summary>Gets the oldest lotteries used only for tuning (0 when there weren't enough to split).</summary>
    public required int TuningCycles { get; init; }

    /// <summary>Gets the lotteries the results below are measured on.</summary>
    public required int EvaluationCycles { get; init; }

    /// <summary>Gets forecast moments on the evaluation lotteries.</summary>
    public required int Cases { get; init; }

    /// <summary>Gets plot checkpoints with no count yet.</summary>
    public required int SkippedNoCount { get; init; }

    /// <summary>Gets plots with counts but no confirmed final count.</summary>
    public required int SkippedUnconfirmed { get; init; }

    /// <summary>Gets each model's results.</summary>
    public required IReadOnlyList<ModelResult> Results { get; init; }

    /// <summary>Gets the current model against each baseline.</summary>
    public required IReadOnlyList<Comparison> Comparisons { get; init; }

    /// <summary>Gets what tuning found.</summary>
    public required TuningResult Tuning { get; init; }

    /// <summary>Gets plain-language limitations.</summary>
    public required IReadOnlyList<string> Limitations { get; init; }

    /// <summary>Writes the report as Markdown.</summary>
    public string ToMarkdown()
    {
        var c = CultureInfo.InvariantCulture;
        string N(double? v, string format = "0.0") => v is { } x ? x.ToString(format, c) : "–";
        string P(double? v) => v is { } x ? (x * 100).ToString("0", c) + "%" : "–";
        var sb = new StringBuilder();
        sb.AppendLine("# EstateKeeper prediction backtest");
        sb.AppendLine();
        sb.AppendLine(c, $"Run {RunAt:yyyy-MM-dd HH:mm} UTC. {Cycles} finished lotteries with counts; {TuningCycles} used for tuning, {EvaluationCycles} for evaluation; {Cases} forecasts evaluated. Skipped: {SkippedNoCount} plot checkpoints with no count yet, {SkippedUnconfirmed} plots with no confirmed final count.");
        sb.AppendLine();
        if (Limitations.Count > 0)
        {
            sb.AppendLine("## Limitations");
            sb.AppendLine();
            foreach (var l in Limitations)
            {
                sb.AppendLine(c, $"- {l}");
            }

            sb.AppendLine();
        }

        sb.AppendLine("## Models");
        sb.AppendLine();
        sb.AppendLine("Ranges are 25th to 75th percentiles, so about 50% coverage is right. Metrics marked * have fewer than " + MetricSet.ReliableCount.ToString(c) + " forecasts or come from fewer than " + MetricSet.ReliableCycles.ToString(c) + " lotteries, and can't yet be relied on.");
        sb.AppendLine();
        sb.AppendLine("| Model | Forecasts | MAE | Median AE | RMSE | Bias | Coverage | Mean width | Order right | Quietest third right |");
        sb.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (var r in Results)
        {
            var m = r.Overall;
            var star = m.Reliable ? string.Empty : "*";
            var rankStar = r.Ranking.Reliable ? string.Empty : "*";
            sb.AppendLine(c, $"| {r.Model} | {m.Count}{star} | {N(m.MeanAbsoluteError)} | {N(m.MedianAbsoluteError)} | {N(m.RootMeanSquaredError)} | {N(m.Bias, "+0.0;-0.0;0.0")} | {P(m.Coverage)} | {N(m.MeanWidth)} | {P(r.Ranking.Concordance)}{rankStar} | {P(r.Ranking.QuietPrecision)}{rankStar} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Against simpler baselines");
        sb.AppendLine();
        sb.AppendLine("Difference in absolute error per lottery (negative = the current model is closer), with a 95% interval across lotteries.");
        sb.AppendLine();
        sb.AppendLine("| Baseline | Shared forecasts | Lotteries | Mean difference | 95% interval | Verdict |");
        sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
        foreach (var cmp in Comparisons)
        {
            var interval = cmp.Low95 is null ? "–" : $"{N(cmp.Low95, "+0.0;-0.0;0.0")} to {N(cmp.High95, "+0.0;-0.0;0.0")}";
            sb.AppendLine(c, $"| {cmp.Baseline} | {cmp.Forecasts} | {cmp.Cycles} | {N(cmp.MeanDifference, "+0.0;-0.0;0.0")} | {interval} | {cmp.Verdict} |");
        }

        if (Results.FirstOrDefault() is { } main)
        {
            foreach (var (dimension, buckets) in main.Breakdowns)
            {
                sb.AppendLine();
                sb.AppendLine(c, $"## {main.Model} by {dimension.ToLowerInvariant()}");
                sb.AppendLine();
                sb.AppendLine("| Bucket | Forecasts | MAE | Bias | Coverage | Mean width |");
                sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
                foreach (var (bucket, m) in buckets)
                {
                    sb.AppendLine(c, $"| {bucket} | {m.Count}{(m.Reliable ? string.Empty : "*")} | {N(m.MeanAbsoluteError)} | {N(m.Bias, "+0.0;-0.0;0.0")} | {P(m.Coverage)} | {N(m.MeanWidth)} |");
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Tuning");
        sb.AppendLine();
        sb.AppendLine(Tuning.Note);
        if (Tuning.Trials.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("| Setting | Mean log error (tuning lotteries) |");
            sb.AppendLine("| --- | --- |");
            foreach (var t in Tuning.Trials)
            {
                sb.AppendLine(c, $"| {t.Setting} | {N(t.TuningLogError, "0.000")} |");
            }
        }

        return sb.ToString();
    }
}

/// <summary>
/// Runs the whole Phase 4 evaluation: a chronological replay, the current model against baselines, breakdowns,
/// conservative tuning on the oldest lotteries, and checks on the lotteries held back.
/// </summary>
public static class Evaluator
{
    /// <summary>Gets the baselines, in report order.</summary>
    public static IReadOnlyList<IForecastModel> Baselines { get; } =
        [new OriginalModel(), new CurrentCountModel(), new SharedGrowthModel(), new ComparableAverageModel()];

    /// <summary>Evaluates on <paramref name="data"/> as of <paramref name="now"/>.</summary>
    public static BacktestReport Run(LotteryHistoryData data, LotteryClock clock, DateTimeOffset now, BacktestOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        options ??= new BacktestOptions();
        var current = new CurrentModel();
        var withSupply = new CurrentModel(PredictionSettings.Default with { UseSupply = true }, PredictionPerformance.WithSupply);
        var models = new List<IForecastModel> { current, withSupply };
        models.AddRange(Baselines);

        var replay = Backtester.Run(data, clock, models, now, options);
        var limitations = new List<string>();
        var split = replay.Cycles.Count >= options.MinCyclesForSplit;
        var tuningCycles = split ? replay.Cycles.Take((int)Math.Floor(replay.Cycles.Count * options.TuningShare)).ToHashSet() : [];
        var evaluation = replay.Cases.Where(c => !tuningCycles.Contains(c.CycleStart)).ToList();
        var tuningCases = replay.Cases.Where(c => tuningCycles.Contains(c.CycleStart)).ToList();

        if (replay.Cycles.Count == 0)
        {
            limitations.Add("No finished lottery has both entry-period counts and a confirmed final count yet, so nothing can be evaluated. Counts are collected automatically from the live connection; results need at least one full lottery.");
        }
        else if (!split)
        {
            limitations.Add($"Only {replay.Cycles.Count} finished lotteries: too few to hold some back for tuning (needs {options.MinCyclesForSplit}). All of them are used for evaluation and nothing is tuned.");
        }

        if (replay.Cycles.Count is > 0 and < 10)
        {
            limitations.Add("Results from fewer than 10 lotteries say little about how the models do across seasons, patches or busy weeks.");
        }

        var results = models.Select(m => Result(m.Name, evaluation, options)).ToList();
        foreach (var r in results.Where(r => !r.Overall.Reliable))
        {
            limitations.Add($"{r.Model}: {r.Overall.Count} forecasts from {evaluation.Select(c => c.CycleStart).Distinct().Count()} lotteries (needs {options.ReliableCount} forecasts from {MetricSet.ReliableCycles} lotteries); its metrics can't be evaluated reliably yet.");
        }

        var comparisons = Baselines.Select(b => Backtester.Compare(evaluation, current.Name, b.Name, options.MinCyclesForComparison)).ToList();
        comparisons.Add(Backtester.Compare(evaluation, withSupply.Name, current.Name, options.MinCyclesForComparison));
        limitations.Add("Supply: " + PredictionPerformance.CompareSupply(evaluation, current.Name).Note);
        var tuning = split ? Tune(data, clock, now, options, tuningCycles, replay, evaluation) : new TuningResult(false, [], [], null, "Not enough finished lotteries to tune without overfitting; defaults kept.");

        return new BacktestReport
        {
            RunAt = now,
            Cycles = replay.Cycles.Count,
            TuningCycles = tuningCycles.Count,
            EvaluationCycles = replay.Cycles.Count - tuningCycles.Count,
            Cases = evaluation.Count,
            SkippedNoCount = replay.SkippedNoCount,
            SkippedUnconfirmed = replay.SkippedUnconfirmed,
            Results = results,
            Comparisons = comparisons,
            Tuning = tuning,
            Limitations = limitations,
        };
    }

    /// <summary>Measures one model with breakdowns.</summary>
    public static ModelResult Result(string model, IReadOnlyCollection<EvaluationCase> cases, BacktestOptions options)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(options);
        var mine = cases.Where(c => c.Forecasts.ContainsKey(model)).ToList();
        var breakdowns = Backtester.Dimensions.ToDictionary(
            d => d.Key,
            d => (IReadOnlyList<(string, MetricSet)>)mine.GroupBy(d.Value)
                .OrderBy(g => Order(g.Key))
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => (g.Key, MetricSet.Of(Backtester.ScoresFor(g, model), options.ReliableCount, g.Select(c => c.CycleStart).Distinct().Count())))
                .ToList());
        return new ModelResult(model, MetricSet.Of(Backtester.ScoresFor(mine, model), options.ReliableCount, mine.Select(c => c.CycleStart).Distinct().Count()), Backtester.RankingFor(mine, model), breakdowns);
    }

    /// <summary>Gets the range width multiplier (0.2 to 3) whose coverage is closest to 50% on the given forecasts.</summary>
    public static double? CalibrateIntervals(IReadOnlyCollection<EvaluationCase> cases, string model)
    {
        ArgumentNullException.ThrowIfNull(cases);
        var mine = cases.Where(c => c.Forecasts.ContainsKey(model)).ToList();
        if (mine.Count < MetricSet.ReliableCount)
        {
            return null;
        }

        double? best = null;
        var bestGap = double.MaxValue;
        for (var scale = 0.2; scale <= 3.0001; scale += 0.1)
        {
            var hits = mine.Count(c =>
            {
                var f = c.Forecasts[model];
                var low = EntryProjection.Scale(f.Low, f.Likely, c.Entries, scale);
                var high = EntryProjection.Scale(f.High, f.Likely, c.Entries, scale);
                return c.Final >= low && c.Final <= high;
            });
            var gap = Math.Abs((hits / (double)mine.Count) - 0.5);
            if (gap < bestGap - 1e-9)
            {
                bestGap = gap;
                best = Math.Round(scale, 1);
            }
        }

        return best;
    }

    private static TuningResult Tune(LotteryHistoryData data, LotteryClock clock, DateTimeOffset now, BacktestOptions options, HashSet<DateTimeOffset> tuningCycles, Replay replay, List<EvaluationCase> evaluation)
    {
        var d = PredictionSettings.Default;
        var spread = d.LayerSpread;
        var candidates = new List<(string Name, PredictionSettings Settings)>
        {
            ("defaults", d),
            ("recency half-life 90 days", d with { HalfLifeDays = 90 }),
            ("recency half-life 365 days", d with { HalfLifeDays = 365 }),
            ("hierarchy spread ×0.5 (lean on broad layers)", d with { LayerSpread = spread.Select(v => v * 0.5).ToList() }),
            ("hierarchy spread ×2 (lean on specific layers)", d with { LayerSpread = spread.Select(v => v * 2).ToList() }),
            ("growth shrink weight 1.5", d with { GrowthShrinkWeight = 1.5 }),
            ("growth shrink weight 6", d with { GrowthShrinkWeight = 6 }),
            ("current activity weight up (burstiness 0.1 / early 0.4)", d with { BaseBurstiness = 0.1, EarlyBurstiness = 0.4 }),
            ("current activity weight down (burstiness 0.4 / early 1.6)", d with { BaseBurstiness = 0.4, EarlyBurstiness = 1.6 }),
            ("popularity reference group 3", d with { ReferenceGroupSize = 3 }),
            ("popularity reference group 8", d with { ReferenceGroupSize = 8 }),
        };

        double? Score(PredictionSettings settings, IReadOnlySet<DateTimeOffset> cycles)
        {
            var model = new CurrentModel(settings, "candidate");
            var r = Backtester.Run(data, clock, [model], now, options, cycles);
            return MetricSet.Of(Backtester.ScoresFor(r.Cases, "candidate")).MeanLogError;
        }

        var trials = candidates.Select(c => new TuningTrial(c.Name, Score(c.Settings, tuningCycles))).ToList();
        var baseline = trials[0].TuningLogError;
        var interval = CalibrateIntervals(replay.Cases.Where(c => tuningCycles.Contains(c.CycleStart)).ToList(), EntryProjection.ModelVersion);
        if (baseline is null)
        {
            return new TuningResult(true, trials, [], interval, "The tuning lotteries had no forecasts to score; defaults kept.");
        }

        // Only clear wins on the tuning lotteries (2% or more) are candidates, and only if they also help on the held-back ones.
        var winners = trials.Skip(1).Where(t => t.TuningLogError is { } e && e <= baseline.Value * 0.98).OrderBy(t => t.TuningLogError).ToList();
        if (winners.Count == 0)
        {
            return new TuningResult(true, trials, [], interval, "No setting beat the defaults by 2% or more on the tuning lotteries; defaults kept." + IntervalNote(interval));
        }

        var best = candidates.First(c => c.Name == winners[0].Setting);
        var evaluationCycles = evaluation.Select(c => c.CycleStart).ToHashSet();
        var heldDefault = Score(d, evaluationCycles);
        var heldBest = Score(best.Settings, evaluationCycles);
        return heldBest < heldDefault
            ? new TuningResult(true, trials, [best.Name], interval, $"\"{best.Name}\" did best on the tuning lotteries and also on the held-back ones (mean log error {heldBest:0.000} vs {heldDefault:0.000}); recommended." + IntervalNote(interval))
            : new TuningResult(true, trials, [], interval, $"\"{best.Name}\" did best on the tuning lotteries but not on the held-back ones, so it would be overfitting; defaults kept." + IntervalNote(interval));
    }

    // Buckets with a natural order (hours left, count age, history, popularity) keep it; the rest sort by name.
    private static int Order(string bucket)
    {
        string[] known = ["under 1h", "1-6h", "6-24h", "over 24h", "none", "1-2 lotteries", "3+ lotteries", "Unknown", "VeryQuiet", "Quiet", "Average", "Popular", "HighlySought", "Small", "Medium", "Large"];
        var index = Array.IndexOf(known, bucket);
        if (index >= 0)
        {
            return index;
        }

        return bucket.EndsWith('h') && int.TryParse(bucket.AsSpan(0, bucket.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var hours) ? -hours : 0;
    }

    private static string IntervalNote(double? scale) => scale is { } s
        ? $" Ranges: a width multiplier of {s:0.0} brings tuning coverage closest to 50%" + (s <= 0.2 || s >= 3 ? " (the edge of the range tried, so the ranges are far off)." : ".")
        : " Ranges: too few tuning forecasts to calibrate.";
}
