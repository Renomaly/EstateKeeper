using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Prediction;

/// <summary>
/// The tunable parts of the demand model, kept in one place so backtesting can try other values.
/// Every number here is a starting point, not a measured fact.
/// </summary>
public sealed record PredictionSettings
{
    /// <summary>Gets the defaults used by the plugin.</summary>
    public static PredictionSettings Default { get; } = new();

    /// <summary>Gets how many days it takes for an old lottery's weight to halve.</summary>
    public double HalfLifeDays { get; init; } = 180;

    /// <summary>Gets the lowest weight age alone can bring a lottery down to, so rare plots keep their history.</summary>
    public double RecencyFloor { get; init; } = 0.2;

    /// <summary>
    /// Gets dates when the housing system changed enough that older demand matters less
    /// (for example a new district or a change to the lottery rules). Empty by default.
    /// </summary>
    public IReadOnlyList<DateTimeOffset> SystemChanges { get; init; } = [];

    /// <summary>Gets the weight kept by a lottery for each system change since it happened.</summary>
    public double SystemChangeFactor { get; init; } = 0.35;

    /// <summary>Gets the weight of a lottery whose period also had a flagged (dropping or conflicting) count.</summary>
    public double FlaggedReliability { get; init; } = 0.6;

    /// <summary>Gets the weight of each further 0-entry lottery in a row for the same plot, so a long unsold run doesn't swamp the rest.</summary>
    public double RepeatZeroFactor { get; init; } = 0.5;

    /// <summary>Gets the relevance of the other division's matching plot (plot 5 and plot 35) compared with the same plot number in another ward.</summary>
    public double OtherDivisionRelevance { get; init; } = 0.7;

    /// <summary>Gets how quickly relevance falls as prices differ, per unit of log price ratio.</summary>
    public double PriceSensitivity { get; init; } = 2.0;

    /// <summary>Gets the relevance of a same-size, same-buyer plot in another district on the same data centre.</summary>
    public double OtherDistrictRelevance { get; init; } = 0.6;

    /// <summary>
    /// Gets how far, on the log scale, each layer's typical demand can sit from the broader layer above it
    /// (a variance). Larger values let specific evidence take over sooner.
    /// Order: plot, equivalent plots, comparable plots, world, data centre.
    /// </summary>
    public IReadOnlyList<double> LayerSpread { get; init; } = [0.08, 0.12, 0.2, 0.2, 0.3];

    /// <summary>Gets the assumed spread of single lotteries around their layer's typical value, before data says otherwise (log-scale variance).</summary>
    public double PriorVariance { get; init; } = 0.3;

    /// <summary>Gets how many lotteries' worth of weight the assumed spread carries.</summary>
    public double PriorVarianceWeight { get; init; } = 3;

    /// <summary>Gets how far from the layer's median (in robust spreads) a lottery can be before it is down-weighted.</summary>
    public double OutlierCutoff { get; init; } = 2.0;

    /// <summary>Gets the smallest number of locations a reference group needs before popularity is given.</summary>
    public int ReferenceGroupSize { get; init; } = 5;

    /// <summary>
    /// Gets a value indicating whether the broad layers (world, data centre, everything) are gathered once and shared by
    /// every plot of a kind. A pure speed-up: results are the same either way (the tests check), so leave it on.
    /// </summary>
    public bool ShareBroadLayers { get; init; } = true;

    /// <summary>Gets how many periods' worth of weight a broader growth layer carries when a more specific one is shrunk towards it.</summary>
    public double GrowthShrinkWeight { get; init; } = 3;

    /// <summary>Gets how bursty entry arrivals are assumed to be (negative binomial overdispersion) once the period is under way.</summary>
    public double BaseBurstiness { get; init; } = 0.2;

    /// <summary>Gets the extra burstiness at the very start of the period, fading with the cube of the time left.</summary>
    public double EarlyBurstiness { get; init; } = 0.8;

    /// <summary>Gets how much a plot's last-day share must exceed its reference group's before a late surge is expected.</summary>
    public double LateSurgeRatio { get; init; } = 1.4;

    /// <summary>Gets a multiplier on the width of projected ranges (on the log scale, around the likely count), for calibration.</summary>
    public double IntervalScale { get; init; } = 1;

    /// <summary>
    /// Gets a value indicating whether to adjust projections for housing supply (Phase 6). Off by default: it is only
    /// switched on when backtesting on finished lotteries shows it helps (see PredictionPerformance.SupplyHelps).
    /// </summary>
    public bool UseSupply { get; init; }

    /// <summary>Gets the largest factor a supply adjustment may move the history estimate by, either way.</summary>
    public double SupplyMaxFactor { get; init; } = 1.35;

    /// <summary>Gets how much a plot one size away counts as an alternative (a medium for someone after a large).</summary>
    public double SupplyNeighbourSize { get; init; } = 0.25;

    /// <summary>Gets the fewest plot-period pairs needed to learn the supply effect.</summary>
    public int SupplyMinPairs { get; init; } = 20;

    /// <summary>Gets the fewest periods with full supply data needed to learn the supply effect.</summary>
    public int SupplyMinCycles { get; init; } = 4;

    /// <summary>Gets how strongly the learned supply effect is pulled towards no effect (in units of supply variation).</summary>
    public double SupplyShrink { get; init; } = 2;

    /// <summary>Gets how clear the learned supply effect must be (estimate over its standard error) before it is used.</summary>
    public double SupplyMinTStat { get; init; } = 1.5;
}

/// <summary>The layers of the demand model, from most to least specific.</summary>
public enum DemandLayer
{
    /// <summary>The same world, district, ward and plot.</summary>
    Plot,

    /// <summary>The same plot position in other wards (and the matching plot in the other division) on the same world.</summary>
    EquivalentPlots,

    /// <summary>Same world, district, size and buyers.</summary>
    Comparable,

    /// <summary>Same world, size and buyers, other districts.</summary>
    World,

    /// <summary>Other worlds on the same data centre, same size and buyers.</summary>
    DataCentre,

    /// <summary>Everything else.</summary>
    Global,
}

/// <summary>How much one layer contributed to an estimate.</summary>
/// <param name="Layer">The layer.</param>
/// <param name="Lotteries">How many past lotteries fell in this layer (each lottery is in exactly one layer).</param>
/// <param name="EffectiveSamples">The weight those lotteries carry after recency, relevance and reliability.</param>
/// <param name="Influence">The share of the final estimate that comes from this layer, from 0 to 1.</param>
public sealed record LayerContribution(DemandLayer Layer, int Lotteries, double EffectiveSamples, double Influence);

/// <summary>What past lotteries say a plot usually ends with.</summary>
/// <param name="Typical">The most likely final entry count.</param>
/// <param name="Low">The low end of the usual range (25th percentile).</param>
/// <param name="High">The high end of the usual range (75th percentile).</param>
/// <param name="Confidence">How much evidence stands behind it, from 0 to 1.</param>
/// <param name="Layers">Each layer's part, most specific first.</param>
/// <param name="Basis">A short explanation, such as "this plot's last 2 periods and 12 similar plots".</param>
/// <param name="History">This plot's own past, when it has one.</param>
public sealed record DemandEstimate(double Typical, double Low, double High, double Confidence, IReadOnlyList<LayerContribution> Layers, string Basis, PlotRecord? History)
{
    internal double Mean { get; init; }

    internal double SpecificSamples { get; init; }

    /// <summary>Gets when the most recent past lottery behind this estimate (from this world, or anywhere when none) opened.</summary>
    public DateTimeOffset? Newest { get; init; }
}

/// <summary>A plot's own lottery record.</summary>
/// <param name="Lotteries">Confirmed lotteries for this exact plot.</param>
/// <param name="Unsuccessful">Lotteries nobody entered.</param>
/// <param name="Unclaimed">Lotteries with entries where the plot was back in the very next lottery, so the winner likely didn't claim it.</param>
/// <param name="LongestRun">The most lotteries in a row the plot was up for.</param>
public sealed record PlotRecord(int Lotteries, int Unsuccessful, int Unclaimed, int LongestRun);

/// <summary>How a plot's demand has compared with plots of the same size and buyers, historically.</summary>
public enum Popularity
{
    /// <summary>Not enough history to say.</summary>
    Unknown,

    /// <summary>Bottom tenth.</summary>
    VeryQuiet,

    /// <summary>Bottom third, above the bottom tenth.</summary>
    Quiet,

    /// <summary>The middle.</summary>
    Average,

    /// <summary>Top third, below the top tenth.</summary>
    Popular,

    /// <summary>Top tenth.</summary>
    HighlySought,
}

/// <summary>
/// Learns how many entries plots end with, from confirmed past lotteries, at six levels: the plot itself,
/// the same position in other wards, comparable plots, the world, the data centre and everything. Each layer's
/// typical value is shrunk towards the broader one above it (a normal-normal hierarchy on log counts), so
/// specific evidence takes over gradually as it builds up, and a single lottery never decides alone.
/// Every past lottery is counted in exactly one layer.
/// </summary>
public sealed class DemandModel
{
    private const int Layers = 6;

    private readonly PredictionSettings settings;
    private readonly List<Sample> samples = [];
    private readonly Dictionary<string, List<Sample>> byWorld = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> dataCentreOf = new(StringComparer.Ordinal);
    private readonly Dictionary<(ResidentialDistrict District, int Number), HashSet<PlotSize>> sizesByNumber = [];
    private readonly Dictionary<Location, PlotRecord> records = [];
    private readonly Dictionary<(Location, PlotSize?, bool, bool, long?), DemandEstimate?> cache = [];
    private readonly Dictionary<string, double[]> referenceGroups = new(StringComparer.Ordinal);

    // Indexes so one estimate only visits its own world's plots of the same kind; the broad data-centre and global
    // layers are the same for every plot of a kind, so they're gathered (and summarised) once and shared.
    private readonly Dictionary<(string World, PlotSize? Size, bool Personal, bool FreeCompany), List<Sample>> byWorldKind = [];
    private readonly Dictionary<(string World, ResidentialDistrict District, PlotSize? Size, bool Personal, bool FreeCompany), List<Sample>> byDistrictKind = [];
    private readonly Dictionary<Location, List<Sample>> byLocation = [];
    private readonly Dictionary<string, (List<(double X, double W)> Ring, int Count)> broadRings = new(StringComparer.Ordinal);
    private readonly Dictionary<List<(double X, double W)>, (double Mean, double Variance, double Effective)?> summaries = new(ReferenceEqualityComparer.Instance);
    private DateTimeOffset? newestSample;

    /// <summary>Learns from the confirmed outcomes in <paramref name="history"/> whose results period has started by <paramref name="now"/>.</summary>
    public DemandModel(LotteryHistoryData history, LotteryClock clock, DateTimeOffset now, PredictionSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        this.settings = settings ?? PredictionSettings.Default;

        var flagged = (history.Observations ?? []).Where(o => !o.IsUsable).Select(o => o.Key).ToHashSet();
        foreach (var seen in (history.Observations ?? []).Where(o => o.Size is not null))
        {
            NoteSize(seen.District, seen.Plot, seen.Size!.Value);
            NoteDataCentre(seen.World, seen.DataCenter);
        }

        // One sample per plot per period. Duplicate outcomes for the same period (which Phase 1 prevents) would be counted once.
        var confirmed = (history.Outcomes ?? [])
            .Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is >= 0 && clock.CycleFrom(o.CycleStart).ResultsStartAt <= now)
            .GroupBy(o => o.Key)
            .Select(g => g.First())
            .ToList();

        foreach (var outcome in confirmed)
        {
            NoteDataCentre(outcome.World, outcome.DataCenter);
            if (outcome.Size is { } size)
            {
                NoteSize(outcome.District, outcome.Plot, size);
            }
        }

        // Every period any plot was up for lottery, to spot plots back in the next lottery (unclaimed or unsold).
        var periods = (history.Outcomes ?? []).Select(o => o.Key).Concat((history.Observations ?? []).Select(o => o.Key))
            .GroupBy(k => Location.Of(k.World, k.District, k.Ward, k.Plot))
            .ToDictionary(g => g.Key, g => g.Select(k => k.CycleStart).Distinct().Order().ToList());

        foreach (var group in confirmed.GroupBy(o => Location.Of(o.World, o.District, o.Ward, o.Plot)))
        {
            var ordered = group.OrderBy(o => o.CycleStart).ToList();
            var starts = periods.GetValueOrDefault(group.Key) ?? [];
            int unsuccessful = 0, unclaimed = 0, zeroRun = 0, run = 0, longest = 0;
            DateTimeOffset? previous = null;
            foreach (var start in starts)
            {
                run = previous is { } p && IsNextCycle(clock, p, start) ? run + 1 : 1;
                longest = Math.Max(longest, run);
                previous = start;
            }

            foreach (var outcome in ordered)
            {
                var final = outcome.ConfirmedEntries!.Value;
                var backNext = starts.Any(s => IsNextCycle(clock, outcome.CycleStart, s));
                if (final == 0)
                {
                    unsuccessful++;
                }
                else if (backNext)
                {
                    unclaimed++;
                }

                // A run of unsold periods is one situation repeating, not many independent signals.
                zeroRun = final == 0 ? zeroRun + 1 : 0;
                var repeat = zeroRun > 1 ? Math.Pow(this.settings.RepeatZeroFactor, zeroRun - 1) : 1;
                var reliability = flagged.Contains(outcome.Key) ? this.settings.FlaggedReliability : 1;
                var sample = new Sample(
                    group.Key,
                    outcome.Size,
                    outcome.Personal ?? false,
                    outcome.FreeCompany ?? false,
                    outcome.Price,
                    Math.Log(final + 1.0),
                    Recency(outcome.CycleStart, now) * reliability * repeat,
                    final)
                {
                    Start = outcome.CycleStart,
                };
                samples.Add(sample);
                Index(byWorldKind, (group.Key.World, sample.Size, sample.Personal, sample.FreeCompany), sample);
                Index(byDistrictKind, (group.Key.World, group.Key.District, sample.Size, sample.Personal, sample.FreeCompany), sample);
                Index(byLocation, group.Key, sample);
                if (newestSample is null || sample.Start > newestSample)
                {
                    newestSample = sample.Start;
                }

                if (!byWorld.TryGetValue(group.Key.World, out var list))
                {
                    list = [];
                    byWorld[group.Key.World] = list;
                }

                list.Add(sample);
            }

            records[group.Key] = new PlotRecord(ordered.Count, unsuccessful, unclaimed, longest);
        }
    }

    /// <summary>Gets a value indicating whether any confirmed lottery has been learned from.</summary>
    public bool HasHistory => samples.Count > 0;

    /// <summary>Gets the settings in use.</summary>
    public PredictionSettings Settings => settings;

    /// <summary>
    /// Says whether plot <paramref name="number"/> in <paramref name="district"/> can learn from the other division's plot
    /// (1 and 31, 2 and 32, ...): only when every size ever seen for both numbers agrees.
    /// </summary>
    public bool DivisionsMatch(ResidentialDistrict district, int number)
    {
        var other = number > 30 ? number - 30 : number + 30;
        return SameNumberConsistent(district, number) is { } a && SameNumberConsistent(district, other) is { } b && a == b;
    }

    /// <summary>Estimates what <paramref name="plot"/> usually ends with, or null when nothing relevant has been seen.</summary>
    public DemandEstimate? Estimate(PlotTraits plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var target = Location.Of(plot.World, plot.District, plot.Ward, plot.Plot);
        var key = (target, plot.Size, plot.Personal, plot.FreeCompany, plot.Price);
        if (cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var estimate = Compute(plot, target);
        cache[key] = estimate;
        return estimate;
    }

    /// <summary>
    /// Says how this plot's demand has compared, historically, with plots of the same size and buyers on its world
    /// (or data centre, or everywhere, when the world has too few). Ignores how busy the current lottery is.
    /// Needs the plot's own past lotteries, or those of the same spot in other wards: a plot never seen is Unknown.
    /// </summary>
    public Popularity PopularityOf(PlotTraits plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        if (plot.Size is null || Estimate(plot) is not { } estimate || estimate.SpecificSamples < 1)
        {
            return Popularity.Unknown;
        }

        var world = Norm(plot.World);
        var dataCentre = dataCentreOf.GetValueOrDefault(world);
        var group = ReferenceGroup($"w|{world}", s => s.Location.World == world, plot)
            ?? (dataCentre is null ? null : ReferenceGroup($"d|{dataCentre}", s => dataCentreOf.GetValueOrDefault(s.Location.World) == dataCentre, plot))
            ?? ReferenceGroup("g", _ => true, plot);
        if (group is null)
        {
            return Popularity.Unknown;
        }

        var below = group.Count(v => v < estimate.Mean - 1e-9);
        var equal = group.Count(v => Math.Abs(v - estimate.Mean) <= 1e-9);
        var percentile = (below + (0.5 * equal)) / group.Length;
        return percentile switch
        {
            >= 0.9 => Popularity.HighlySought,
            >= 0.67 => Popularity.Popular,
            > 0.33 => Popularity.Average,
            > 0.1 => Popularity.Quiet,
            _ => Popularity.VeryQuiet,
        };
    }

    private double[]? ReferenceGroup(string scope, Func<Sample, bool> inScope, PlotTraits plot)
    {
        var name = $"{scope}|{plot.Size}|{plot.Personal}|{plot.FreeCompany}";
        if (referenceGroups.TryGetValue(name, out var known))
        {
            return known.Length >= settings.ReferenceGroupSize ? known : null;
        }

        // Each location's own estimate (so all are smoothed the same way as the plot being compared).
        var values = samples
            .Where(s => s.Size == plot.Size && s.Personal == plot.Personal && s.FreeCompany == plot.FreeCompany && inScope(s))
            .GroupBy(s => s.Location)
            .Select(g => Estimate(new PlotTraits(g.Key.World, g.Key.District, g.Key.Ward, g.Key.Plot, plot.Size, plot.Personal, plot.FreeCompany))?.Mean)
            .OfType<double>()
            .ToArray();
        referenceGroups[name] = values;
        return values.Length >= settings.ReferenceGroupSize ? values : null;
    }

    private static void Index<TKey>(Dictionary<TKey, List<Sample>> index, TKey key, Sample sample)
        where TKey : notnull
    {
        if (!index.TryGetValue(key, out var list))
        {
            list = [];
            index[key] = list;
        }

        list.Add(sample);
    }

    private static bool SameKind(Sample sample, PlotTraits plot) =>
        plot.Size is not null && sample.Size == plot.Size && sample.Personal == plot.Personal && sample.FreeCompany == plot.FreeCompany;

    private DemandEstimate? Compute(PlotTraits plot, Location target)
    {
        var dataCentre = dataCentreOf.GetValueOrDefault(target.World);
        var useOtherDivision = DivisionsMatch(plot.District, plot.Plot);
        var verifiedNumber = SameNumberConsistent(plot.District, plot.Plot) is { } size && (plot.Size is null || plot.Size == size);

        // The shared fast path needs every past lottery at this spot to be the same kind as the plot (the usual case).
        if (!settings.ShareBroadLayers || plot.Size is null || (byLocation.TryGetValue(target, out var own) && own.Any(o => !SameKind(o, plot))))
        {
            return ComputeFull(plot, target, dataCentre, verifiedNumber, useOtherDivision);
        }

        var rings = new List<(double X, double W)>[Layers];
        for (var i = 0; i < 3; i++)
        {
            rings[i] = [];
        }

        var counts = new int[Layers];
        DateTimeOffset? newestNear = null;
        foreach (var sample in byDistrictKind.GetValueOrDefault((target.World, target.District, plot.Size, plot.Personal, plot.FreeCompany)) ?? [])
        {
            var (layer, relevance) = Assign(sample, plot, target, dataCentre, verifiedNumber, useOtherDivision);
            counts[(int)layer]++;
            if (newestNear is null || sample.Start > newestNear)
            {
                newestNear = sample.Start;
            }

            var weight = sample.Weight * relevance;
            if (weight > 0)
            {
                rings[(int)layer].Add((sample.X, weight));
            }
        }

        var kind = $"{plot.Size}|{plot.Personal}|{plot.FreeCompany}";
        (rings[(int)DemandLayer.World], counts[(int)DemandLayer.World]) = Broad(
            $"w|{kind}|{target.World}|{target.District}",
            s => SameKind(s, plot) && s.Location.World == target.World && s.Location.District != target.District,
            _ => 1,
            byWorldKind.GetValueOrDefault((target.World, plot.Size, plot.Personal, plot.FreeCompany)) ?? []);
        if (counts[(int)DemandLayer.World] > 0)
        {
            var newestWorld = byWorldKind[(target.World, plot.Size, plot.Personal, plot.FreeCompany)].Max(x => x.Start);
            newestNear = newestNear is null || newestWorld > newestNear ? newestWorld : newestNear;
        }
        (rings[(int)DemandLayer.DataCentre], counts[(int)DemandLayer.DataCentre]) = dataCentre is null
            ? ([], 0)
            : Broad($"d|{kind}|{dataCentre}|{target.World}|{target.District}", s => SameKind(s, plot) && s.Location.World != target.World && dataCentreOf.GetValueOrDefault(s.Location.World) == dataCentre,
                s => s.Location.District == target.District ? 1 : settings.OtherDistrictRelevance);
        (rings[(int)DemandLayer.Global], counts[(int)DemandLayer.Global]) = Broad(
            $"g|{kind}|{(dataCentre is null ? "w:" + target.World : "d:" + dataCentre)}",
            s => !SameKind(s, plot) || (s.Location.World != target.World && (dataCentre is null || dataCentreOf.GetValueOrDefault(s.Location.World) != dataCentre)),
            s => SameKind(s, plot) ? 1 : s.Size == plot.Size || (s.Personal == plot.Personal && s.FreeCompany == plot.FreeCompany) ? 0.6 : 0.35);

        return Combine(plot, target, rings, counts, newestNear, newestSample);
    }

    /// <summary>Gathers a broad layer once for every plot that shares it.</summary>
    private (List<(double X, double W)> Ring, int Count) Broad(string key, Func<Sample, bool> member, Func<Sample, double> relevance, List<Sample>? from = null)
    {
        if (broadRings.TryGetValue(key, out var known))
        {
            return known;
        }

        var ring = new List<(double X, double W)>();
        var count = 0;
        foreach (var sample in from ?? samples)
        {
            if (!member(sample))
            {
                continue;
            }

            count++;
            var weight = sample.Weight * relevance(sample);
            if (weight > 0)
            {
                ring.Add((sample.X, weight));
            }
        }

        known = (ring, count);
        broadRings[key] = known;
        return known;
    }

    private DemandEstimate? ComputeFull(PlotTraits plot, Location target, string? dataCentre, bool verifiedNumber, bool useOtherDivision)
    {
        var rings = Enumerable.Range(0, Layers).Select(_ => new List<(double X, double W)>()).ToArray();
        var counts = new int[Layers];
        DateTimeOffset? newestNear = null, newestAny = null;
        foreach (var sample in samples)
        {
            var (layer, relevance) = Assign(sample, plot, target, dataCentre, verifiedNumber, useOtherDivision);
            counts[(int)layer]++;
            if (newestAny is null || sample.Start > newestAny)
            {
                newestAny = sample.Start;
            }

            if (layer <= DemandLayer.World && (newestNear is null || sample.Start > newestNear))
            {
                newestNear = sample.Start;
            }

            var weight = sample.Weight * relevance;
            if (weight > 0)
            {
                rings[(int)layer].Add((sample.X, weight));
            }
        }

        return Combine(plot, target, rings, counts, newestNear, newestAny);
    }

    private DemandEstimate? Combine(PlotTraits plot, Location target, List<(double X, double W)>[] rings, int[] counts, DateTimeOffset? newestNear, DateTimeOffset? newestAny)
    {
        if (rings.All(r => r.Count == 0))
        {
            return null;
        }

        // From the broadest layer to the most specific: each layer's typical value is the broader one plus a
        // spread, updated with that layer's own lotteries. Coefficients track how much each layer contributes.
        double? mean = null;
        double variance = 0, lastSigma = settings.PriorVariance;
        var coefficients = new double[Layers];
        var effective = new double[Layers];
        for (var layer = Layers - 1; layer >= 0; layer--)
        {
            if (mean is not null && layer < Layers - 1)
            {
                variance += settings.LayerSpread[layer];
            }

            var stats = layer >= (int)DemandLayer.World ? Summary(rings[layer]) : Robust(rings[layer]);
            if (stats is not { } s)
            {
                continue;
            }

            effective[layer] = s.Effective;
            lastSigma = s.Variance;
            var dataPrecision = s.Effective / s.Variance;
            if (mean is not { } m)
            {
                mean = s.Mean;
                variance = s.Variance / s.Effective;
                coefficients[layer] = 1;
                continue;
            }

            var priorPrecision = 1 / variance;
            var total = priorPrecision + dataPrecision;
            mean = ((m * priorPrecision) + (s.Mean * dataPrecision)) / total;
            variance = 1 / total;
            for (var i = 0; i < Layers; i++)
            {
                coefficients[i] = (coefficients[i] * priorPrecision / total) + (i == layer ? dataPrecision / total : 0);
            }
        }

        var mu = mean!.Value;
        var spread = Math.Sqrt(variance + lastSigma);
        const double quartile = 0.674;

        // Evidence near the plot counts fully; the data centre and everything else only partly.
        var evidence = effective[0] + effective[1] + effective[2] + effective[3] + (0.5 * effective[4]) + (0.25 * effective[5]);
        var layers = Enumerable.Range(0, Layers)
            .Where(i => counts[i] > 0)
            .Select(i => new LayerContribution((DemandLayer)i, counts[i], Math.Round(effective[i], 2), Math.Round(coefficients[i], 3)))
            .ToList();
        records.TryGetValue(target, out var record);
        return new DemandEstimate(
            Math.Exp(mu) - 1,
            Math.Max(0, Math.Exp(mu - (quartile * spread)) - 1),
            Math.Exp(mu + (quartile * spread)) - 1,
            evidence / (evidence + 2),
            layers,
            Basis(layers, counts, plot),
            record)
        {
            Mean = mu,
            SpecificSamples = effective[0] + effective[1],
            Newest = newestNear ?? newestAny,
        };
    }

    private (DemandLayer Layer, double Relevance) Assign(Sample sample, PlotTraits plot, Location target, string? dataCentre, bool verifiedNumber, bool useOtherDivision)
    {
        var sameWorld = sample.Location.World == target.World;
        var sameKind = plot.Size is not null && sample.Size == plot.Size && sample.Personal == plot.Personal && sample.FreeCompany == plot.FreeCompany;
        if (sample.Location == target)
        {
            return (DemandLayer.Plot, 1);
        }

        if (sameWorld && sample.Location.District == target.District && sameKind)
        {
            if (verifiedNumber && sample.Location.Plot == target.Plot)
            {
                return (DemandLayer.EquivalentPlots, 1);
            }

            if (useOtherDivision && Math.Abs(sample.Location.Plot - target.Plot) == 30)
            {
                return (DemandLayer.EquivalentPlots, settings.OtherDivisionRelevance);
            }

            return (DemandLayer.Comparable, PriceRelevance(sample.Price, plot.Price));
        }

        if (sameWorld && sameKind)
        {
            return (DemandLayer.World, 1);
        }

        if (!sameWorld && sameKind && dataCentre is not null && dataCentreOf.GetValueOrDefault(sample.Location.World) == dataCentre)
        {
            return (DemandLayer.DataCentre, sample.Location.District == target.District ? 1 : settings.OtherDistrictRelevance);
        }

        // The broad fallback: everything else, leaning on plots most like this one.
        var sameSize = plot.Size is not null && sample.Size == plot.Size;
        var sameBuyers = sample.Personal == plot.Personal && sample.FreeCompany == plot.FreeCompany;
        return (DemandLayer.Global, sameKind ? 1 : sameSize || sameBuyers ? 0.6 : 0.35);
    }

    private double PriceRelevance(long? price, long? target) =>
        price is > 0 && target is > 0 ? Math.Exp(-settings.PriceSensitivity * Math.Abs(Math.Log((double)price.Value / target.Value))) : 1;

    private (double Mean, double Variance, double Effective)? Summary(List<(double X, double W)> ring)
    {
        if (!summaries.TryGetValue(ring, out var known))
        {
            known = Robust(ring);
            summaries[ring] = known;
        }

        return known;
    }

    /// <summary>A weighted mean and spread on the log scale, with lotteries far from the median down-weighted.</summary>
    private (double Mean, double Variance, double Effective)? Robust(List<(double X, double W)> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        var median = WeightedMedian(values);
        var mad = WeightedMedian(values.Select(v => (Math.Abs(v.X - median), v.W)).ToList()) * 1.4826;
        var scale = Math.Max(mad, 0.35);
        var limit = settings.OutlierCutoff * scale;
        var adjusted = values.Select(v =>
        {
            var distance = Math.Abs(v.X - median);
            return (v.X, W: distance > limit ? v.W * limit / distance : v.W);
        }).ToList();

        var sum = adjusted.Sum(v => v.W);
        var mean = adjusted.Sum(v => v.W * v.X) / sum;
        var effective = (sum * sum) / adjusted.Sum(v => v.W * v.W);
        var spread = adjusted.Sum(v => v.W * (v.X - mean) * (v.X - mean)) / sum;

        // Few lotteries can't show their real spread, so start from an assumed one and let the data move it.
        var prior = settings.PriorVarianceWeight;
        var variance = ((effective * spread) + (prior * settings.PriorVariance)) / (effective + prior);
        return (mean, variance, effective);
    }

    private static double WeightedMedian(List<(double X, double W)> values)
    {
        var sorted = values.OrderBy(v => v.X).ToList();
        var half = sorted.Sum(v => v.W) / 2;
        var running = 0.0;
        foreach (var (x, w) in sorted)
        {
            running += w;
            if (running >= half)
            {
                return x;
            }
        }

        return sorted[^1].X;
    }

    private string Basis(List<LayerContribution> layers, int[] counts, PlotTraits plot)
    {
        var parts = layers.Where(l => l.Influence >= 0.2).OrderByDescending(l => l.Influence).Take(2).OrderBy(l => l.Layer)
            .Select(l => l.Layer switch
            {
                DemandLayer.Plot => counts[0] == 1 ? "this plot's last period" : $"this plot's last {counts[0]} periods",
                DemandLayer.EquivalentPlots => "the same spot in other wards",
                DemandLayer.Comparable => $"{counts[2]} similar plots",
                DemandLayer.World => $"{plot.World} overall",
                DemandLayer.DataCentre => "your data centre",
                _ => "all plots seen",
            })
            .ToList();
        return string.Join(" and ", parts);
    }

    private double Recency(DateTimeOffset start, DateTimeOffset now)
    {
        var age = Math.Max(0, (now - start).TotalDays);
        var weight = Math.Max(settings.RecencyFloor, Math.Pow(0.5, age / settings.HalfLifeDays));
        var changes = settings.SystemChanges.Count(c => c > start && c <= now);
        return weight * Math.Pow(settings.SystemChangeFactor, changes);
    }

    private static bool IsNextCycle(LotteryClock clock, DateTimeOffset start, DateTimeOffset candidate)
    {
        var cycle = clock.CycleFrom(start);
        var gap = candidate - cycle.EndsAt;
        return gap >= TimeSpan.FromHours(-1) && gap <= TimeSpan.FromHours(1);
    }

    private PlotSize? SameNumberConsistent(ResidentialDistrict district, int number) =>
        sizesByNumber.TryGetValue((district, number), out var sizes) && sizes.Count == 1 ? sizes.First() : null;

    private void NoteSize(ResidentialDistrict district, int number, PlotSize size)
    {
        if (!sizesByNumber.TryGetValue((district, number), out var sizes))
        {
            sizes = [];
            sizesByNumber[(district, number)] = sizes;
        }

        sizes.Add(size);
    }

    private void NoteDataCentre(string world, string? dataCentre)
    {
        if (!string.IsNullOrWhiteSpace(dataCentre))
        {
            dataCentreOf[Norm(world)] = Norm(dataCentre);
        }
    }

    private static string Norm(string value) => value.Trim().ToUpperInvariant();

    private readonly record struct Location(string World, ResidentialDistrict District, int Ward, int Plot)
    {
        public static Location Of(string world, ResidentialDistrict district, int ward, int plot) => new(Norm(world), district, ward, plot);
    }

    private sealed record Sample(Location Location, PlotSize? Size, bool Personal, bool FreeCompany, long? Price, double X, double Weight, int Final)
    {
        public DateTimeOffset Start { get; init; }
    }
}
