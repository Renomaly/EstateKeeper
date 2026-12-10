namespace EstateKeeper.Core.Evaluation;

/// <summary>Small statistics helpers.</summary>
public static class Stats
{
    /// <summary>Gets a quantile (0 to 1) of already sorted values, interpolating between neighbours.</summary>
    public static double Quantile(IReadOnlyList<double> sorted, double q)
    {
        ArgumentNullException.ThrowIfNull(sorted);
        if (sorted.Count == 0)
        {
            return double.NaN;
        }

        var position = (sorted.Count - 1) * Math.Clamp(q, 0, 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }
}

/// <summary>One scored forecast: what was projected and what happened.</summary>
public readonly record struct Scored(int Final, int Low, int Likely, int High);

/// <summary>Accuracy of a set of forecasts. Null values mean there were no forecasts to measure.</summary>
/// <param name="Count">Forecasts measured.</param>
/// <param name="MeanAbsoluteError">Mean of |likely − final|, in entries.</param>
/// <param name="MedianAbsoluteError">Median of |likely − final|.</param>
/// <param name="RootMeanSquaredError">Root mean squared error; punishes big misses.</param>
/// <param name="Bias">Mean of likely − final: positive means overpredicting, negative underpredicting.</param>
/// <param name="Coverage">Share of finals inside the range (nominally 50%: ranges are 25th to 75th percentiles).</param>
/// <param name="MeanWidth">Mean of high − low.</param>
/// <param name="MeanLogError">Mean of |ln(likely+1) − ln(final+1)|: error relative to the plot's scale, used for tuning.</param>
/// <param name="Reliable">Whether there are enough forecasts for the numbers to mean much.</param>
public sealed record MetricSet(
    int Count,
    double? MeanAbsoluteError,
    double? MedianAbsoluteError,
    double? RootMeanSquaredError,
    double? Bias,
    double? Coverage,
    double? MeanWidth,
    double? MeanLogError,
    bool Reliable)
{
    /// <summary>The fewest forecasts a metric needs before it is called reliable.</summary>
    public const int ReliableCount = 30;

    /// <summary>The fewest lotteries a metric needs before it is called reliable (forecasts within one lottery move together).</summary>
    public const int ReliableCycles = 3;

    /// <summary>Measures a set of forecasts.</summary>
    /// <param name="scored">The forecasts.</param>
    /// <param name="reliableCount">The fewest forecasts for a reliable metric.</param>
    /// <param name="cycles">How many lotteries they come from, when known.</param>
    public static MetricSet Of(IReadOnlyCollection<Scored> scored, int reliableCount = ReliableCount, int? cycles = null)
    {
        ArgumentNullException.ThrowIfNull(scored);
        if (scored.Count == 0)
        {
            return new MetricSet(0, null, null, null, null, null, null, null, false);
        }

        var errors = scored.Select(s => (double)(s.Likely - s.Final)).ToList();
        var absolute = errors.Select(Math.Abs).Order().ToList();
        return new MetricSet(
            scored.Count,
            absolute.Average(),
            Stats.Quantile(absolute, 0.5),
            Math.Sqrt(errors.Average(e => e * e)),
            errors.Average(),
            scored.Count(s => s.Final >= s.Low && s.Final <= s.High) / (double)scored.Count,
            scored.Average(s => (double)(s.High - s.Low)),
            scored.Average(s => Math.Abs(Math.Log(s.Likely + 1.0) - Math.Log(s.Final + 1.0))),
            scored.Count >= reliableCount && (cycles ?? ReliableCycles) >= ReliableCycles);
    }
}

/// <summary>How well forecasts put plots in the right order of competition, within the same lottery and moment.</summary>
/// <param name="Pairs">Pairs of plots with different finals that were compared.</param>
/// <param name="Concordance">Share of those pairs put in the right order (ties in the forecast count half). 0.5 is chance.</param>
/// <param name="Groups">Groups (lottery, checkpoint, world) with at least three plots.</param>
/// <param name="QuietPrecision">Share of the plots forecast to be in the quietest third that really were.</param>
/// <param name="Reliable">Whether there are enough pairs and groups to judge.</param>
public sealed record RankingScore(int Pairs, double? Concordance, int Groups, double? QuietPrecision, bool Reliable)
{
    /// <summary>Scores ranking within groups of forecasts made at the same time for the same lottery.</summary>
    public static RankingScore Of(IEnumerable<IReadOnlyList<Scored>> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        double right = 0;
        var pairs = 0;
        var groupCount = 0;
        int quietHits = 0, quietPicked = 0;
        foreach (var group in groups.Where(g => g.Count >= 3))
        {
            groupCount++;
            for (var i = 0; i < group.Count; i++)
            {
                for (var j = i + 1; j < group.Count; j++)
                {
                    var (a, b) = (group[i], group[j]);
                    if (a.Final == b.Final)
                    {
                        continue;
                    }

                    pairs++;
                    var actual = Math.Sign(a.Final - b.Final);
                    var forecast = Math.Sign(a.Likely - b.Likely);
                    right += forecast == 0 ? 0.5 : forecast == actual ? 1 : 0;
                }
            }

            // Quietest third by forecast vs by final count (ties broken by position, the same way for both).
            var size = Math.Max(1, group.Count / 3);
            var indexed = group.Select((s, i) => (s, i)).ToList();
            var actualQuiet = indexed.OrderBy(x => x.s.Final).ThenBy(x => x.i).Take(size).Select(x => x.i).ToHashSet();
            var forecastQuiet = indexed.OrderBy(x => x.s.Likely).ThenBy(x => x.i).Take(size).Select(x => x.i).ToList();
            quietPicked += forecastQuiet.Count;
            quietHits += forecastQuiet.Count(actualQuiet.Contains);
        }

        return new RankingScore(
            pairs,
            pairs == 0 ? null : right / pairs,
            groupCount,
            quietPicked == 0 ? null : quietHits / (double)quietPicked,
            pairs >= 100 && groupCount >= 5);
    }
}
