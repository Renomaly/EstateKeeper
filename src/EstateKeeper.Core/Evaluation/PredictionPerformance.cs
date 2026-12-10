using EstateKeeper.Core.History;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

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
        var replay = Backtester.Run(data, clock, [model], now);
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

        return new PredictionPerformance(EntryProjection.ModelVersion, now, replay.Cycles.Count, cases.Count, buckets);
    }
}
