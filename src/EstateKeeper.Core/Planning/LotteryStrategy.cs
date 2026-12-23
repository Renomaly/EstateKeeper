using System.Globalization;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Planning;

/// <summary>Someone who enters for a goal: one of the player's characters, or another Free Company member.</summary>
/// <param name="Name">What to call them, such as "Kai Vento".</param>
/// <param name="World">The world they can enter on (a character's home world; a member enters on the Free Company's world).</param>
/// <param name="Character">The tracked character, or null for a member EstateKeeper can't see.</param>
public sealed record StrategyEntrant(string Name, string World, TrackedCharacter? Character = null)
{
    /// <summary>Gets the gil last seen on them and their retainers, if it was ever read.</summary>
    public long? Gil { get; init; }

    /// <summary>Gets the plot they have entered for. Nobody enters twice in a lottery, so that is settled.</summary>
    public StrategyPlot? Entered { get; init; }

    /// <summary>Gets the plot they're going to enter for, when that has been decided.</summary>
    public StrategyPlot? Chosen { get; init; }

    /// <summary>Gets a value indicating whether this is another member of the Free Company rather than one of the player's characters.</summary>
    public bool IsMember => Character is null;

    /// <summary>Gets the first name.</summary>
    public string First => Name.Split(' ')[0];

    /// <summary>Gets the plot they're down for, entered or chosen.</summary>
    public StrategyPlot? At => Entered ?? Chosen;

    /// <summary>Gets how much gil is missing for a plot's deposit, going by what was last seen.</summary>
    public long ShortFor(StrategyPlot plot) => plot is null || Entered is not null || Gil is not { } have ? 0 : Math.Max(0, plot.Plot.Price - have);
}

/// <summary>A plot the entries may go to, with how many other players' entries it assumes there.</summary>
/// <param name="Plot">The plot.</param>
/// <param name="Others">Other players' entries (now, or expected at the close).</param>
/// <param name="Weight">How much the player wants it: 1 normally, 2 for a favourite, 0.5 for a backup.</param>
public sealed record StrategyPlot(LivePlot Plot, double Others, double Weight = 1);

/// <summary>One entrant placed on one plot.</summary>
public sealed record StrategyAssignment(StrategyEntrant Entrant, StrategyPlot Plot);

/// <summary>A way of placing the entries, and what it gives.</summary>
/// <param name="Assignments">Who enters where.</param>
/// <param name="Win">Chance at least one entry wins.</param>
/// <param name="TwoOrMore">Chance that two or more entries win where only one win can be kept (the others pay a fee).</param>
/// <param name="Deposits">Gil locked in deposits.</param>
/// <param name="FeeAtRisk">The fee a second win would cost: half the dearest plot's deposit used, or 0.</param>
public sealed record StrategyOutcome(IReadOnlyList<StrategyAssignment> Assignments, double Win, double TwoOrMore, long Deposits, long FeeAtRisk)
{
    /// <summary>Gets the chance every entry loses.</summary>
    public double LoseAll => 1 - Win;

    /// <summary>Gets the plots used, in the order of who enters there.</summary>
    public IReadOnlyList<StrategyPlot> Plots => Assignments.Select(a => a.Plot).Distinct().ToList();

    /// <summary>Gets how many entries go on a plot.</summary>
    public int EntriesOn(StrategyPlot plot) => Assignments.Count(a => a.Plot == plot);

    /// <summary>Gets who enters on a plot.</summary>
    public IReadOnlyList<StrategyEntrant> On(StrategyPlot plot) => Assignments.Where(a => a.Plot == plot).Select(a => a.Entrant).ToList();

    /// <summary>Gets the chance that one of the player's entries on this plot wins it.</summary>
    public double ChanceOn(StrategyPlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return LotteryStrategy.PlotChance(plot.Others, EntriesOn(plot));
    }
}

/// <summary>The odds calculator's answer for one count of other entries and of the player's entries.</summary>
/// <param name="OneWin">All entries on one plot: chance to win.</param>
/// <param name="SpreadWin">One entry each on that many plots with the same competition: chance at least one wins.</param>
/// <param name="SpreadTwoOrMore">Spread out: chance two or more win.</param>
public sealed record CalculatorResult(double OneWin, double SpreadWin, double SpreadTwoOrMore);

/// <summary>
/// The chances of several entries together (Renomaly's spec): of winning, of losing everything, and of winning twice where
/// only one win can be kept. The official housing guide (Lodestone, "Additional Plots and Purchasing Guide"): one private and
/// one Free Company plot per world per service account, and a win that isn't purchased in the results period loses 50% of its
/// deposit. Square Enix's 2022 clarification adds that several FC members may enter one plot or several, and if more than one
/// wins, the company keeps one and the other winner pays that fee. The same happens when two characters on one service
/// account win private plots on one world. Each entry is one ticket, so an entry's chance on a plot is 1 in (others + yours).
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

    /// <summary>
    /// Gets how much more entries on a plot do against winning nothing at all, for a plot that already has some of the
    /// player's. Each one more helps less than the one before. A favourite counts double and a backup half.
    /// </summary>
    /// <param name="others">Other players' entries.</param>
    /// <param name="already">The player's entries that are there already.</param>
    /// <param name="more">The entries to add.</param>
    /// <param name="weight">How much the player wants the plot.</param>
    public static double Gain(double others, int already, int more, double weight)
    {
        var there = Math.Max(others, MinimumOthers) + already;
        return Math.Log((there + more) / there) * Math.Max(0.01, weight);
    }

    /// <summary>Formats a chance with one decimal ("28.6%"), so close ones can be told apart.</summary>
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

    /// <summary>Works out the chances and deposits for a set of assignments.</summary>
    public static StrategyOutcome Evaluate(IReadOnlyList<StrategyAssignment> assignments, bool freeCompany)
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
        return new StrategyOutcome(assignments, assignments.Count == 0 ? 0 : 1 - none, clash, assignments.Sum(a => a.Plot.Plot.Price), fee);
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
}
