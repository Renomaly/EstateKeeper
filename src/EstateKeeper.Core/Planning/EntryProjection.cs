using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Planning;

/// <summary>A projected final entry count: a likely value and a range.</summary>
/// <param name="Low">The low end of the likely range.</param>
/// <param name="Likely">The most likely final count.</param>
/// <param name="High">The high end of the likely range.</param>
/// <param name="Learned">Whether the growth came from logged cycles rather than the built-in guess.</param>
/// <param name="Basis">What the projection leans on, such as "12 similar plots", or empty for the built-in guess.</param>
public sealed record ProjectedEntries(int Low, int Likely, int High, bool Learned, string Basis = "");

/// <summary>What the projection knows about a plot besides its count.</summary>
public sealed record PlotTraits(string World, ResidentialDistrict District, int Ward, int Plot, PlotSize? Size, bool Personal, bool FreeCompany)
{
    /// <summary>Gets the traits of a live plot.</summary>
    public static PlotTraits Of(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return new(plot.World, plot.District, plot.Ward, plot.Plot, plot.Size, plot.AllowsPersonal, plot.AllowsFreeCompany);
    }

    internal (ResidentialDistrict, PlotSize?, bool, bool) Kind => (District, Size, Personal, FreeCompany);

    internal (string, ResidentialDistrict, int, int) Place => (World.ToUpperInvariant(), District, Ward, Plot);
}

/// <summary>How a plot's demand compares with other plots.</summary>
public enum Demand
{
    /// <summary>Not enough history to say.</summary>
    Unknown,

    /// <summary>Plots like it end with clearly fewer entries than most.</summary>
    Quiet,

    /// <summary>About as many entries as most.</summary>
    Typical,

    /// <summary>Plots like it end with clearly more entries than most.</summary>
    Popular,
}

/// <summary>
/// Projects how many entries a plot will have when entries close, from its count now and how far into
/// the 5-day entry period it is. Starts from a built-in guess (counts grow most early on) and switches,
/// stage by stage, to growth learned from the player's own logged cycles once there are enough of them.
/// </summary>
public sealed class EntryProjection
{
    /// <summary>The version recorded with each projection, for backtesting. Change it whenever the method changes.</summary>
    public const string ModelVersion = "growth-1";

    /// <summary>Samples a stage needs before learned growth replaces the guess.</summary>
    public const int SamplesNeeded = 8;

    /// <summary>Samples a stage needs before growth learned from similar plots is used.</summary>
    public const int KindSamplesNeeded = 5;

    /// <summary>Finished plots of a kind needed before their final counts shape projections.</summary>
    public const int KindFinalsNeeded = 3;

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
    private readonly Dictionary<(ResidentialDistrict, PlotSize?, bool, bool), List<int>> kindFinals = [];
    private readonly Dictionary<(string, ResidentialDistrict, int, int), List<int>> placeFinals = [];
    private readonly double? typicalFinal;

    /// <summary>Learns growth from finished entry periods in <paramref name="history"/>.</summary>
    public EntryProjection(LotteryHistoryData history, LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        var samples = Enumerable.Range(0, Stages).Select(_ => new List<double>()).ToArray();
        var kindSamples = new Dictionary<(ResidentialDistrict, PlotSize?, bool, bool), List<double>[]>();
        var allFinals = new List<int>();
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

            allFinals.Add(final);
            Add(placeFinals, (outcome.World.Trim().ToUpperInvariant(), outcome.District, outcome.Ward, outcome.Plot), final);
            if (kind is { } k)
            {
                Add(kindFinals, k, final);
            }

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

        typicalFinal = allFinals.Count >= SamplesNeeded ? Median(allFinals) : null;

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
        var (typical, typicalBasis) = Typical(plot);

        if (entries <= 0)
        {
            if (typical is { } t && progress < 0.8)
            {
                // Nobody yet, but plots like this usually end up with some.
                var left = t * (1 - progress);
                return new ProjectedEntries(0, (int)Math.Round(left), Math.Max(1, (int)Math.Ceiling(left * 1.5)), true, typicalBasis);
            }

            return progress >= 0.8 ? new ProjectedEntries(0, 0, 1, false) : null;
        }

        var (growth, learnedGrowth, basis) = GrowthFor(plot, stage);
        double low = entries * Math.Max(1, growth.Low), likely = entries * Math.Max(1, growth.Likely), high = entries * Math.Max(1, growth.High);

        if (typical is { } typicalCount)
        {
            // Early on the count says little, so lean on what plots like this usually end with.
            var weight = 0.4 + (0.6 * progress);
            likely = (weight * likely) + ((1 - weight) * typicalCount);
            low = Math.Min(low, (weight * low) + ((1 - weight) * typicalCount * 0.75));
            high = Math.Max(high, (weight * high) + ((1 - weight) * typicalCount * 1.3));
            basis = typicalBasis;
        }

        int Count(double value) => Math.Max(entries, (int)Math.Round(value));
        var l = Count(low);
        var h = Math.Max(Count(high), l);
        return new ProjectedEntries(l, Math.Clamp(Count(likely), l, h), h, learnedGrowth || typical is not null, basis);
    }

    /// <summary>Says whether plots like this one usually end with more or fewer entries than most.</summary>
    public Demand DemandFor(PlotTraits plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        if (typicalFinal is not { } overall || overall <= 0 || Typical(plot).Count is not { } typical)
        {
            return Demand.Unknown;
        }

        var ratio = typical / overall;
        return ratio >= 1.5 ? Demand.Popular : ratio <= 0.6 ? Demand.Quiet : Demand.Typical;
    }

    private ((double Low, double Likely, double High) Growth, bool Learned, string Basis) GrowthFor(PlotTraits? plot, int stage)
    {
        if (plot is not null && kindGrowth.TryGetValue(plot.Kind, out var byStage) && byStage[stage] is { } similar)
        {
            return (similar, true, "similar plots");
        }

        return learned[stage] is { } all ? (all, true, "your logged periods") : (Guess[stage], false, string.Empty);
    }

    private (double? Count, string Basis) Typical(PlotTraits? plot)
    {
        if (plot is null)
        {
            return (null, string.Empty);
        }

        if (placeFinals.TryGetValue(plot.Place, out var own) && own.Count > 0)
        {
            return (Median(own), own.Count == 1 ? "this plot's last period" : $"this plot's last {own.Count} periods");
        }

        if (kindFinals.TryGetValue(plot.Kind, out var similar) && similar.Count >= KindFinalsNeeded)
        {
            return (Median(similar), $"{similar.Count} similar plots");
        }

        return (null, string.Empty);
    }

    private static void Add<TKey>(Dictionary<TKey, List<int>> map, TKey key, int value)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map[key] = list;
        }

        list.Add(value);
    }

    private static (double Low, double Likely, double High) Quartiles(List<double> values)
    {
        var sorted = values.Order().ToList();
        return (Quantile(sorted, 0.25), Quantile(sorted, 0.5), Quantile(sorted, 0.75));
    }

    private static double Median(List<int> values) => Quantile(values.Select(v => (double)v).Order().ToList(), 0.5);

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
