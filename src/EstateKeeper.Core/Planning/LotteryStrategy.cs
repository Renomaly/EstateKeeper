using System.Globalization;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Planning;

/// <summary>Someone who can enter for a goal: one of the player's characters, or another Free Company member.</summary>
/// <param name="Name">What to call them ("Aria Vale", "FC member 2").</param>
/// <param name="World">The world they can enter on (a character's home world; an FC member enters on the FC's world).</param>
/// <param name="Character">The tracked character, or null for an FC member EstateKeeper can't see.</param>
public sealed record StrategyEntrant(string Name, string World, TrackedCharacter? Character = null)
{
    /// <summary>Gets whether this is another Free Company member rather than one of the player's characters.</summary>
    public bool IsMember => Character is null;
}

/// <summary>A plot the strategy may use, with how many other players' entries it assumes there.</summary>
/// <param name="Plot">The plot.</param>
/// <param name="Others">Other players' entries (now, or expected at the close).</param>
/// <param name="Weight">How much the player wants it: 1 normally, 2 for a favourite, 0.5 for a backup.</param>
public sealed record StrategyPlot(LivePlot Plot, double Others, double Weight = 1);

/// <summary>The ways of placing entries the planner compares.</summary>
public enum StrategyKind
{
    /// <summary>Every entry on one plot (one plot per world when entrants are on several worlds).</summary>
    OnePlot,

    /// <summary>One entry each, over as many plots as there are entries.</summary>
    Spread,

    /// <summary>The split with the best chance of at least one win.</summary>
    BestMix,

    /// <summary>The player's own numbers.</summary>
    Custom,
}

/// <summary>One entrant placed on one plot.</summary>
public sealed record StrategyAssignment(StrategyEntrant Entrant, StrategyPlot Plot);

/// <summary>A way of placing the entries, and what it gives.</summary>
/// <param name="Kind">Which strategy this is.</param>
/// <param name="Assignments">Who enters where.</param>
/// <param name="Win">Chance at least one entry wins.</param>
/// <param name="TwoOrMore">Chance that two or more entries win where only one win can be kept (the others pay a fee).</param>
/// <param name="Deposits">Gil locked in deposits.</param>
/// <param name="FeeAtRisk">The fee a second win would cost: half the dearest plot's deposit used, or 0.</param>
public sealed record StrategyOutcome(StrategyKind Kind, IReadOnlyList<StrategyAssignment> Assignments, double Win, double TwoOrMore, long Deposits, long FeeAtRisk)
{
    /// <summary>Gets the chance every entry loses.</summary>
    public double LoseAll => 1 - Win;

    /// <summary>Gets the plots used, busiest share first.</summary>
    public IReadOnlyList<StrategyPlot> Plots => Assignments.Select(a => a.Plot).Distinct().OrderByDescending(EntriesOn).ToList();

    /// <summary>Gets how many entries go on a plot.</summary>
    public int EntriesOn(StrategyPlot plot) => Assignments.Count(a => ReferenceEquals(a.Plot, plot));

    /// <summary>Gets the chance that one of the player's entries on this plot wins it.</summary>
    public double ChanceOn(StrategyPlot plot) => LotteryStrategy.PlotChance(plot.Others, EntriesOn(plot));

    /// <summary>Gets who enters a plot, as "Aria Vale, 1 FC member".</summary>
    public string WhoEnters(StrategyPlot plot)
    {
        var here = Assignments.Where(a => ReferenceEquals(a.Plot, plot)).Select(a => a.Entrant).ToList();
        var parts = here.Where(e => !e.IsMember).Select(e => e.Name).ToList();
        var members = here.Count(e => e.IsMember);
        if (members > 0)
        {
            parts.Add(members == 1 ? "1 FC member" : $"{members} FC members");
        }

        return string.Join(", ", parts);
    }
}

/// <summary>The odds calculator's answer for one count of other entries and of the player's entries.</summary>
/// <param name="OneWin">All entries on one plot: chance to win.</param>
/// <param name="SpreadWin">One entry each on that many plots with the same competition: chance at least one wins.</param>
/// <param name="SpreadTwoOrMore">Spread out: chance two or more win.</param>
public sealed record CalculatorResult(double OneWin, double SpreadWin, double SpreadTwoOrMore);

/// <summary>
/// The lottery strategy planner (Renomaly's spec): compares putting every entry on one plot with spreading them out,
/// and shows the chance of winning, of losing everything, and of winning twice where only one win can be kept. The
/// official housing guide (Lodestone, "Additional Plots and Purchasing Guide"): one private and one Free Company plot per
/// world per service account, and a win that isn't purchased in the results period loses 50% of its deposit. Square Enix's
/// 2022 clarification adds that several FC members may enter one plot or several, and if more than one wins, the company
/// keeps one and the other winner pays that fee. The same happens when two characters on one service account win private
/// plots on one world. Each entry is one ticket, so an entry's chance on a plot is 1 in (others + yours).
/// </summary>
public static class LotteryStrategy
{
    /// <summary>The cancellation fee a win that isn't claimed costs, as a share of the deposit.</summary>
    public const double FeeShare = 0.5;

    // A plot nobody else enters still gets a few late entries in practice; this keeps it from looking certain.
    private const double MinimumOthers = 0.5;

    /// <summary>The chance that one of <paramref name="mine"/> entries wins a plot with <paramref name="others"/> other entries.</summary>
    public static double PlotChance(double others, int mine) =>
        mine <= 0 ? 0 : mine / (Math.Max(others, MinimumOthers) + mine);

    /// <summary>Formats a chance with one decimal ("28.6%"), so close strategies can be told apart.</summary>
    public static string Percent(double p)
    {
        p = Math.Clamp(p, 0, 1);
        return p > 0 && p < 0.001 ? "<0.1%" : p < 1 && p > 0.999 ? ">99.9%" : string.Create(CultureInfo.InvariantCulture, $"{p * 100:0.0}%");
    }

    /// <summary>The odds calculator: all entries on one plot against one each on as many plots with the same competition.</summary>
    public static CalculatorResult Calculate(int others, int yours)
    {
        yours = Math.Max(0, yours);
        if (yours == 0)
        {
            return new CalculatorResult(0, 0, 0);
        }

        var p = PlotChance(others, 1);
        var none = Math.Pow(1 - p, yours);
        var one = yours * p * Math.Pow(1 - p, yours - 1);
        return new CalculatorResult(PlotChance(others, yours), 1 - none, Math.Max(0, 1 - none - one));
    }

    /// <summary>All entries on one plot: each world's entrants go together on the plot that suits them best.</summary>
    public static StrategyOutcome OnePlot(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, long? budget, bool freeCompany)
    {
        var assignments = new List<StrategyAssignment>();
        var spent = 0L;
        foreach (var world in ByWorld(entrants))
        {
            var count = world.Count;
            var best = plots
                .Where(p => SameWorld(p, world[0].World))
                .Select(p => (Plot: p, Count: Affordable(p, count, budget, spent)))
                .Where(x => x.Count > 0)
                .OrderByDescending(x => Value(x.Plot, x.Count))
                .ThenBy(x => x.Plot.Plot.Price)
                .FirstOrDefault();
            if (best.Plot is null)
            {
                continue;
            }

            assignments.AddRange(world.Take(best.Count).Select(e => new StrategyAssignment(e, best.Plot)));
            spent += best.Count * best.Plot.Plot.Price;
        }

        return Evaluate(StrategyKind.OnePlot, assignments, freeCompany);
    }

    /// <summary>One entry each, on the plots where a single entry does best, going round again when there are more entries than plots.</summary>
    public static StrategyOutcome Spread(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, long? budget, bool freeCompany)
    {
        var assignments = new List<StrategyAssignment>();
        var spent = 0L;
        foreach (var world in ByWorld(entrants))
        {
            var ranked = plots
                .Where(p => SameWorld(p, world[0].World))
                .OrderByDescending(p => Value(p, 1))
                .ThenBy(p => p.Plot.Price)
                .ToList();
            var i = 0;
            foreach (var entrant in world)
            {
                // The next plot round that the budget still allows.
                StrategyPlot? pick = null;
                for (var tries = 0; tries < ranked.Count && pick is null; tries++)
                {
                    var candidate = ranked[(i + tries) % ranked.Count];
                    if (budget is not { } limit || spent + candidate.Plot.Price <= limit)
                    {
                        pick = candidate;
                        i += tries;
                    }
                }

                if (pick is null)
                {
                    break;
                }

                assignments.Add(new StrategyAssignment(entrant, pick));
                spent += pick.Plot.Price;
                i++;
            }
        }

        return Evaluate(StrategyKind.Spread, assignments, freeCompany);
    }

    /// <summary>
    /// The best split: each next entry goes where it lowers the chance of winning nothing the most (favourites counting
    /// double and backups half). Because a plot's extra entries help less each time, this greedy choice is the best one.
    /// </summary>
    public static StrategyOutcome BestMix(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, long? budget, bool freeCompany)
    {
        var free = entrants.ToList();
        var mine = new Dictionary<StrategyPlot, int>();
        var assignments = new List<StrategyAssignment>();
        var spent = 0L;
        while (free.Count > 0)
        {
            (StrategyEntrant Entrant, StrategyPlot Plot, double Gain)? best = null;
            foreach (var entrant in free)
            {
                foreach (var plot in plots.Where(p => SameWorld(p, entrant.World)))
                {
                    if (budget is { } limit && spent + plot.Plot.Price > limit)
                    {
                        continue;
                    }

                    var others = Math.Max(plot.Others, MinimumOthers);
                    var k = mine.GetValueOrDefault(plot);
                    var gain = Math.Log((others + k + 1) / (others + k)) * Math.Max(0.01, plot.Weight);
                    if (best is null || gain > best.Value.Gain + 1e-12 || (Math.Abs(gain - best.Value.Gain) <= 1e-12 && plot.Plot.Price < best.Value.Plot.Plot.Price))
                    {
                        best = (entrant, plot, gain);
                    }
                }
            }

            if (best is not { } chosen)
            {
                break;
            }

            assignments.Add(new StrategyAssignment(chosen.Entrant, chosen.Plot));
            mine[chosen.Plot] = mine.GetValueOrDefault(chosen.Plot) + 1;
            spent += chosen.Plot.Plot.Price;
            free.Remove(chosen.Entrant);
        }

        return Evaluate(StrategyKind.BestMix, assignments, freeCompany);
    }

    /// <summary>
    /// The player's own numbers: <paramref name="counts"/> entries on each plot, filled with entrants from that plot's
    /// world (the player's characters first). A plot asks for no more entries than its world has entrants left.
    /// </summary>
    public static StrategyOutcome Custom(IReadOnlyList<StrategyEntrant> entrants, IReadOnlyList<StrategyPlot> plots, IReadOnlyDictionary<StrategyPlot, int> counts, bool freeCompany)
    {
        var left = entrants.OrderBy(e => e.IsMember).ToList();
        var assignments = new List<StrategyAssignment>();
        foreach (var plot in plots)
        {
            for (var n = counts.GetValueOrDefault(plot); n > 0; n--)
            {
                var entrant = left.FirstOrDefault(e => SameWorld(plot, e.World));
                if (entrant is null)
                {
                    break;
                }

                left.Remove(entrant);
                assignments.Add(new StrategyAssignment(entrant, plot));
            }
        }

        return Evaluate(StrategyKind.Custom, assignments, freeCompany);
    }

    /// <summary>How many more entries a plot could take from these entrants (its world's entrants not placed yet).</summary>
    public static int Room(IReadOnlyList<StrategyEntrant> entrants, StrategyOutcome outcome, StrategyPlot plot) =>
        entrants.Count(e => SameWorld(plot, e.World)) - outcome.Assignments.Count(a => SameWorld(plot, a.Entrant.World));

    /// <summary>Works out the chances and deposits for a set of assignments.</summary>
    public static StrategyOutcome Evaluate(StrategyKind kind, IReadOnlyList<StrategyAssignment> assignments, bool freeCompany)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        var perPlot = assignments.GroupBy(a => a.Plot).Select(g => (Plot: g.Key, Count: g.Count(), Group: KeepGroup(g, freeCompany))).ToList();
        var none = perPlot.Aggregate(1.0, (miss, p) => miss * (1 - PlotChance(p.Plot.Others, p.Count)));

        // Two wins only cost a fee inside a group that can keep one house: the FC, or one account on one world.
        var noClash = 1.0;
        foreach (var group in perPlot.GroupBy(p => p.Group))
        {
            var zero = 1.0;
            var one = 0.0;
            foreach (var (plot, count, _) in group)
            {
                var q = PlotChance(plot.Others, count);
                one = (one * (1 - q)) + (zero * q);
                zero *= 1 - q;
            }

            noClash *= zero + one;
        }

        var clash = Math.Max(0, 1 - noClash);
        var fee = clash > 1e-9 ? (long)Math.Round(perPlot.Max(p => p.Plot.Plot.Price) * FeeShare) : 0;
        return new StrategyOutcome(kind, assignments, assignments.Count == 0 ? 0 : 1 - none, clash, assignments.Sum(a => a.Plot.Plot.Price), fee);
    }

    /// <summary>Says whether the one-plot and best-chance strategies are close enough that either is a good pick.</summary>
    public static bool EitherIsFine(IReadOnlyList<StrategyOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        var one = outcomes.FirstOrDefault(o => o.Kind == StrategyKind.OnePlot && o.Assignments.Count > 0);
        var best = outcomes.Where(o => o.Assignments.Count > 0).MaxBy(o => o.Win);
        return one is not null && best is not null && best != one && best.Win - one.Win < 0.01;
    }

    private static string KeepGroup(IEnumerable<StrategyAssignment> onPlot, bool freeCompany)
    {
        if (freeCompany)
        {
            return "fc";
        }

        // Personal: one private house per service account per world. Characters without an account label are their own account.
        var entrant = onPlot.First().Entrant;
        var account = entrant.Character?.AccountTag is { Length: > 0 } tag ? "tag:" + tag.ToUpperInvariant() : "id:" + (entrant.Character?.ContentId.ToString(CultureInfo.InvariantCulture) ?? entrant.Name);
        return account + "@" + entrant.World.ToUpperInvariant();
    }

    private static IEnumerable<List<StrategyEntrant>> ByWorld(IEnumerable<StrategyEntrant> entrants) =>
        entrants.OrderBy(e => e.IsMember).GroupBy(e => e.World.ToUpperInvariant()).Select(g => g.ToList());

    private static bool SameWorld(StrategyPlot plot, string world) => string.Equals(plot.Plot.World, world, StringComparison.OrdinalIgnoreCase);

    // How many of `count` entries the budget allows on this plot.
    private static int Affordable(StrategyPlot plot, int count, long? budget, long spent) =>
        budget is not { } limit ? count : plot.Plot.Price <= 0 ? count : (int)Math.Clamp((limit - spent) / plot.Plot.Price, 0, count);

    // Weighted log of how much the plot's miss chance drops with `count` entries.
    private static double Value(StrategyPlot plot, int count)
    {
        var others = Math.Max(plot.Others, MinimumOthers);
        return Math.Log((others + count) / others) * Math.Max(0.01, plot.Weight);
    }
}
