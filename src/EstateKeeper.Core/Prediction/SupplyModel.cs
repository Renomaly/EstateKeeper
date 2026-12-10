using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Prediction;

/// <summary>An unusual housing-supply condition this period.</summary>
public enum SupplyCondition
{
    /// <summary>Far more lottery plots are open on the world than usual.</summary>
    HighAvailability,

    /// <summary>Far fewer lottery plots are open on the world than usual.</summary>
    LowAvailability,

    /// <summary>This is the only open plot of its size for its buyers on the world, when there are usually several.</summary>
    ScarceCategory,

    /// <summary>Several comparable plots are open when there is usually one or none.</summary>
    PlentifulCategory,
}

/// <summary>How much housing like this plot is on offer this period, and what is usual.</summary>
/// <param name="Known">Whether this period's supply comes from a full world download (otherwise nothing is assumed).</param>
/// <param name="OpenOnWorld">Lottery plots open on the world this period.</param>
/// <param name="Comparable">Other open plots of the same size for the same buyers.</param>
/// <param name="Effective">Competing plots, weighted by how close each is in size, buyers, price, district and desirability (this plot counts as 1).</param>
/// <param name="UsualEffective">The usual weighted competition for a plot like this, from past periods with full data, or null.</param>
/// <param name="UsualOpenOnWorld">The usual number of open lottery plots on the world, or null.</param>
/// <param name="UsualComparable">The usual number of comparable open plots, or null.</param>
/// <param name="PastPeriods">Past periods with full supply data on this world.</param>
/// <param name="CensusAt">When this period's supply was downloaded.</param>
public sealed record SupplyPicture(
    bool Known,
    int OpenOnWorld,
    int Comparable,
    double Effective,
    double? UsualEffective,
    double? UsualOpenOnWorld,
    double? UsualComparable,
    int PastPeriods,
    DateTimeOffset? CensusAt);

/// <summary>The supply effect learned from finished lotteries: how much a plot's final count falls as comparable supply rises.</summary>
/// <param name="Value">The effect used (0 = none, 1 = demand shared evenly across the weighted alternatives), after shrinkage.</param>
/// <param name="Raw">The unshrunk estimate.</param>
/// <param name="StandardError">Its standard error.</param>
/// <param name="Pairs">Plot-period pairs it was learned from.</param>
/// <param name="Cycles">Periods those span.</param>
/// <param name="Plots">Plots seen in two or more periods with full supply data.</param>
/// <param name="Usable">Whether there is enough clear evidence to use it.</param>
/// <param name="Note">Why it is or isn't usable, in plain words.</param>
public sealed record SupplyElasticity(double Value, double Raw, double StandardError, int Pairs, int Cycles, int Plots, bool Usable, string Note);

/// <summary>A supply adjustment to what history expects for a plot.</summary>
/// <param name="Factor">Multiplier on the history estimate (1 = no change).</param>
/// <param name="Applied">Whether an adjustment was made.</param>
/// <param name="Reason">Why, or why not, in plain words.</param>
public sealed record SupplyAdjustment(double Factor, bool Applied, string Reason)
{
    /// <summary>Gets no adjustment.</summary>
    public static SupplyAdjustment None(string reason) => new(1, false, reason);
}

/// <summary>
/// Phase 6: housing supply. Lottery plots on a world compete for the same pool of bidders, so the more comparable
/// plots are open in a period, the fewer entries each tends to get. "Comparable" is weighted, not counted: a plot
/// competes fully with plots of its size open to the same buyers, partly with one size away or the other district,
/// less with plots at a very different price, and more desirable plots (busier in the past) draw more of the shared
/// demand. Personal and Free Company bidders are separate pools; a plot open to both sits half in each.
/// <para>
/// How strongly supply matters is learned from finished lotteries (a within-plot regression of log final on log
/// weighted supply across periods), shrunk towards no effect, and only used when clearly supported. Supply is only
/// known from full world downloads; plots seen only through change events are never taken as the whole picture, and
/// plots not reported are never taken as unavailable. Adjustments are capped.
/// </para>
/// </summary>
public sealed class SupplyModel
{
    private readonly DemandModel demand;
    private readonly PredictionSettings settings;
    private readonly DateTimeOffset currentStart;
    private readonly Dictionary<(string World, DateTimeOffset Cycle), List<SupplyPlot>> censuses = [];
    private readonly Dictionary<(string World, DateTimeOffset Cycle), DateTimeOffset> censusAt = [];
    private readonly List<CycleOutcome> outcomes;
    private SupplyElasticity? elasticity;

    /// <summary>Builds the model from recorded supply and finished lotteries known at <paramref name="now"/>.</summary>
    public SupplyModel(LotteryHistoryData history, LotteryClock clock, DateTimeOffset now, DemandModel demand, PredictionSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(demand);
        this.demand = demand;
        this.settings = settings ?? PredictionSettings.Default;
        currentStart = clock.CycleAt(now).EntryStartsAt.ToUniversalTime();
        foreach (var census in (history.Supply ?? []).Where(c => c.ObservedAt <= now).OrderBy(c => c.ObservedAt))
        {
            var key = (Norm(census.World), census.CycleStart.ToUniversalTime());
            censuses[key] = census.Open.ToList();
            censusAt[key] = census.ObservedAt;
        }

        outcomes = (history.Outcomes ?? [])
            .Where(o => o.Status == OutcomeStatus.Confirmed && o.ConfirmedEntries is not null && clock.CycleFrom(o.CycleStart).ResultsStartAt <= now)
            .ToList();
    }

    /// <summary>Gets the supply picture for a plot in the current period.</summary>
    public SupplyPicture Picture(PlotTraits plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var world = Norm(plot.World);
        var past = censuses.Where(c => c.Key.World == world && c.Key.Cycle < currentStart).ToList();
        double? usualEffective = past.Count >= 2 ? Math.Exp(past.Average(c => Math.Log(Effective(plot, c.Value)))) : null;
        double? usualOpen = past.Count >= 2 ? Median(past.Select(c => (double)c.Value.Count)) : null;
        double? usualComparable = past.Count >= 2 ? Median(past.Select(c => (double)Comparable(plot, c.Value))) : null;
        if (!censuses.TryGetValue((world, currentStart), out var now))
        {
            return new SupplyPicture(false, 0, 0, 1, usualEffective, usualOpen, usualComparable, past.Count, null);
        }

        return new SupplyPicture(true, now.Count, Comparable(plot, now), Effective(plot, now), usualEffective, usualOpen, usualComparable, past.Count, censusAt[(world, currentStart)]);
    }

    /// <summary>Gets unusual supply conditions for a plot this period (only from full data, never guessed).</summary>
    public IReadOnlyList<SupplyCondition> Conditions(PlotTraits plot)
    {
        var p = Picture(plot);
        var list = new List<SupplyCondition>();
        if (!p.Known || p.PastPeriods < 3)
        {
            return list;
        }

        if (p.UsualOpenOnWorld is { } usual && usual > 0)
        {
            if (p.OpenOnWorld >= usual * 1.5 && p.OpenOnWorld - usual >= 5)
            {
                list.Add(SupplyCondition.HighAvailability);
            }
            else if (p.OpenOnWorld <= usual / 1.5 && usual - p.OpenOnWorld >= 5)
            {
                list.Add(SupplyCondition.LowAvailability);
            }
        }

        if (p.UsualComparable is { } comparable)
        {
            if (p.Comparable == 0 && comparable >= 2)
            {
                list.Add(SupplyCondition.ScarceCategory);
            }
            else if (p.Comparable >= Math.Max(3, (comparable + 1) * 2))
            {
                list.Add(SupplyCondition.PlentifulCategory);
            }
        }

        return list;
    }

    /// <summary>Gets the supply effect learned from finished lotteries with full supply data.</summary>
    public SupplyElasticity Elasticity => elasticity ??= Learn();

    /// <summary>
    /// Gets the adjustment to what history expects for a plot this period: (usual weighted supply ÷ this period's)
    /// to the power of the learned effect, capped. None when supply isn't fully known, nothing usual to compare with,
    /// or the effect isn't clearly supported.
    /// </summary>
    public SupplyAdjustment Adjust(PlotTraits plot)
    {
        var p = Picture(plot);
        if (!p.Known)
        {
            return SupplyAdjustment.None("This period's housing supply on this world isn't fully known.");
        }

        if (p.UsualEffective is not { } usual)
        {
            return SupplyAdjustment.None("Too few past periods with full supply data to compare with.");
        }

        var e = Elasticity;
        if (!e.Usable)
        {
            return SupplyAdjustment.None(e.Note);
        }

        var cap = Math.Log(settings.SupplyMaxFactor);
        var shift = Math.Clamp(e.Value * (Math.Log(usual) - Math.Log(p.Effective)), -cap, cap);
        var factor = Math.Exp(shift);
        return Math.Abs(shift) < 0.01
            ? SupplyAdjustment.None("Supply is about usual for plots like this.")
            : new SupplyAdjustment(factor, true, factor > 1
                ? $"Fewer comparable plots than usual are open ({p.Effective:0.#} vs about {usual:0.#}), so more competition is expected."
                : $"More comparable plots than usual are open ({p.Effective:0.#} vs about {usual:0.#}), so less competition is expected.");
    }

    /// <summary>
    /// Weighted competing plots for <paramref name="plot"/> among <paramref name="open"/> (the plot itself counts 1, added when absent).
    /// </summary>
    public double Effective(PlotTraits plot, IReadOnlyCollection<SupplyPlot> open)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(open);
        var own = demand.Estimate(plot)?.Typical;
        var total = 1.0;
        foreach (var j in open)
        {
            if (j.District == plot.District && j.Ward == plot.Ward && j.Plot == plot.Plot)
            {
                continue;
            }

            total += Weight(plot, own, j);
        }

        return total;
    }

    private double Weight(PlotTraits plot, double? ownTypical, SupplyPlot j)
    {
        // Separate bidder pools: private buyers and Free Companies. A plot open to both sits half in each.
        double pool = (plot.Personal, plot.FreeCompany) switch
        {
            (true, true) => ((j.Personal ? 1 : 0) + (j.FreeCompany ? 1 : 0)) / 2.0,
            (true, false) => j.Personal ? 1 : 0,
            (false, true) => j.FreeCompany ? 1 : 0,
            _ => 0,
        };
        if (pool <= 0)
        {
            return 0;
        }

        var size = plot.Size is { } a && j.Size is { } b
            ? Math.Abs((int)a - (int)b) switch { 0 => 1, 1 => settings.SupplyNeighbourSize, _ => 0 }
            : 0.5;
        if (size <= 0)
        {
            return 0;
        }

        var price = plot.Price is > 0 && j.Price > 0 ? Math.Exp(-settings.PriceSensitivity * Math.Abs(Math.Log((double)j.Price / plot.Price.Value))) : 1;
        var district = j.District == plot.District ? 1 : settings.OtherDistrictRelevance;

        // Desirability: a plot that usually draws twice the entries takes about twice the share of the shared demand.
        var desirability = 1.0;
        if (ownTypical is { } mine && demand.Estimate(new PlotTraits(plot.World, j.District, j.Ward, j.Plot, j.Size, j.Personal, j.FreeCompany, j.Price > 0 ? j.Price : null)) is { } theirs)
        {
            desirability = Math.Clamp((theirs.Typical + 1) / (mine + 1), 0.25, 4);
        }

        return pool * size * price * district * desirability;
    }

    private static int Comparable(PlotTraits plot, IReadOnlyCollection<SupplyPlot> open) =>
        open.Count(j => !(j.District == plot.District && j.Ward == plot.Ward && j.Plot == plot.Plot)
            && j.Size == plot.Size
            && ((plot.Personal && j.Personal) || (plot.FreeCompany && j.FreeCompany)));

    // Within-plot regression across periods: does a plot get fewer entries in periods with more weighted supply?
    // Each plot is compared only with itself, so plots' different popularity doesn't masquerade as a supply effect.
    private SupplyElasticity Learn()
    {
        var pairs = new List<(string Plot, DateTimeOffset Cycle, double X, double Y)>();
        foreach (var o in outcomes)
        {
            var key = (Norm(o.World), o.CycleStart.ToUniversalTime());
            if (!censuses.TryGetValue(key, out var open))
            {
                continue;
            }

            var traits = new PlotTraits(o.World, o.District, o.Ward, o.Plot, o.Size, o.Personal ?? false, o.FreeCompany ?? false, o.Price);
            pairs.Add(($"{key.Item1}|{o.District}|{o.Ward}|{o.Plot}", key.Item2, Math.Log(Effective(traits, open)), Math.Log(o.ConfirmedEntries!.Value + 1.0)));
        }

        var groups = pairs.GroupBy(p => p.Plot).Where(g => g.Count() >= 2).ToList();
        var used = groups.SelectMany(g => g.Select(p => (X: p.X - g.Average(q => q.X), Y: p.Y - g.Average(q => q.Y), p.Cycle))).ToList();
        var cycles = used.Select(u => u.Cycle).Distinct().Count();
        var sxx = used.Sum(u => u.X * u.X);
        if (used.Count < settings.SupplyMinPairs || cycles < settings.SupplyMinCycles || sxx < 1e-6)
        {
            return new SupplyElasticity(0, 0, double.PositiveInfinity, used.Count, cycles, groups.Count, false,
                $"Not enough finished lotteries with full supply data to learn a supply effect yet ({used.Count} plot-periods from {cycles} periods; needs {settings.SupplyMinPairs} from {settings.SupplyMinCycles}).");
        }

        var raw = -used.Sum(u => u.X * u.Y) / sxx;
        var residual = used.Sum(u => Math.Pow(u.Y + (raw * u.X), 2));
        var freedom = Math.Max(1, used.Count - groups.Count - 1);
        var se = Math.Sqrt(residual / freedom / sxx);
        var value = Math.Clamp(raw * sxx / (sxx + settings.SupplyShrink), 0, 1);
        var clear = raw > 0 && raw / Math.Max(se, 1e-9) >= settings.SupplyMinTStat;
        return new SupplyElasticity(value, raw, se, used.Count, cycles, groups.Count, clear && value > 0.02,
            clear ? $"Learned from {used.Count} plot-periods over {cycles} periods: effect {value:0.00} (±{se:0.00})."
                : $"Past lotteries don't show a clear supply effect yet (estimate {raw:0.00} ± {se:0.00}), so none is used.");
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private static string Norm(string value) => value.Trim().ToUpperInvariant();
}
