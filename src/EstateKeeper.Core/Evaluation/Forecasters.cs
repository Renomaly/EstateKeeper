using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Evaluation;

/// <summary>A projected final count with its range.</summary>
public readonly record struct Forecast(int Low, int Likely, int High);

/// <summary>What a forecaster is asked about: one plot, its latest count, and when that count was seen.</summary>
/// <param name="Plot">The plot.</param>
/// <param name="Entries">The latest count seen by the prediction time.</param>
/// <param name="Progress">How far through the entry period the prediction is made (0 to 1).</param>
/// <param name="SeenProgress">How far through the entry period the count was seen.</param>
public sealed record ForecastQuestion(PlotTraits Plot, int Entries, double Progress, double SeenProgress);

/// <summary>A model that can be trained on what was known at a point in time, then asked for forecasts.</summary>
public interface IForecastModel
{
    /// <summary>Gets the model's name in reports.</summary>
    string Name { get; }

    /// <summary>Trains on <paramref name="known"/>, which must already be limited to what was known at <paramref name="at"/>.</summary>
    Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at);
}

/// <summary>The current engine (EntryProjection), with the given settings.</summary>
public sealed class CurrentModel(PredictionSettings? settings = null, string? name = null) : IForecastModel
{
    /// <inheritdoc/>
    public string Name { get; } = name ?? EntryProjection.ModelVersion;

    /// <summary>Gets the settings used.</summary>
    public PredictionSettings Settings { get; } = settings ?? PredictionSettings.Default;

    /// <inheritdoc/>
    public Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at)
    {
        var projection = new EntryProjection(known, clock, at, Settings);
        return q => projection.Project(q.Entries, q.Progress, q.Plot, q.SeenProgress) is { } p ? new Forecast(p.Low, p.Likely, p.High) : null;
    }
}

/// <summary>Baseline: the count now, with no growth at all.</summary>
public sealed class CurrentCountModel : IForecastModel
{
    /// <inheritdoc/>
    public string Name => "current count";

    /// <inheritdoc/>
    public Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at) =>
        q => new Forecast(q.Entries, q.Entries, q.Entries);
}

/// <summary>Baseline: one growth curve shared by every plot (no layers, no history of demand).</summary>
public sealed class SharedGrowthModel : IForecastModel
{
    /// <inheritdoc/>
    public string Name => "shared growth";

    /// <inheritdoc/>
    public Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at)
    {
        var demand = new DemandModel(known, clock, at);
        var growth = new GrowthModel(known, clock, at, demand);
        return q =>
        {
            var point = growth.At((1 - q.SeenProgress) * growth.PeriodHours);
            var mu = Math.Log((q.Entries / point.Share) + 1);
            var sd = Math.Sqrt(point.Spread + (1.0 / (q.Entries + 1)));
            int Count(double u) => (int)Math.Clamp(Math.Round(Math.Exp(u) - 1), q.Entries, Math.Max(q.Entries, 1_000_000));
            return new Forecast(Count(mu - (0.674 * sd)), Count(mu), Count(mu + (0.674 * sd)));
        };
    }
}

/// <summary>
/// Baseline: the average final count of comparable plots (same world, district, size and buyers; else same world,
/// size and buyers; else same size and buyers) from lotteries already finished, never below the count now.
/// </summary>
public sealed class ComparableAverageModel : IForecastModel
{
    /// <inheritdoc/>
    public string Name => "comparable average";

    /// <inheritdoc/>
    public Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at)
    {
        var finals = (known.Outcomes ?? [])
            .Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null && o.Size is not null && clock.CycleFrom(o.CycleStart).ResultsStartAt <= at)
            .ToList();
        return q =>
        {
            var p = q.Plot;
            bool Kind(CycleOutcome o) => o.Size == p.Size && (o.Personal ?? false) == p.Personal && (o.FreeCompany ?? false) == p.FreeCompany;
            bool World(CycleOutcome o) => o.World.Equals(p.World, StringComparison.OrdinalIgnoreCase);
            var group = finals.Where(o => Kind(o) && World(o) && o.District == p.District).ToList();
            if (group.Count < 3)
            {
                group = finals.Where(o => Kind(o) && World(o)).ToList();
            }

            if (group.Count < 3)
            {
                group = finals.Where(Kind).ToList();
            }

            if (group.Count == 0)
            {
                return null;
            }

            var sorted = group.Select(o => (double)o.ConfirmedEntries!.Value).Order().ToList();
            int AtLeast(double v) => Math.Max(q.Entries, (int)Math.Round(v));
            return new Forecast(AtLeast(Stats.Quantile(sorted, 0.25)), AtLeast(sorted.Average()), AtLeast(Stats.Quantile(sorted, 0.75)));
        };
    }
}

/// <summary>
/// Baseline: EstateKeeper's original projection ("growth-1"): a built-in growth multiplier per fifth of the entry period,
/// replaced per stage by quartiles learned from finished periods once there are 8 samples (5 for the same kind of plot).
/// </summary>
public sealed class OriginalModel : IForecastModel
{
    private static readonly (double Low, double Likely, double High)[] Guess =
    [
        (1.8, 2.6, 4.0),
        (1.4, 1.8, 2.5),
        (1.2, 1.45, 1.8),
        (1.08, 1.2, 1.4),
        (1.0, 1.05, 1.15),
    ];

    /// <inheritdoc/>
    public string Name => "growth-1 (original)";

    /// <inheritdoc/>
    public Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at)
    {
        var samples = Enumerable.Range(0, 5).Select(_ => new List<double>()).ToArray();
        var byKind = new Dictionary<(ResidentialDistrict, PlotSize?, bool, bool), List<double>[]>();
        var counts = (known.Observations ?? []).Where(o => o.IsUsable && o.Phase == ObservedPhase.Entry).ToLookup(o => o.Key);
        foreach (var outcome in (known.Outcomes ?? []).Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null))
        {
            var cycle = clock.CycleFrom(outcome.CycleStart);
            if (cycle.ResultsStartAt > at)
            {
                continue;
            }

            var final = outcome.ConfirmedEntries!.Value;
            var kind = (outcome.District, outcome.Size, outcome.Personal ?? false, outcome.FreeCompany ?? false);
            foreach (var seen in counts[outcome.Key].Where(o => o.Entries > 0 && o.Entries <= final))
            {
                var stage = EntryProjection.Stage(EntryProjection.Progress(cycle, seen.ObservedAt));
                var ratio = (double)final / seen.Entries;
                samples[stage].Add(ratio);
                if (outcome.Size is not null)
                {
                    if (!byKind.TryGetValue(kind, out var perStage))
                    {
                        perStage = Enumerable.Range(0, 5).Select(_ => new List<double>()).ToArray();
                        byKind[kind] = perStage;
                    }

                    perStage[stage].Add(ratio);
                }
            }
        }

        static (double, double, double)? Quartiles(List<double> list, int needed)
        {
            if (list.Count < needed)
            {
                return null;
            }

            var sorted = list.Order().ToList();
            return (Stats.Quantile(sorted, 0.25), Stats.Quantile(sorted, 0.5), Stats.Quantile(sorted, 0.75));
        }

        var learned = samples.Select(l => Quartiles(l, 8)).ToArray();
        var learnedKind = byKind.ToDictionary(k => k.Key, k => k.Value.Select(l => Quartiles(l, 5)).ToArray());
        return q =>
        {
            var stage = EntryProjection.Stage(q.SeenProgress);
            if (q.Entries <= 0)
            {
                return q.Progress >= 0.8 ? new Forecast(0, 0, 1) : null;
            }

            var growth = learnedKind.TryGetValue(q.Plot.Kind, out var perStage) && perStage[stage] is { } k ? k : learned[stage] ?? Guess[stage];
            int Count(double ratio) => (int)Math.Clamp(Math.Round(q.Entries * Math.Max(1, ratio)), q.Entries, Math.Max(q.Entries, 1_000_000));
            var low = Count(growth.Item1);
            var high = Math.Max(Count(growth.Item3), low);
            return new Forecast(low, Math.Clamp(Count(growth.Item2), low, high), high);
        };
    }
}
