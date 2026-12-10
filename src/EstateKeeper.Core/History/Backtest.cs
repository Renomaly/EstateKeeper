using EstateKeeper.Core.Evaluation;

namespace EstateKeeper.Core.History;

/// <summary>How past projections compared with confirmed final counts.</summary>
/// <param name="Compared">Projections that have a confirmed outcome.</param>
/// <param name="MeanAbsoluteError">Average distance between the likely count and the final count.</param>
/// <param name="WithinRange">Share of projections whose range held the final count, from 0 to 1.</param>
/// <param name="ByStage">The same, per stage of the entry period.</param>
public sealed record BacktestResult(int Compared, double MeanAbsoluteError, double WithinRange, IReadOnlyDictionary<int, (int Compared, double MeanAbsoluteError, double WithinRange)> ByStage);

/// <summary>Scores recorded projections against confirmed outcomes. Unconfirmed outcomes are never used.</summary>
public static class Backtest
{
    /// <summary>Scores projections, optionally for one model version only.</summary>
    public static BacktestResult Score(IEnumerable<PredictionRecord> predictions, IEnumerable<CycleOutcome> outcomes, string? modelVersion = null)
    {
        ArgumentNullException.ThrowIfNull(predictions);
        ArgumentNullException.ThrowIfNull(outcomes);
        var finals = outcomes
            .Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null)
            .GroupBy(o => o.Key)
            .ToDictionary(g => g.Key, g => g.First().ConfirmedEntries!.Value);
        var pairs = predictions
            .Where(p => modelVersion is null || p.ModelVersion == modelVersion)
            .Where(p => finals.ContainsKey(p.Key))
            .Select(p => (p.Stage, Error: Math.Abs(p.Likely - finals[p.Key]), Hit: finals[p.Key] >= p.Low && finals[p.Key] <= p.High))
            .ToList();

        static (int, double, double) Summarise(IReadOnlyCollection<(int Stage, int Error, bool Hit)> list) =>
            list.Count == 0 ? (0, 0, 0) : (list.Count, list.Average(x => x.Error), list.Count(x => x.Hit) / (double)list.Count);

        var (count, mae, within) = Summarise(pairs);
        var byStage = pairs.GroupBy(p => p.Stage).ToDictionary(g => g.Key, g => Summarise(g.ToList()));
        return new BacktestResult(count, mae, within, byStage);
    }

    /// <summary>
    /// Scores recorded (live, forward) projections per model version, on confirmed outcomes only, so versions can be
    /// compared on what they really projected at the time.
    /// </summary>
    public static IReadOnlyDictionary<string, MetricSet> ScoreVersions(IEnumerable<PredictionRecord> predictions, IEnumerable<CycleOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(predictions);
        ArgumentNullException.ThrowIfNull(outcomes);
        var finals = outcomes
            .Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null)
            .GroupBy(o => o.Key)
            .ToDictionary(g => g.Key, g => g.First().ConfirmedEntries!.Value);
        return predictions
            .Where(p => finals.ContainsKey(p.Key))
            .GroupBy(p => p.ModelVersion)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => MetricSet.Of(g.Select(p => new Scored(finals[p.Key], p.Low, p.Likely, p.High)).ToList()));
    }
}
