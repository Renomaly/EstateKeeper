using EstateKeeper.Core.Evaluation;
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
public sealed record ProjectedEntries(int Low, int Likely, int High, bool Learned, string Basis = "")
{
    /// <summary>
    /// Gets the whole spread of possible final counts with their chances (adding up to 1), so odds can be worked out
    /// over every possible final rather than only the likely one. Empty when not known.
    /// </summary>
    public IReadOnlyList<(int Final, double Chance)> Distribution { get; init; } = [];

    /// <summary>Gets how much the current lottery's count (rather than history) decided the projection, from 0 to 1.</summary>
    public double CurrentWeight { get; init; }

    /// <summary>Gets what history says plots like this usually end with, when it was used.</summary>
    public DemandEstimate? History { get; init; }

    /// <summary>Gets whether this period's count was known (false for a projection from history alone).</summary>
    public bool CountKnown { get; init; } = true;

    /// <summary>Gets the hours left until entries close when the projection was made.</summary>
    public double HoursLeft { get; init; }

    /// <summary>Gets how old the count was, in hours, when the projection was made.</summary>
    public double CountAgeHours { get; init; }

    /// <summary>Gets the housing-supply adjustment applied to what history expects, when one was considered.</summary>
    public SupplyAdjustment? Supply { get; init; }

    /// <summary>Gets the range-width multiplier used (1 unless measured performance calibrated it).</summary>
    public double IntervalScale { get; init; } = 1;

    /// <summary>Gets the same projection shifted by a fixed number of entries (such as the player's own), range and spread included.</summary>
    public ProjectedEntries Plus(int extra) => extra == 0 ? this : this with
    {
        Low = Low + extra,
        Likely = Likely + extra,
        High = High + extra,
        Distribution = Distribution.Select(d => (d.Final + extra, d.Chance)).ToList(),
    };
}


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
/// Projects how many entries a plot will have when entries close (Phase 3, adaptive growth). Two estimates are
/// combined on the log scale, each weighted by how precise it is:
/// <list type="bullet">
/// <item>Growth: the latest count divided by the share of the final count that plots like this usually have by the
/// time it was seen (<see cref="GrowthModel"/>). Early on that share varies a lot between lotteries, so this
/// estimate is loose; near the close it is tight.</item>
/// <item>History: what plots like this usually end with (<see cref="DemandModel"/>), loosened when there is
/// little evidence behind it, and loosened further when the current count clearly disagrees with it.</item>
/// </list>
/// So history leads early on, the current count takes over as the period goes on, and a stale count only counts
/// for the time it was seen, not the time it is now. The result is never below the latest count.
/// </summary>
public sealed class EntryProjection
{
    /// <summary>The version recorded with each projection, for backtesting. Change it whenever the method changes.</summary>
    public const string ModelVersion = "hier-4";

    private const int Stages = 5;

    private readonly DemandModel demand;
    private readonly GrowthModel growth;
    private readonly LotteryClock clock;
    private readonly PredictionSettings settings;
    private readonly LotteryCycle current;
    private readonly Dictionary<(string, ResidentialDistrict, int, int), List<LotteryObservation>> thisPeriod = [];
    private readonly Dictionary<(string, ResidentialDistrict, int, int), int> flaggedThisPeriod = [];
    private readonly PredictionPerformance? performance;
    private readonly SupplyModel supply;
    private readonly bool useSupply;

    /// <summary>Learns from finished entry periods in <paramref name="history"/>.</summary>
    /// <param name="history">The player's own history.</param>
    /// <param name="clock">The lottery clock.</param>
    /// <param name="now">Now.</param>
    /// <param name="settings">Model settings, or null for the defaults.</param>
    /// <param name="shared">Past lotteries shipped with EstateKeeper (see <see cref="HistoryBundle"/>), learned from like the player's own.</param>
    /// <param name="performance">How past projections did, measured on finished lotteries; calibrates range widths. Null for none.</param>
    public EntryProjection(LotteryHistoryData history, LotteryClock clock, DateTimeOffset now, PredictionSettings? settings = null, IReadOnlyCollection<CycleOutcome>? shared = null, PredictionPerformance? performance = null)
    {
        this.performance = performance is { } m && m.ModelVersion == ModelVersion ? m : null;
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        if (shared is { Count: > 0 })
        {
            history = new LotteryHistoryData { Observations = history.Observations, Outcomes = HistoryBundle.Merge(history.Outcomes ?? [], shared), Predictions = history.Predictions, Supply = history.Supply };
        }

        this.clock = clock;
        this.settings = settings ?? PredictionSettings.Default;
        demand = new DemandModel(history, clock, now, settings);
        growth = new GrowthModel(history, clock, now, demand, settings);
        supply = new SupplyModel(history, clock, now, demand, this.settings);
        useSupply = this.settings.UseSupply || this.performance is { SupplyHelps: true };
        current = clock.CycleAt(now);
        foreach (var o in (history.Observations ?? []).Where(o => o.IsUsable && o.Phase == ObservedPhase.Entry && o.CycleStart.ToUniversalTime() == current.EntryStartsAt.ToUniversalTime()).OrderBy(o => o.ObservedAt))
        {
            var key = (o.World.Trim().ToUpperInvariant(), o.District, o.Ward, o.Plot);
            if (!thisPeriod.TryGetValue(key, out var list))
            {
                list = [];
                thisPeriod[key] = list;
            }

            list.Add(o);
        }

        foreach (var o in (history.Observations ?? []).Where(o => !o.IsUsable && o.Phase == ObservedPhase.Entry && o.CycleStart.ToUniversalTime() == current.EntryStartsAt.ToUniversalTime()))
        {
            var key = (o.World.Trim().ToUpperInvariant(), o.District, o.Ward, o.Plot);
            flaggedThisPeriod[key] = flaggedThisPeriod.GetValueOrDefault(key) + 1;
        }
    }

    /// <summary>Gets the measured performance in use, if any.</summary>
    public PredictionPerformance? Performance => performance;

    /// <summary>Gets how many counts have been seen for a plot this period, and how many of those were flagged as unreliable.</summary>
    public (int Usable, int Flagged) ObservationsThisPeriod(PlotTraits plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var key = (plot.World.Trim().ToUpperInvariant(), plot.District, plot.Ward, plot.Plot);
        return (thisPeriod.TryGetValue(key, out var list) ? list.Count : 0, flaggedThisPeriod.GetValueOrDefault(key));
    }

    /// <summary>Gets how far through the entry period an instant is, from 0 to 1.</summary>
    public static double Progress(LotteryCycle cycle, DateTimeOffset at) =>
        Math.Clamp((at - cycle.EntryStartsAt) / (cycle.ResultsStartAt - cycle.EntryStartsAt), 0, 1);

    /// <summary>Gets a value indicating whether any growth has been learned from logged periods.</summary>
    public bool HasLearned => growth.HasLearned;

    /// <summary>Gets the housing-supply model.</summary>
    public SupplyModel Supply => supply;

    /// <summary>Gets a value indicating whether supply adjustments are applied (only once backtesting shows they help).</summary>
    public bool UsesSupply => useSupply;

    /// <summary>Gets what history expects for a plot, adjusted for this period's housing supply when that is switched on.</summary>
    private (DemandEstimate? Estimate, SupplyAdjustment? Adjustment) HistoryFor(PlotTraits? plot)
    {
        if (plot is null || demand.Estimate(plot) is not { } past)
        {
            return (null, null);
        }

        if (!useSupply)
        {
            return (past, null);
        }

        var adjustment = supply.Adjust(plot);
        if (!adjustment.Applied)
        {
            return (past, adjustment);
        }

        double Shift(double v) => ((v + 1) * adjustment.Factor) - 1;
        return (past with { Typical = Shift(past.Typical), Low = Math.Max(0, Shift(past.Low)), High = Shift(past.High) }, adjustment);
    }

    /// <summary>Gets the growth model.</summary>
    public GrowthModel Growth => growth;

    /// <summary>
    /// Projects the final count for a plot with <paramref name="entries"/> entries. Returns null when it can't say
    /// anything useful: nobody has entered, there is still plenty of time and nothing is known about the plot.
    /// </summary>
    /// <param name="entries">The latest count.</param>
    /// <param name="progress">How far through the entry period it is now (0 to 1).</param>
    /// <param name="plot">The plot, so its own past periods and similar plots can be used, or null.</param>
    /// <param name="seenProgress">How far through the entry period the count was seen, when older than now.</param>
    public ProjectedEntries? Project(int entries, double progress, PlotTraits? plot = null, double? seenProgress = null)
    {
        progress = Math.Clamp(progress, 0, 1);
        var seen = Math.Clamp(Math.Min(seenProgress ?? progress, progress), 0, 1);
        var hoursSeen = (1 - seen) * growth.PeriodHours;
        var ageHours = (progress - seen) * growth.PeriodHours;
        var (history, adjustment) = HistoryFor(plot);
        var band = plot is null ? Popularity.Unknown : demand.PopularityOf(plot);
        var point = growth.At(hoursSeen, plot, band);
        var learnedGrowth = point.Deepest is not null;
        var basis = history?.Basis ?? (learnedGrowth ? GrowthBasis(point.Deepest!.Value) : string.Empty);

        var staleness = 0.05 * Math.Min(ageHours, 48) / 48;
        var hoursLeft = (1 - progress) * growth.PeriodHours;
        var scale = settings.IntervalScale * (performance?.ScaleFor(hoursLeft) ?? 1);
        if (history is { Confidence: >= 0.3 } past)
        {
            // With enough history (thin history barely knows more than the growth curve, so it is left out), weigh every possible final count by how well it fits both history and the count so far.
            var p = Posterior(entries, point, staleness, 1 - seen, past, this.settings, scale);
            // Nobody yet is never projected as certainly nobody: someone can still enter before the close.
            return new ProjectedEntries(p.Low, p.Likely, Math.Max(p.High, entries == 0 && progress < 1 ? 1 : 0), true, past.Basis)
            {
                Distribution = p.Distribution,
                CurrentWeight = p.CurrentWeight,
                History = past,
                HoursLeft = hoursLeft,
                CountAgeHours = ageHours,
                IntervalScale = scale,
                Supply = adjustment,
            };
        }

        if (entries <= 0)
        {
            // Nothing known about the plot and nobody yet: nothing useful to say until late on.
            return progress >= 0.8
                ? new ProjectedEntries(0, 0, 1, false) { Distribution = [(0, 0.5), (1, 0.5)], CurrentWeight = 1, History = history, HoursLeft = hoursLeft, CountAgeHours = ageHours }
                : null;
        }

        // No history: the count divided by the share usually reached by when it was seen.
        var mu = Math.Log((entries / point.Share) + 1);
        var sd = Math.Sqrt(point.Spread + (1.0 / (entries + 1)) + staleness);
        int Count(double logValue) => (int)Math.Clamp(Math.Round(Math.Exp(logValue) - 1), entries, Math.Max(entries, 1_000_000));
        var low = Count(mu - (0.674 * sd * scale));
        var high = Math.Max(Count(mu + (0.674 * sd * scale)), low);
        return new ProjectedEntries(low, Math.Clamp(Count(mu), low, high), high, learnedGrowth || history is not null, basis)
        {
            Distribution = LogNormal(mu, sd * scale, entries),
            CurrentWeight = 1,
            History = history,
            HoursLeft = hoursLeft,
            CountAgeHours = ageHours,
            IntervalScale = scale,
        };
    }

    /// <summary>A log-normal spread on log(final + 1), as whole counts no lower than <paramref name="floor"/>.</summary>
    private static List<(int Final, double Chance)> LogNormal(double mu, double sd, int floor)
    {
        var points = new Dictionary<int, double>();
        for (var i = -40; i <= 40; i++)
        {
            var z = i / 10.0;
            var final = (int)Math.Clamp(Math.Round(Math.Exp(mu + (z * sd)) - 1), floor, Math.Max(floor, 1_000_000));
            points[final] = points.GetValueOrDefault(final) + Math.Exp(-z * z / 2);
        }

        var total = points.Values.Sum();
        return points.OrderBy(p => p.Key).Select(p => (p.Key, p.Value / total)).ToList();
    }

    /// <summary>
    /// Works out the likely final count when there is history, over a grid of possible finals (never below the count):
    /// <list type="bullet">
    /// <item>History is the prior: a heavy-tailed (Student t, 3 degrees of freedom) curve on log(final + 1) around
    /// what plots like this usually end with, looser when there is little evidence. Heavy tails let a clearly
    /// different lottery (a quiet plot suddenly busy) move away from history instead of being dragged back.</item>
    /// <item>The count so far is the evidence: with a final of F, each entry has arrived by then with a probability
    /// around the usual share, and that probability varies between lotteries (beta-binomial, looser in the opening
    /// day). One or two early entries therefore barely move a plot that usually ends busy, while a count near the
    /// close pins the final down.</item>
    /// </list>
    /// </summary>
    private static (int Low, int Likely, int High, List<(int Final, double Chance)> Distribution, double CurrentWeight) Posterior(int entries, GrowthPoint point, double staleness, double periodLeft, DemandEstimate past, PredictionSettings settings, double scale)
    {
        var muH = Math.Log(past.Typical + 1);
        var sdH = Math.Max(0.15, (Math.Log(past.High + 1) - Math.Log(past.Low + 1)) / 1.349) / Math.Max(0.05, past.Confidence);
        var share = point.Share;

        // Overdispersion: arrivals are bursty (base 0.2, much more so in the opening day or so, before the usual rush
        // has had time to arrive) and the share itself varies between lotteries.
        // The count so far is beta-binomial given the final: each of the final's entries has arrived with a probability
        // around the usual share, and that probability is shared (it varies from lottery to lottery), so early counts are
        // loose evidence while a count near the close pins the final down.
        var concentration = 1 / (settings.BaseBurstiness + (settings.EarlyBurstiness * Math.Pow(periodLeft, 3)) + point.Spread + staleness);
        // Keeping beta at 1 or more makes a higher count always point to a higher final (monotone likelihood ratio).
        concentration = Math.Max(concentration, 1 / Math.Max(1e-3, 1 - share));
        var alpha = Math.Max(1e-3, share * concentration);
        var beta = Math.Max(1, (1 - share) * concentration);
        var priorBeta = LogBeta(alpha, beta);
        var logCountFactorial = LogGamma(entries + 1.0);
        var start = Math.Log(entries + 1.0);
        var top = Math.Max(start + 0.5, Math.Log(Math.Min(Math.Max(1_000_000.0, entries), Math.Max(Math.Max(entries, 1) * 60.0, Math.Max(past.High, 1) * 20)) + 1));
        const double step = 0.01;
        var grid = new List<(double U, double LogWeight)>();
        var priorGrid = new List<double>();
        for (var u = start; u <= top + 1e-9; u += step)
        {
            var final = Math.Exp(u) - 1;
            var z = (u - muH) / sdH;
            var prior = -2 * Math.Log(1 + (z * z / 3));
            var rest = Math.Max(0, final - entries);
            var likelihood = LogGamma(final + 1) - logCountFactorial - LogGamma(rest + 1) + LogBeta(entries + alpha, rest + beta) - priorBeta;
            grid.Add((u, prior + likelihood));
            priorGrid.Add(prior);
        }

        var peak = grid.Max(g => g.LogWeight);
        var weights = grid.Select(g => Math.Exp(g.LogWeight - peak)).ToList();
        var total = weights.Sum();
        int Quantile(double q)
        {
            var running = 0.0;
            for (var i = 0; i < grid.Count; i++)
            {
                running += weights[i];
                if (running >= q * total)
                {
                    return (int)Math.Clamp(Math.Round(Math.Exp(grid[i].U) - 1), entries, Math.Max(entries, 1_000_000));
                }
            }

            return (int)Math.Round(Math.Exp(grid[^1].U) - 1);
        }

        var likely = Quantile(0.5);
        var low = Scale(Quantile(0.25), likely, entries, scale);
        var high = Math.Max(Scale(Quantile(0.75), likely, entries, scale), low);

        // The full spread, widened or narrowed around the likely count like the range, as whole counts.
        var points = new Dictionary<int, double>();
        var centre = Math.Log(likely + 1);
        for (var i = 0; i < grid.Count; i++)
        {
            if (weights[i] < 1e-9 * total)
            {
                continue;
            }

            var u = centre + ((grid[i].U - centre) * scale);
            var final = (int)Math.Clamp(Math.Round(Math.Exp(u) - 1), entries, Math.Max(entries, 1_000_000));
            points[final] = points.GetValueOrDefault(final) + (weights[i] / total);
        }

        var sum = points.Values.Sum();
        var distribution = points.OrderBy(p => p.Key).Select(p => (p.Key, p.Value / sum)).ToList();

        // How much the count narrowed things down compared with history alone (on the same grid): 0 = history only, 1 = count only.
        var priorPeak = priorGrid.Max();
        var priorWeights = priorGrid.Select(w => Math.Exp(w - priorPeak)).ToList();
        double Variance(IReadOnlyList<double> w)
        {
            var t = w.Sum();
            var mean = grid.Select((g, i) => g.U * w[i]).Sum() / t;
            return grid.Select((g, i) => (g.U - mean) * (g.U - mean) * w[i]).Sum() / t;
        }

        var priorVariance = Variance(priorWeights);
        var currentWeight = priorVariance <= 1e-12 ? 1 : Math.Clamp(1 - (Variance(weights) / priorVariance), 0, 1);
        return (low, Math.Clamp(likely, low, high), high, distribution, currentWeight);
    }

    private static double LogBeta(double a, double b) => LogGamma(a) + LogGamma(b) - LogGamma(a + b);

    // Lanczos approximation (g = 7), accurate to about 15 digits for positive arguments.
    private static readonly double[] Lanczos =
    [
        0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059,
        12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
    ];

    private static double LogGamma(double x)
    {
        if (x < 0.5)
        {
            return Math.Log(Math.PI / Math.Abs(Math.Sin(Math.PI * x))) - LogGamma(1 - x);
        }

        x -= 1;
        var a = Lanczos[0];
        var t = x + 7.5;
        for (var i = 1; i < 9; i++)
        {
            a += Lanczos[i] / (x + i);
        }

        return (0.5 * Math.Log(2 * Math.PI)) + ((x + 0.5) * Math.Log(t)) - t + Math.Log(a);
    }

    /// <summary>Moves a range end towards or away from the likely count on the log scale, never below the count.</summary>
    public static int Scale(int end, int likely, int entries, double scale)
    {
        if (Math.Abs(scale - 1) < 1e-9)
        {
            return end;
        }

        var u = Math.Log(likely + 1) + ((Math.Log(end + 1) - Math.Log(likely + 1)) * scale);
        return (int)Math.Clamp(Math.Round(Math.Exp(u) - 1), entries, Math.Max(entries, 1_000_000));
    }

    /// <summary>Projects a live plot's final count from its PaissaDB count, allowing for how old that count is.</summary>
    public ProjectedEntries? ProjectLive(LivePlot plot, int entries, LotteryCycle cycle, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plot);
        double? seen = plot.LastUpdated == default ? null : Progress(cycle, plot.LastUpdated);
        return Project(entries, Progress(cycle, now), PlotTraits.Of(plot), seen);
    }

    /// <summary>
    /// Projects the final count when this period's count isn't known (not zero: unknown). Only history can say
    /// anything then; returns null when there is none.
    /// </summary>
    public ProjectedEntries? ProjectUnknown(PlotTraits plot, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var (estimate, adjustment) = HistoryFor(plot);
        if (estimate is not { } past)
        {
            return null;
        }

        var low = (int)Math.Round(past.Low);
        var high = Math.Max(low, (int)Math.Round(past.High));
        var mu = Math.Log(past.Typical + 1);
        var sd = Math.Max(0.15, (Math.Log(past.High + 1) - Math.Log(past.Low + 1)) / 1.349);
        return new ProjectedEntries(low, Math.Clamp((int)Math.Round(past.Typical), low, high), high, true, past.Basis)
        {
            Distribution = LogNormal(mu, sd, 0),
            CurrentWeight = 0,
            History = past,
            CountKnown = false,
            Supply = adjustment,
            HoursLeft = now is { } at ? Math.Clamp((current.ResultsStartAt - at).TotalHours, 0, growth.PeriodHours) : growth.PeriodHours,
        };
    }

    /// <summary>
    /// Says how bidding on this plot in the current period compares with what history expects at the same point.
    /// Needs two fresh counts at least two hours apart; one count, or a stale one, is never called a trend.
    /// </summary>
    public BiddingTrend TrendOf(PlotTraits plot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plot);
        if (current.PhaseAt(now) != LotteryPhase.Entry || now < current.EntryStartsAt || now >= current.ResultsStartAt)
        {
            return BiddingTrend.InsufficientData;
        }

        var hoursLeft = (current.ResultsStartAt - now).TotalHours;
        var band = demand.PopularityOf(plot);
        var lateSurge = hoursLeft <= 48 && growth.HasLateSurge(plot, band);
        var key = (plot.World.Trim().ToUpperInvariant(), plot.District, plot.Ward, plot.Plot);
        if (!thisPeriod.TryGetValue(key, out var seen) || seen.Count < 2)
        {
            return lateSurge ? BiddingTrend.LateSurgeExpected : BiddingTrend.InsufficientData;
        }

        var latest = seen[^1];
        var stale = now - latest.ObservedAt > TimeSpan.FromHours(Math.Max(2, hoursLeft * 0.25));
        var earlier = seen.LastOrDefault(o => latest.ObservedAt - o.ObservedAt >= TimeSpan.FromHours(2));
        if (stale || earlier is null)
        {
            return lateSurge ? BiddingTrend.LateSurgeExpected : BiddingTrend.InsufficientData;
        }

        var c1 = seen.Where(o => o.ObservedAt <= earlier.ObservedAt).Max(o => o.Entries);
        var c2 = Math.Max(c1, latest.Entries);
        var s1 = growth.At((current.ResultsStartAt - earlier.ObservedAt).TotalHours, plot, band).Share;
        var s2 = growth.At((current.ResultsStartAt - latest.ObservedAt).TotalHours, plot, band).Share;

        // Expected gain between the two counts: from the earlier count along the usual curve, and from what plots
        // like this usually end with. When both are known, their geometric mean, so neither decides alone.
        var past = demand.Estimate(plot) is { Confidence: >= 0.3 } p ? p : null;
        double? curveGain = c1 > 0 ? c1 * ((s2 / s1) - 1) : null;
        double? historyGain = past is null ? null : past.Typical * (s2 - s1);
        if (curveGain is null && historyGain is null)
        {
            return lateSurge ? BiddingTrend.LateSurgeExpected : BiddingTrend.InsufficientData;
        }

        var expectedGain = curveGain is { } cg && historyGain is { } hg ? Math.Sqrt(Math.Max(0, cg) * Math.Max(0, hg)) : curveGain ?? historyGain!.Value;
        var gain = c2 - c1;
        var pace = (gain + 1.0) / (expectedGain + 1.0);
        if (pace >= 1.5 && gain - expectedGain >= 3)
        {
            return BiddingTrend.Accelerating;
        }

        if (lateSurge)
        {
            return BiddingTrend.LateSurgeExpected;
        }

        // Well behind where history says the count should be by now, and not catching up.
        var expectedNow = past is null ? (double?)null : past.Typical * s2;
        var behind = expectedNow is { } en && (c2 + 1.0) / (en + 1.0) <= 0.5 && en - c2 >= 3;
        return behind || (pace <= 0.6 && expectedGain - gain >= 2) ? BiddingTrend.SlowerThanExpected : BiddingTrend.Steady;
    }

    /// <summary>
    /// Compares bidding so far this period on plots comparable to <paramref name="plot"/> (same world and size, a shared
    /// buyer pool, recent counts, plots with history) with what their history expects by now. Returns the ratio of
    /// counts to expected (below 1 = quieter than usual) and how many plots it covers, or null with fewer than 5.
    /// </summary>
    public (double Ratio, int Plots)? SegmentPace(PlotTraits plot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plot);
        if (now < current.EntryStartsAt || now >= current.ResultsStartAt)
        {
            return null;
        }

        var world = plot.World.Trim().ToUpperInvariant();
        double seen = 0, expected = 0;
        var plots = 0;
        foreach (var (key, list) in thisPeriod)
        {
            var latest = list[^1];
            if (key.Item1 != world || latest.Size != plot.Size || now - latest.ObservedAt > TimeSpan.FromHours(6)
                || !((plot.Personal && latest.Personal == true) || (plot.FreeCompany && latest.FreeCompany == true)))
            {
                continue;
            }

            var traits = new PlotTraits(latest.World, latest.District, latest.Ward, latest.Plot, latest.Size, latest.Personal ?? false, latest.FreeCompany ?? false, latest.Price);
            if (demand.Estimate(traits) is not { Confidence: >= 0.3 } past)
            {
                continue;
            }

            var share = growth.At((current.ResultsStartAt - latest.ObservedAt).TotalHours, traits, demand.PopularityOf(traits)).Share;
            seen += list.Max(o => o.Entries);
            expected += past.Typical * share;
            plots++;
        }

        return plots >= 5 && expected > 0 ? ((seen + 1) / (expected + 1), plots) : null;
    }

    /// <summary>Says how this plot's demand has compared, historically, with plots of the same size and buyers.</summary>
    public Popularity PopularityOf(PlotTraits plot) => demand.PopularityOf(plot);

    /// <summary>Gets what past lotteries say this plot usually ends with, or null when nothing relevant has been seen.</summary>
    public DemandEstimate? HistoryOf(PlotTraits plot) => demand.Estimate(plot);

    /// <summary>Gets the stage (0 to 4) of the entry period for a progress from 0 to 1, as recorded with predictions.</summary>
    public static int Stage(double progress) => Math.Clamp((int)(progress * Stages), 0, Stages - 1);

    private static string GrowthBasis(GrowthLayer layer) => layer switch
    {
        GrowthLayer.Plot => "this plot's past growth",
        GrowthLayer.EquivalentPlots => "growth of the same plot in other wards",
        GrowthLayer.District => "growth of similar plots in this district",
        GrowthLayer.World => "growth of similar plots on this world",
        GrowthLayer.Popularity or GrowthLayer.SizeAndBuyers => "growth of similar plots",
        _ => "your logged periods",
    };
}
