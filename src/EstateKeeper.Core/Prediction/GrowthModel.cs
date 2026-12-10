using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Prediction;

/// <summary>How a plot's bidding in the current lottery compares with what history expects at the same point.</summary>
public enum BiddingTrend
{
    /// <summary>Too few fresh counts this period, or nothing to compare them with.</summary>
    InsufficientData,

    /// <summary>Entries are coming in about as fast as history expects.</summary>
    Steady,

    /// <summary>Entries are coming in clearly faster than history expects.</summary>
    Accelerating,

    /// <summary>Entries are coming in clearly slower than history expects.</summary>
    SlowerThanExpected,

    /// <summary>Plots like this have historically drawn a large share of their entries near the close, and the close is near.</summary>
    LateSurgeExpected,
}

/// <summary>The growth layers, from broadest to most specific.</summary>
public enum GrowthLayer
{
    /// <summary>Every plot seen.</summary>
    Global,

    /// <summary>Same size and buyers.</summary>
    SizeAndBuyers,

    /// <summary>Same size and buyers, and the same historical popularity band.</summary>
    Popularity,

    /// <summary>Same world, size and buyers.</summary>
    World,

    /// <summary>Same world, district, size and buyers.</summary>
    District,

    /// <summary>The same plot position in other wards (and the other division) on the same world and district.</summary>
    EquivalentPlots,

    /// <summary>The plot itself.</summary>
    Plot,
}

/// <summary>What the growth model expects at one point in the entry period.</summary>
/// <param name="Share">The share of the final count usually reached by then (0 to 1).</param>
/// <param name="Spread">The spread of that share across lotteries, as a variance of its logarithm.</param>
/// <param name="Evidence">How many past lotteries' worth of counts informed each layer, broadest first.</param>
public sealed record GrowthPoint(double Share, double Spread, IReadOnlyList<double> Evidence)
{
    /// <summary>Gets the evidence from the plot's own district, equivalent plots and itself.</summary>
    public double SpecificEvidence => Evidence.Skip((int)GrowthLayer.District).Sum();

    /// <summary>Gets the most specific layer with at least one lottery's worth of evidence, or null for the built-in curve.</summary>
    public GrowthLayer? Deepest
    {
        get
        {
            for (var i = Evidence.Count - 1; i >= 0; i--)
            {
                if (Evidence[i] >= 1)
                {
                    return (GrowthLayer)i;
                }
            }

            return null;
        }
    }
}

/// <summary>
/// Learns how entry counts build up through the entry period: the share of the final count a plot has reached
/// at any time before the close. Every logged count from a period whose final count was confirmed gives one
/// point (time before close, count ÷ final), at its real timestamp. Estimates at any time are kernel-weighted
/// over nearby points (on a log-of-hours scale, so the last hours get finer detail), with each lottery period
/// counting once however often it was seen. Layers run from all plots down to the plot itself, and each layer
/// is shrunk towards the broader one (and the broadest towards a built-in curve), so specific growth only
/// takes over as evidence builds up.
/// </summary>
public sealed class GrowthModel
{
    /// <summary>The checkpoints the specification names, in hours before the close (120 is the opening).</summary>
    public static readonly IReadOnlyList<double> Checkpoints = [120, 96, 72, 48, 24, 12, 6, 3, 1, 0];

    /// <summary>The late windows checked for surges, in hours before the close.</summary>
    public static readonly IReadOnlyList<double> LateWindows = [24, 12, 6, 3, 1];

    private const int LayerCount = 7;

    // Kernel bandwidth on the ln(hours + 1) scale: about ±25% in hours.
    private const double Bandwidth = 0.25;

    // Smallest share allowed, so a count can never be blown up more than 50 times.
    private const double MinShare = 0.02;

    // Built-in curve before any data: hours before close → share of the final count reached.
    // Matches the growth-1 guess (about 2.6× early on, 1.05× near the close) with a modest last-day rise.
    private static readonly (double Hours, double Share, double Spread)[] Prior =
    [
        (120, 0.33, 0.6),
        (108, 0.38, 0.5),
        (96, 0.48, 0.35),
        (72, 0.62, 0.25),
        (48, 0.75, 0.15),
        (24, 0.87, 0.08),
        (12, 0.93, 0.05),
        (6, 0.96, 0.03),
        (3, 0.975, 0.02),
        (1, 0.99, 0.01),
        (0, 1.0, 0.0001),
    ];

    private readonly Dictionary<string, List<Point>> index = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, int), (double Mean, double Var, double Weight)> cache = [];
    private readonly double periodHours;
    private readonly PredictionSettings settings;

    /// <summary>Learns growth from the entry-period counts of every confirmed lottery in <paramref name="history"/>.</summary>
    /// <param name="history">Counts and outcomes.</param>
    /// <param name="clock">The lottery clock.</param>
    /// <param name="now">Now; only periods whose results have started are used.</param>
    /// <param name="demand">The demand model, for popularity bands.</param>
    /// <param name="settings">Model settings.</param>
    private readonly HashSet<string> sorted = new(StringComparer.Ordinal);

    public GrowthModel(LotteryHistoryData history, LotteryClock clock, DateTimeOffset now, DemandModel demand, PredictionSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(demand);
        settings ??= PredictionSettings.Default;
        this.settings = settings;
        periodHours = clock.Rules.EntryLength.TotalHours;

        var counts = (history.Observations ?? []).Where(o => o.IsUsable && o.Phase == ObservedPhase.Entry && o.Entries >= 0).ToLookup(o => o.Key);
        var bands = new Dictionary<(string, ResidentialDistrict, int, int), Popularity>();
        var periods = 0;
        foreach (var outcome in (history.Outcomes ?? []).Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is > 0))
        {
            var cycle = clock.CycleFrom(outcome.CycleStart);
            if (cycle.ResultsStartAt > now || outcome.Size is null)
            {
                continue;
            }

            var final = outcome.ConfirmedEntries!.Value;

            // A count above the final one is wrong somewhere; leave the whole period out rather than guess which.
            var seen = counts[outcome.Key].Where(o => o.ObservedAt < cycle.ResultsStartAt).OrderBy(o => o.ObservedAt).ToList();
            if (seen.Count == 0 || seen.Any(o => o.Entries > final))
            {
                continue;
            }

            var location = (outcome.World.Trim().ToUpperInvariant(), outcome.District, outcome.Ward, outcome.Plot);
            if (!bands.TryGetValue(location, out var band))
            {
                band = demand.PopularityOf(new PlotTraits(outcome.World, outcome.District, outcome.Ward, outcome.Plot, outcome.Size, outcome.Personal ?? false, outcome.FreeCompany ?? false, outcome.Price));
                bands[location] = band;
            }

            var keys = Keys(new PlotTraits(outcome.World, outcome.District, outcome.Ward, outcome.Plot, outcome.Size, outcome.Personal ?? false, outcome.FreeCompany ?? false), band);

            // Each period counts at most once at any point in time, however many times it was seen (see Layer).
            var weight = Recency(outcome.CycleStart, now, settings);
            var period = periods++;
            var highest = 0;
            foreach (var o in seen)
            {
                // Counts never really fall; a dip is a stale read, so carry the highest so far forward.
                highest = Math.Max(highest, o.Entries);
                var hours = Math.Max(0, (cycle.ResultsStartAt - o.ObservedAt).TotalHours);
                var point = new Point(period, U(hours), Math.Log(Math.Max(MinShare, (double)highest / final)), weight);
                foreach (var key in keys)
                {
                    if (key is null)
                    {
                        continue;
                    }

                    if (!index.TryGetValue(key, out var list))
                    {
                        list = [];
                        index[key] = list;
                    }

                    list.Add(point);
                }
            }
        }
    }

    /// <summary>Gets a value indicating whether any growth has been learned.</summary>
    public bool HasLearned => index.ContainsKey("g");

    /// <summary>Gets the length of the entry period, in hours.</summary>
    public double PeriodHours => periodHours;

    /// <summary>Gets what share of its final count a plot like <paramref name="plot"/> usually has <paramref name="hoursLeft"/> hours before the close.</summary>
    /// <param name="hoursLeft">Hours before entries close.</param>
    /// <param name="plot">The plot, or null for all plots.</param>
    /// <param name="band">The plot's popularity band.</param>
    public GrowthPoint At(double hoursLeft, PlotTraits? plot = null, Popularity band = Popularity.Unknown)
    {
        hoursLeft = Math.Clamp(hoursLeft, 0, periodHours);
        if (hoursLeft <= 0)
        {
            return new GrowthPoint(1, 0, new double[LayerCount]);
        }

        var u = U(hoursLeft);
        var (mean, variance) = PriorAt(hoursLeft);
        var evidence = new double[LayerCount];
        string?[] keys = plot is null ? ["g", null, null, null, null, null, null] : Keys(plot, band);
        for (var i = 0; i < LayerCount; i++)
        {
            if (keys[i] is not { } key || !index.ContainsKey(key))
            {
                continue;
            }

            var (m, v, w) = Layer(key, u);
            if (w <= 0)
            {
                continue;
            }

            evidence[i] = w;
            mean = ((w * m) + (settings.GrowthShrinkWeight * mean)) / (w + settings.GrowthShrinkWeight);
            variance = ((w * v) + (settings.GrowthShrinkWeight * variance)) / (w + settings.GrowthShrinkWeight);
        }

        // Early counts are noisy however consistent past periods were (one early group can swing them), so the
        // spread never drops below a floor that fades towards the close.
        variance = Math.Max(variance, 0.3 * Math.Pow(hoursLeft / periodHours, 2));

        // A plot can't have more than all of its final entries.
        return new GrowthPoint(Math.Clamp(Math.Exp(Math.Min(0, mean)), MinShare, 1), variance, evidence);
    }

    /// <summary>Gets the share of the final count that usually arrives in the last <paramref name="hours"/> hours.</summary>
    public double LateShare(double hours, PlotTraits? plot = null, Popularity band = Popularity.Unknown) => 1 - At(hours, plot, band).Share;

    /// <summary>
    /// Says whether plots like this one have historically drawn clearly more of their entries in the last day than
    /// plots of the same size and buyers. Needs at least two lotteries of the plot's own (district, position or plot) evidence.
    /// </summary>
    public bool HasLateSurge(PlotTraits plot, Popularity band)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var specific = At(24, plot, band);
        if (specific.SpecificEvidence < 2)
        {
            return false;
        }

        var reference = At(24, plot with { World = string.Empty }, Popularity.Unknown);
        var late = 1 - specific.Share;
        var usual = 1 - reference.Share;
        return late >= 0.2 && late >= usual * settings.LateSurgeRatio;
    }

    /// <summary>Converts hours before close to the model's time scale.</summary>
    internal static double U(double hours) => Math.Log(Math.Max(0, hours) + 1);

    private static string?[] Keys(PlotTraits plot, Popularity band)
    {
        var world = plot.World.Trim().ToUpperInvariant();
        var kind = $"{plot.Size}|{(plot.Personal ? 1 : 0)}|{(plot.FreeCompany ? 1 : 0)}";
        var position = ((plot.Plot - 1) % 30) + 1;
        var hasWorld = world.Length > 0;
        return
        [
            "g",
            plot.Size is null ? null : $"s|{kind}",
            plot.Size is null || band == Popularity.Unknown ? null : $"p|{kind}|{band}",
            plot.Size is null || !hasWorld ? null : $"w|{world}|{kind}",
            plot.Size is null || !hasWorld ? null : $"d|{world}|{plot.District}|{kind}",
            !hasWorld ? null : $"e|{world}|{plot.District}|{position}",
            !hasWorld ? null : $"x|{world}|{plot.District}|{plot.Ward}|{plot.Plot}",
        ];
    }

    private (double Mean, double Var, double Weight) Layer(string key, double u)
    {
        var bucket = (int)Math.Round(u * 50);
        if (cache.TryGetValue((key, bucket), out var hit))
        {
            return hit;
        }

        // Within a period, nearby counts are averaged (kernel-weighted); the period then counts with its recency
        // weight times how close its nearest counts are, capped at one period's worth.
        // Points are kept sorted by time, so only those within the kernel's reach are visited.
        var points = index[key];
        if (sorted.Add(key))
        {
            points.Sort((a, b) => a.U.CompareTo(b.U));
        }

        var perPeriod = new Dictionary<int, (double K, double KX, double Weight)>();
        for (var i = FirstAtOrAbove(points, u - (3 * Bandwidth)); i < points.Count; i++)
        {
            var p = points[i];
            var z = (p.U - u) / Bandwidth;
            if (z > 3)
            {
                break;
            }

            if (z < -3)
            {
                continue;
            }

            var k = Math.Exp(-0.5 * z * z);
            var (pk, pkx, _) = perPeriod.GetValueOrDefault(p.Period);
            perPeriod[p.Period] = (pk + k, pkx + (k * p.LogShare), p.Weight);
        }

        double sw = 0, swx = 0, swxx = 0;
        foreach (var (k, kx, weight) in perPeriod.Values)
        {
            var x = kx / k;
            var w = weight * Math.Min(1, k);
            sw += w;
            swx += w * x;
            swxx += w * x * x;
        }

        var result = sw <= 1e-9 ? (0, 0, 0) : (swx / sw, Math.Max(0, (swxx / sw) - ((swx / sw) * (swx / sw))), sw);
        cache[(key, bucket)] = result;
        return result;
    }

    private static int FirstAtOrAbove(List<Point> points, double u)
    {
        int lo = 0, hi = points.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (points[mid].U < u)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    private (double Mean, double Var) PriorAt(double hours)
    {
        for (var i = 1; i < Prior.Length; i++)
        {
            if (hours >= Prior[i].Hours)
            {
                var (h0, s0, v0) = Prior[i - 1];
                var (h1, s1, v1) = Prior[i];
                var t = (U(hours) - U(h1)) / (U(h0) - U(h1));
                return (Math.Log(s1) + (t * (Math.Log(s0) - Math.Log(s1))), v1 + (t * (v0 - v1)));
            }
        }

        return (Math.Log(Prior[0].Share), Prior[0].Spread);
    }

    private static double Recency(DateTimeOffset start, DateTimeOffset now, PredictionSettings settings)
    {
        var age = Math.Max(0, (now - start).TotalDays);
        return Math.Max(settings.RecencyFloor, Math.Pow(0.5, age / settings.HalfLifeDays));
    }

    private readonly record struct Point(int Period, double U, double LogShare, double Weight);
}
