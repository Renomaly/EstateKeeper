using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Planning;

/// <summary>A projected final entry count: a likely value and a range.</summary>
/// <param name="Low">The low end of the likely range.</param>
/// <param name="Likely">The most likely final count.</param>
/// <param name="High">The high end of the likely range.</param>
/// <param name="Learned">Whether the growth came from logged cycles rather than the built-in guess.</param>
/// <param name="Basis">What the projection leans on, such as "12 similar plots", or empty for the built-in guess.</param>
public sealed record ProjectedEntries(int Low, int Likely, int High, bool Learned, string Basis = "");

/// <summary>What the projection knows about a plot besides its count.</summary>
public sealed record PlotTraits(string World, ResidentialDistrict District, int Ward, int Plot, PlotSize? Size, bool Personal, bool FreeCompany, long? Price = null)
{
    /// <summary>Gets the traits of a live plot.</summary>
    public static PlotTraits Of(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return new(plot.World, plot.District, plot.Ward, plot.Plot, plot.Size, plot.AllowsPersonal, plot.AllowsFreeCompany, plot.Price > 0 ? plot.Price : null);
    }

    internal (ResidentialDistrict, PlotSize?, bool, bool) Kind => (District, Size, Personal, FreeCompany);
}

/// <summary>
/// Projects how many entries a plot will have when entries close, from its count now and how far into
/// the 5-day entry period it is. Growth starts from a built-in guess (counts grow most early on) and switches,
/// stage by stage, to growth learned from the player's own logged cycles once there are enough of them.
/// What plots like this usually end with comes from <see cref="DemandModel"/> and is blended in by how much
/// evidence stands behind it.
/// </summary>
public sealed class EntryProjection
{
    /// <summary>The version recorded with each projection, for backtesting. Change it whenever the method changes.</summary>
    public const string ModelVersion = "hier-1";

    /// <summary>Samples a stage needs before learned growth replaces the guess.</summary>
    public const int SamplesNeeded = 8;

    /// <summary>Samples a stage needs before growth learned from similar plots is used.</summary>
    public const int KindSamplesNeeded = 5;

    private const int Stages = 5;

    // Built-in guess: final count ÷ count now, by stage of the entry period (low, likely, high).
    private static readonly (double Low, double Likely, double High)[] Guess =
    [
        (1.8, 2.6, 4.0),
        (1.4, 1.8, 2.5),
        (1.2, 1.45, 1.8),
        (1.08, 1.2, 1.4),
        (1.0, 1.05, 1.15),
    ];

    private readonly (double Low, double Likely, double High)?[] learned = new (double, double, double)?[Stages];
    private readonly Dictionary<(ResidentialDistrict, PlotSize?, bool, bool), (double Low, double Likely, double High)?[]> kindGrowth = [];
    private readonly DemandModel demand;

    /// <summary>Learns growth from finished entry periods in <paramref name="history"/>.</summary>
    /// <param name="history">The player's own history.</param>
    /// <param name="clock">The lottery clock.</param>
    /// <param name="now">Now.</param>
    /// <param name="settings">Model settings, or null for the defaults.</param>
    /// <param name="shared">Past lotteries shipped with EstateKeeper (see <see cref="HistoryBundle"/>), learned from like the player's own.</param>
    public EntryProjection(LotteryHistoryData history, LotteryClock clock, DateTimeOffset now, PredictionSettings? settings = null, IReadOnlyCollection<CycleOutcome>? shared = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        if (shared is { Count: > 0 })
        {
            history = new LotteryHistoryData { Observations = history.Observations, Outcomes = HistoryBundle.Merge(history.Outcomes ?? [], shared), Predictions = history.Predictions };
        }

        demand = new DemandModel(history, clock, now, settings);
        var samples = Enumerable.Range(0, Stages).Select(_ => new List<double>()).ToArray();
        var kindSamples = new Dictionary<(ResidentialDistrict, PlotSize?, bool, bool), List<double>[]>();
        var observations = (history.Observations ?? []).Where(o => o.IsUsable && o.Phase == ObservedPhase.Entry).ToLookup(o => o.Key);

        // Only confirmed final counts (seen after entries closed) are learned from. The last count seen before the
        // close is only a lower bound, so those periods are kept in the history but left out here.
        foreach (var outcome in (history.Outcomes ?? []).Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null))
        {
            var cycle = clock.CycleFrom(outcome.CycleStart);
            if (cycle.ResultsStartAt > now)
            {
                continue;
            }

            var final = outcome.ConfirmedEntries!.Value;
            (ResidentialDistrict, PlotSize?, bool, bool)? kind = outcome.Size is null
                ? null
                : (outcome.District, outcome.Size, outcome.Personal ?? false, outcome.FreeCompany ?? false);

            foreach (var snapshot in observations[outcome.Key].Where(o => o.Entries > 0 && o.Entries <= final))
            {
                var stage = Stage(Progress(cycle, snapshot.ObservedAt));
                var ratio = (double)final / snapshot.Entries;
                samples[stage].Add(ratio);
                if (kind is { } kk)
                {
                    if (!kindSamples.TryGetValue(kk, out var perStage))
                    {
                        perStage = Enumerable.Range(0, Stages).Select(_ => new List<double>()).ToArray();
                        kindSamples[kk] = perStage;
                    }

                    perStage[stage].Add(ratio);
                }
            }
        }

        foreach (var (kind, perStage) in kindSamples)
        {
            kindGrowth[kind] = perStage.Select(list => list.Count >= KindSamplesNeeded ? Quartiles(list) : ((double, double, double)?)null).ToArray();
        }

        for (var i = 0; i < Stages; i++)
        {
            if (samples[i].Count >= SamplesNeeded)
            {
                learned[i] = Quartiles(samples[i]);
            }
        }
    }

    /// <summary>Gets how far through the entry period an instant is, from 0 to 1.</summary>
    public static double Progress(LotteryCycle cycle, DateTimeOffset at) =>
        Math.Clamp((at - cycle.EntryStartsAt) / (cycle.ResultsStartAt - cycle.EntryStartsAt), 0, 1);

    /// <summary>Gets a value indicating whether any stage uses learned growth.</summary>
    public bool HasLearned => learned.Any(l => l is not null);

    /// <summary>
    /// Projects the final count for a plot with <paramref name="entries"/> entries at
    /// <paramref name="progress"/> (0 to 1) through the entry period. Returns null when it can't
    /// say anything useful: nobody has entered, there is still plenty of time and nothing is known about the plot.
    /// </summary>
    /// <param name="entries">The count now.</param>
    /// <param name="progress">How far through the entry period it is.</param>
    /// <param name="plot">The plot, so its own past periods and similar plots can be used, or null.</param>
    public ProjectedEntries? Project(int entries, double progress, PlotTraits? plot = null)
    {
        var stage = Stage(progress);
        var history = plot is null ? null : demand.Estimate(plot);

        if (entries <= 0)
        {
            if (history is { Confidence: >= 0.3 } t && progress < 0.8)
            {
                // Nobody yet, but plots like this usually end up with some.
                var left = t.Typical * (1 - progress);
                return new ProjectedEntries(0, (int)Math.Round(left), Math.Max(1, (int)Math.Ceiling(t.High * (1 - progress))), true, t.Basis);
            }

            return progress >= 0.8 ? new ProjectedEntries(0, 0, 1, false) : null;
        }

        var (growth, learnedGrowth, basis) = GrowthFor(plot, stage);
        double low = entries * Math.Max(1, growth.Low), likely = entries * Math.Max(1, growth.Likely), high = entries * Math.Max(1, growth.High);

        if (history is { } past)
        {
            // Early on the count says little, so lean on what plots like this usually end with, as far as the
            // evidence allows: a little history nudges the projection, a lot of it can carry most of the weight early on.
            var weight = 1 - ((1 - (0.4 + (0.6 * progress))) * past.Confidence);
            likely = (weight * likely) + ((1 - weight) * past.Typical);
            low = Math.Min(low, (weight * low) + ((1 - weight) * past.Low));
            high = Math.Max(high, (weight * high) + ((1 - weight) * past.High));
            basis = past.Basis;
        }

        int Count(double value) => Math.Max(entries, (int)Math.Round(value));
        var l = Count(low);
        var h = Math.Max(Count(high), l);
        return new ProjectedEntries(l, Math.Clamp(Count(likely), l, h), h, learnedGrowth || history is not null, basis);
    }

    /// <summary>Says how this plot's demand has compared, historically, with plots of the same size and buyers.</summary>
    public Popularity PopularityOf(PlotTraits plot) => demand.PopularityOf(plot);

    /// <summary>Gets what past lotteries say this plot usually ends with, or null when nothing relevant has been seen.</summary>
    public DemandEstimate? HistoryOf(PlotTraits plot) => demand.Estimate(plot);

    private ((double Low, double Likely, double High) Growth, bool Learned, string Basis) GrowthFor(PlotTraits? plot, int stage)
    {
        if (plot is not null && kindGrowth.TryGetValue(plot.Kind, out var byStage) && byStage[stage] is { } similar)
        {
            return (similar, true, "similar plots");
        }

        return learned[stage] is { } all ? (all, true, "your logged periods") : (Guess[stage], false, string.Empty);
    }

    private static (double Low, double Likely, double High) Quartiles(List<double> values)
    {
        var sorted = values.Order().ToList();
        return (Quantile(sorted, 0.25), Quantile(sorted, 0.5), Quantile(sorted, 0.75));
    }

    /// <summary>Gets the stage (0 to 4) of the entry period for a progress from 0 to 1.</summary>
    public static int Stage(double progress) => Math.Clamp((int)(progress * Stages), 0, Stages - 1);

    private static double Quantile(List<double> sorted, double q)
    {
        var position = (sorted.Count - 1) * q;
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }
}
