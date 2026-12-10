using EstateKeeper.Core.History;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Evaluation;

/// <summary>How past projections did at one stage of the entry period (by time left).</summary>
/// <param name="Name">The stage, such as "6-24h left".</param>
/// <param name="Forecasts">Projections measured.</param>
/// <param name="Lotteries">Lotteries they come from.</param>
/// <param name="Coverage">Share of finals inside the uncalibrated range (nominally 50%).</param>
/// <param name="MeanLogError">Mean of |ln(likely+1) − ln(final+1)| (0.1 is about 10% off; 0.5 about 65% off).</param>
/// <param name="IntervalScale">The range-width multiplier that brings coverage closest to 50% here, or 1 when not reliable.</param>
/// <param name="Reliable">Whether there are enough projections from enough lotteries to judge.</param>
public sealed record PerformanceBucket(string Name, int Forecasts, int Lotteries, double? Coverage, double? MeanLogError, double IntervalScale, bool Reliable)
{
    /// <summary>Gets a value indicating whether measured projections here were good: reliable, roughly calibrated and usually close.</summary>
    public bool Good => Reliable && MeanLogError is <= PredictionPerformance.GoodLogError && Coverage is >= 0.35;

    /// <summary>Gets a value indicating whether measured projections here were poor: reliable and often far off or badly calibrated.</summary>
    public bool Poor => Reliable && (MeanLogError is > PredictionPerformance.PoorLogError || Coverage is < 0.25);
}

/// <summary>
/// How the current projection method has done on this install's finished lotteries (Phase 4 backtesting, run
/// automatically). Used to calibrate range widths and to judge prediction confidence. Never shown as an accuracy
/// claim unless it is <see cref="PerformanceBucket.Reliable"/>.
/// </summary>
/// <param name="ModelVersion">The projection method measured; ignored when it differs from the current one.</param>
/// <param name="MeasuredAt">When it was measured.</param>
/// <param name="Lotteries">Finished lotteries replayed.</param>
/// <param name="Forecasts">Projections measured.</param>
/// <param name="Buckets">Results by time left, earliest stage first.</param>
public sealed record PredictionPerformance(string ModelVersion, DateTimeOffset MeasuredAt, int Lotteries, int Forecasts, IReadOnlyList<PerformanceBucket> Buckets)
{
    /// <summary>The name of the supply-adjusted model in backtests.</summary>
    public const string WithSupply = "with supply";

    /// <summary>
    /// Gets a value indicating whether housing-supply adjustments measurably improved projections on finished
    /// lotteries: clearly smaller errors (95% interval across lotteries) and at least 2% lower mean log error.
    /// Supply adjustments are only switched on when this is true.
    /// </summary>
    public bool SupplyHelps { get; init; }

    /// <summary>Gets results by plot size (all stages together).</summary>
    public IReadOnlyList<PerformanceBucket> BySize { get; init; } = [];

    /// <summary>Gets results by who may buy: "private", "free company" or "both" (all stages together).</summary>
    public IReadOnlyList<PerformanceBucket> ByBuyers { get; init; } = [];

    /// <summary>Gets results for the whole model, all stages together.</summary>
    public PerformanceBucket? Overall { get; init; }

    /// <summary>Gets simple baselines measured on exactly the same projections, for comparison.</summary>
    public IReadOnlyList<PerformanceBucket> Baselines { get; init; } = [];

    /// <summary>Gets what the with/without supply comparison found, in plain words.</summary>
    public string SupplyNote { get; init; } = "Not measured yet.";

    /// <summary>Mean log error at or below which projections count as good (about 20% off on average).</summary>
    public const double GoodLogError = 0.2;

    /// <summary>Mean log error above which projections count as poor (about 50% off on average).</summary>
    public const double PoorLogError = 0.4;

    /// <summary>The stage names, earliest first.</summary>
    public static IReadOnlyList<string> Stages { get; } = ["over 24h left", "6-24h left", "1-6h left", "under 1h left"];

    /// <summary>Gets the stage index for a number of hours left.</summary>
    public static int StageOf(double hoursLeft) => hoursLeft > 24 ? 0 : hoursLeft > 6 ? 1 : hoursLeft > 1 ? 2 : 3;

    /// <summary>Gets the result for the stage with <paramref name="hoursLeft"/> left, if measured.</summary>
    public PerformanceBucket? For(double hoursLeft) => Buckets.FirstOrDefault(b => b.Name == Stages[StageOf(hoursLeft)]);

    /// <summary>Gets the range-width multiplier for that stage: calibrated when reliable, otherwise 1.</summary>
    public double ScaleFor(double hoursLeft) => For(hoursLeft) is { Reliable: true } b ? b.IntervalScale : 1;

    /// <summary>
    /// Replays this install's finished lotteries with the current projection method (uncalibrated, so the
    /// measurement isn't flattered by its own calibration) and measures each stage. Nothing leaks from the future:
    /// see <see cref="Backtester.KnownAt"/>.
    /// </summary>
    public static PredictionPerformance Measure(LotteryHistoryData data, LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        var model = new CurrentModel();
        var withSupply = new CurrentModel(PredictionSettings.Default with { UseSupply = true }, WithSupply);
        IForecastModel[] baselines = [new CurrentCountModel(), new ComparableAverageModel(), new OriginalModel()];
        var replay = Backtester.Run(data, clock, [model, withSupply, .. baselines], now);
        var cases = replay.Cases.Where(c => c.Forecasts.ContainsKey(model.Name)).ToList();
        var buckets = new List<PerformanceBucket>();
        for (var i = 0; i < Stages.Count; i++)
        {
            var stage = cases.Where(c => StageOf(c.Checkpoint) == i).ToList();
            var lotteries = stage.Select(c => c.CycleStart).Distinct().Count();
            var metrics = MetricSet.Of(Backtester.ScoresFor(stage, model.Name), MetricSet.ReliableCount, lotteries);
            var scale = metrics.Reliable ? Evaluator.CalibrateIntervals(stage, model.Name) ?? 1 : 1;
            buckets.Add(new PerformanceBucket(Stages[i], metrics.Count, lotteries, metrics.Coverage, metrics.MeanLogError, scale, metrics.Reliable));
        }

        var (helps, note) = CompareSupply(replay.Cases, model.Name);
        return new PredictionPerformance(EntryProjection.ModelVersion, now, replay.Cycles.Count, cases.Count, buckets)
        {
            SupplyHelps = helps,
            SupplyNote = note,
            Overall = Bucket("all stages", cases, model.Name),
            BySize = cases.GroupBy(c => c.Size?.ToString() ?? "unknown size").OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => Bucket(g.Key, g.ToList(), model.Name)).ToList(),
            ByBuyers = cases.GroupBy(c => c.Buyers).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => Bucket(g.Key, g.ToList(), model.Name)).ToList(),

            // Baselines only on the projections the model also made, so the comparison is like for like.
            Baselines = baselines.Select(b => Bucket(b.Name, cases.Where(c => c.Forecasts.ContainsKey(b.Name)).ToList(), b.Name)).ToList(),
        };
    }

    /// <summary>Measures one group of projections (no calibration).</summary>
    private static PerformanceBucket Bucket(string name, List<EvaluationCase> cases, string model)
    {
        var lotteries = cases.Select(c => c.CycleStart).Distinct().Count();
        var metrics = MetricSet.Of(Backtester.ScoresFor(cases, model), MetricSet.ReliableCount, lotteries);
        return new PerformanceBucket(name, metrics.Count, lotteries, metrics.Coverage, metrics.MeanLogError, 1, metrics.Reliable);
    }

    /// <summary>Compares projections with and without supply adjustments on the same forecasts.</summary>
    public static (bool Helps, string Note) CompareSupply(IReadOnlyCollection<EvaluationCase> cases, string baseline)
    {
        ArgumentNullException.ThrowIfNull(cases);
        var both = cases.Where(c => c.Forecasts.ContainsKey(baseline) && c.Forecasts.ContainsKey(WithSupply)).ToList();
        var changed = both.Count(c => c.Forecasts[baseline] != c.Forecasts[WithSupply]);
        if (changed == 0)
        {
            return (false, both.Count == 0
                ? "No finished lotteries to compare yet; supply adjustments stay off."
                : "Supply adjustments changed no projections (no clear supply effect in the data, or too little full supply data); they stay off.");
        }

        var comparison = Backtester.Compare(both, WithSupply, baseline, 5);
        var without = MetricSet.Of(Backtester.ScoresFor(both, baseline)).MeanLogError ?? 0;
        var with = MetricSet.Of(Backtester.ScoresFor(both, WithSupply)).MeanLogError ?? 0;
        var helps = comparison.Verdict == "better" && with <= without * 0.98;
        var verdict = helps ? "they are switched on" : "they stay off";
        return (helps, string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"With supply vs without on {both.Count} projections from {comparison.Cycles} lotteries ({changed} changed): mean log error {with:0.000} vs {without:0.000}, per-lottery difference in absolute error {comparison.MeanDifference:+0.00;-0.00;0.00} ({comparison.Verdict}); {verdict}."));
    }
}
