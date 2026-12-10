using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Evaluation;

/// <summary>Options for a backtest.</summary>
public sealed record BacktestOptions
{
    /// <summary>Gets the moments forecasts are made at, in hours before entries close.</summary>
    public IReadOnlyList<int> Checkpoints { get; init; } = [96, 72, 48, 24, 12, 6, 3, 1];

    /// <summary>Gets the fewest finished lotteries needed before some are held back for tuning.</summary>
    public int MinCyclesForSplit { get; init; } = 6;

    /// <summary>Gets the share of the oldest lotteries used for tuning when there are enough.</summary>
    public double TuningShare { get; init; } = 0.6;

    /// <summary>Gets the fewest forecasts a metric needs before it is called reliable.</summary>
    public int ReliableCount { get; init; } = MetricSet.ReliableCount;

    /// <summary>Gets the fewest lotteries a model comparison needs before it gives a verdict.</summary>
    public int MinCyclesForComparison { get; init; } = 5;
}

/// <summary>One forecast moment: a plot in a finished lottery, at one checkpoint, and every model's forecast.</summary>
public sealed record EvaluationCase
{
    /// <summary>Gets the plot and lottery.</summary>
    public required PlotCycleKey Key { get; init; }

    /// <summary>Gets when entries for that lottery opened.</summary>
    public required DateTimeOffset CycleStart { get; init; }

    /// <summary>Gets the checkpoint, in hours before the close.</summary>
    public required int Checkpoint { get; init; }

    /// <summary>Gets when the forecast is made.</summary>
    public required DateTimeOffset PredictedAt { get; init; }

    /// <summary>Gets the latest count seen by then.</summary>
    public required int Entries { get; init; }

    /// <summary>Gets how old that count was, in hours.</summary>
    public required double CountAgeHours { get; init; }

    /// <summary>Gets the confirmed final count.</summary>
    public required int Final { get; init; }

    /// <summary>Gets the plot size.</summary>
    public PlotSize? Size { get; init; }

    /// <summary>Gets who could enter: "private", "free company" or "both".</summary>
    public required string Buyers { get; init; }

    /// <summary>Gets the world.</summary>
    public required string World { get; init; }

    /// <summary>Gets the plot's popularity band from what was known then.</summary>
    public required Popularity Popularity { get; init; }

    /// <summary>Gets how many confirmed lotteries the plot itself had by then.</summary>
    public required int PlotLotteries { get; init; }

    /// <summary>Gets each model's forecast, by model name (missing when the model gave none).</summary>
    public required IReadOnlyDictionary<string, Forecast> Forecasts { get; init; }
}

/// <summary>Everything a chronological replay produced.</summary>
/// <param name="Cases">Every forecast moment, oldest lottery first.</param>
/// <param name="Cycles">The finished lotteries replayed, oldest first.</param>
/// <param name="SkippedNoCount">Plot checkpoints in finished lotteries with no count seen yet (nothing to forecast from).</param>
/// <param name="SkippedUnconfirmed">Plots with counts in a finished lottery but no confirmed final count (never scored).</param>
public sealed record Replay(IReadOnlyList<EvaluationCase> Cases, IReadOnlyList<DateTimeOffset> Cycles, int SkippedNoCount, int SkippedUnconfirmed);

/// <summary>
/// Replays finished lotteries in time order. At every checkpoint each model is trained only on what was known at that
/// moment (counts seen by then, and final counts already shown by then), so no lottery's result, nor anything later,
/// can reach its own forecasts.
/// </summary>
public static class Backtester
{
    /// <summary>Gets the history as it stood at <paramref name="at"/>: nothing seen after it, and no final count not yet shown.</summary>
    public static LotteryHistoryData KnownAt(LotteryHistoryData data, LotteryClock clock, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        var observations = (data.Observations ?? []).Where(o => o.ObservedAt <= at).ToList();
        var resultsSeen = (data.Observations ?? []).Where(o => o.Phase == ObservedPhase.Results).Select(o => o.Key).ToHashSet();
        var resultsSeenBy = observations.Where(o => o.Phase == ObservedPhase.Results).Select(o => o.Key).ToHashSet();

        // A final count is known once its results period has started, and, when the player saw it themselves, once they had.
        var outcomes = (data.Outcomes ?? [])
            .Where(o => o.Status == OutcomeStatus.Confirmed
                && clock.CycleFrom(o.CycleStart).ResultsStartAt <= at
                && (!resultsSeen.Contains(o.Key) || resultsSeenBy.Contains(o.Key)))
            .ToList();
        var supply = (data.Supply ?? []).Where(c => c.ObservedAt <= at).ToList();
        return new LotteryHistoryData { Observations = observations, Outcomes = outcomes, Predictions = [], Supply = supply };
    }

    /// <summary>Replays every lottery whose results have started by <paramref name="now"/> (or only <paramref name="cycles"/>).</summary>
    public static Replay Run(
        LotteryHistoryData data,
        LotteryClock clock,
        IReadOnlyList<IForecastModel> models,
        DateTimeOffset now,
        BacktestOptions? options = null,
        IReadOnlySet<DateTimeOffset>? cycles = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(models);
        options ??= new BacktestOptions();

        var confirmed = (data.Outcomes ?? [])
            .Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null && clock.CycleFrom(o.CycleStart).ResultsStartAt <= now)
            .GroupBy(o => o.Key)
            .Select(g => g.First())
            .ToList();
        var entryCounts = (data.Observations ?? []).Where(o => o.IsUsable && o.Phase == ObservedPhase.Entry).ToLookup(o => o.Key);
        var finished = confirmed.Select(o => o.CycleStart.ToUniversalTime())
            .Where(c => entryCounts.Any(g => g.Key.CycleStart == c))
            .Distinct()
            .Order()
            .Where(c => cycles is null || cycles.Contains(c))
            .ToList();

        var cases = new List<EvaluationCase>();
        int skippedNoCount = 0, skippedUnconfirmed = 0;
        foreach (var start in finished)
        {
            var cycle = clock.CycleFrom(start);
            var finals = confirmed.Where(o => o.CycleStart.ToUniversalTime() == start).ToDictionary(o => o.Key);
            skippedUnconfirmed += entryCounts.Count(g => g.Key.CycleStart == start && !finals.ContainsKey(g.Key));

            foreach (var hours in options.Checkpoints.OrderDescending())
            {
                var at = cycle.ResultsStartAt.AddHours(-hours);
                if (at < cycle.EntryStartsAt)
                {
                    continue;
                }

                var known = KnownAt(data, clock, at);
                var trained = models.Select(m => (m.Name, Forecast: m.Train(known, clock, at))).ToList();
                var demand = new DemandModel(known, clock, at);
                foreach (var (key, outcome) in finals.OrderBy(f => f.Key.World, StringComparer.Ordinal).ThenBy(f => f.Key.District).ThenBy(f => f.Key.Ward).ThenBy(f => f.Key.Plot))
                {
                    var seen = entryCounts[key].Where(o => o.ObservedAt <= at).OrderBy(o => o.ObservedAt).ToList();
                    if (seen.Count == 0)
                    {
                        skippedNoCount++;
                        continue;
                    }

                    var latest = seen[^1];
                    var count = seen.Max(o => o.Entries);
                    var traits = new PlotTraits(outcome.World, outcome.District, outcome.Ward, outcome.Plot, outcome.Size ?? latest.Size,
                        outcome.Personal ?? latest.Personal ?? false, outcome.FreeCompany ?? latest.FreeCompany ?? false, outcome.Price ?? latest.Price);
                    var question = new ForecastQuestion(traits, count, EntryProjection.Progress(cycle, at), EntryProjection.Progress(cycle, latest.ObservedAt));
                    var forecasts = new Dictionary<string, Forecast>(StringComparer.Ordinal);
                    foreach (var (name, forecast) in trained)
                    {
                        if (forecast(question) is { } f)
                        {
                            forecasts[name] = f;
                        }
                    }

                    cases.Add(new EvaluationCase
                    {
                        Key = key,
                        CycleStart = start,
                        Checkpoint = hours,
                        PredictedAt = at,
                        Entries = count,
                        CountAgeHours = (at - latest.ObservedAt).TotalHours,
                        Final = outcome.ConfirmedEntries!.Value,
                        Size = traits.Size,
                        Buyers = traits.Personal && traits.FreeCompany ? "both" : traits.FreeCompany ? "free company" : "private",
                        World = traits.World,
                        Popularity = demand.PopularityOf(traits),
                        PlotLotteries = demand.Estimate(traits)?.History?.Lotteries ?? 0,
                        Forecasts = forecasts,
                    });
                }
            }
        }

        return new Replay(cases, finished, skippedNoCount, skippedUnconfirmed);
    }

    /// <summary>Gets one model's scored forecasts from a set of cases.</summary>
    public static List<Scored> ScoresFor(IEnumerable<EvaluationCase> cases, string model) =>
        cases.Where(c => c.Forecasts.ContainsKey(model)).Select(c => ToScored(c, c.Forecasts[model])).ToList();

    /// <summary>Scores ranking for one model, grouping forecasts made for the same lottery, checkpoint and world.</summary>
    public static RankingScore RankingFor(IEnumerable<EvaluationCase> cases, string model) =>
        RankingScore.Of(cases.Where(c => c.Forecasts.ContainsKey(model))
            .GroupBy(c => (c.CycleStart, c.Checkpoint, World: c.World.ToUpperInvariant()))
            .Select(g => (IReadOnlyList<Scored>)g.Select(c => ToScored(c, c.Forecasts[model])).ToList()));

    /// <summary>
    /// Compares a model with a baseline on the forecasts both made: the mean, per lottery, of the model's absolute error
    /// minus the baseline's, with a 95% interval across lotteries (lotteries, not forecasts, are treated as independent).
    /// </summary>
    public static Comparison Compare(IReadOnlyCollection<EvaluationCase> cases, string model, string baseline, int minCycles)
    {
        ArgumentNullException.ThrowIfNull(cases);
        var both = cases.Where(c => c.Forecasts.ContainsKey(model) && c.Forecasts.ContainsKey(baseline)).ToList();
        var perCycle = both.GroupBy(c => c.CycleStart)
            .Select(g => g.Average(c => Math.Abs(c.Forecasts[model].Likely - c.Final) - (double)Math.Abs(c.Forecasts[baseline].Likely - c.Final)))
            .ToList();
        if (perCycle.Count == 0)
        {
            return new Comparison(model, baseline, 0, 0, null, null, null, "no shared forecasts");
        }

        var mean = perCycle.Average();
        if (perCycle.Count < minCycles)
        {
            return new Comparison(model, baseline, both.Count, perCycle.Count, mean, null, null, $"not enough lotteries to tell (needs {minCycles})");
        }

        var sd = Math.Sqrt(perCycle.Sum(d => (d - mean) * (d - mean)) / (perCycle.Count - 1));
        var half = 1.96 * sd / Math.Sqrt(perCycle.Count);
        var verdict = mean + half < 0 ? "better" : mean - half > 0 ? "worse" : "no clear difference";
        return new Comparison(model, baseline, both.Count, perCycle.Count, mean, mean - half, mean + half, verdict);
    }

    /// <summary>Groups cases by a named dimension, for breakdowns.</summary>
    public static IReadOnlyDictionary<string, Func<EvaluationCase, string>> Dimensions { get; } = new Dictionary<string, Func<EvaluationCase, string>>
    {
        ["Time left"] = c => $"{c.Checkpoint}h",
        ["Size"] = c => c.Size?.ToString() ?? "unknown",
        ["Buyers"] = c => c.Buyers,
        ["World"] = c => c.World,
        ["Popularity"] = c => c.Popularity.ToString(),
        ["Count age"] = c => c.CountAgeHours < 1 ? "under 1h" : c.CountAgeHours < 6 ? "1-6h" : c.CountAgeHours < 24 ? "6-24h" : "over 24h",
        ["Plot history"] = c => c.PlotLotteries == 0 ? "none" : c.PlotLotteries <= 2 ? "1-2 lotteries" : "3+ lotteries",
    };

    private static Scored ToScored(EvaluationCase c, Forecast f) => new(c.Final, f.Low, f.Likely, f.High);
}

/// <summary>A model against a baseline. MeanDifference below zero means the model's errors are smaller.</summary>
/// <param name="Model">The model.</param>
/// <param name="Baseline">The baseline.</param>
/// <param name="Forecasts">Forecasts both made.</param>
/// <param name="Cycles">Lotteries they span.</param>
/// <param name="MeanDifference">Mean per-lottery difference in absolute error (model − baseline), in entries.</param>
/// <param name="Low95">Lower end of the 95% interval.</param>
/// <param name="High95">Upper end of the 95% interval.</param>
/// <param name="Verdict">"better", "worse", "no clear difference", or why it can't be told.</param>
public sealed record Comparison(string Model, string Baseline, int Forecasts, int Cycles, double? MeanDifference, double? Low95, double? High95, string Verdict);
