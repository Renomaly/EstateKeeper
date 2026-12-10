using System.Globalization;
using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Planning;

/// <summary>Where a plot's expected competition sits among similar open plots.</summary>
/// <param name="Percentile">The share of similar plots expected to draw fewer entries, 0 to 100.</param>
/// <param name="Compared">How many similar plots it was compared with.</param>
public sealed record CompetitionRank(int Percentile, int Compared)
{
    /// <summary>Gets a plain sentence, such as "Busier than 72% of similar plots" or "Quieter than 80% of similar plots".</summary>
    public string Text => Percentile >= 50
        ? string.Create(CultureInfo.InvariantCulture, $"Busier than {Percentile}% of similar plots")
        : string.Create(CultureInfo.InvariantCulture, $"Quieter than {100 - Percentile}% of similar plots");
}

/// <summary>One point on a plot's bidding curve.</summary>
/// <param name="HoursLeft">Hours before entries close.</param>
/// <param name="Entries">Entries at that point.</param>
public sealed record CurvePoint(double HoursLeft, double Entries);

/// <summary>
/// Extra reading of a plot's prediction for the player: how it compares with similar plots, better alternatives,
/// early-count warnings, how bidding usually builds, and how accurate predictions have been.
/// </summary>
public static class PlotInsights
{
    /// <summary>Gets the share of a plot's final entries that must still arrive before a count is called early (more than this).</summary>
    public const double EarlyShare = 0.6;

    /// <summary>
    /// Ranks a plot's expected competition among similar open lottery plots on the same world: same size, open to at
    /// least one of the same buyers, still taking entries. Null when fewer than three similar plots have a projection.
    /// </summary>
    public static CompetitionRank? Competition(Opportunity target, IEnumerable<Opportunity> all, BuyerType? buyer = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(all);
        if (target.Outlook?.OthersAtClose is not { } mine)
        {
            return null;
        }

        var others = Comparable(target, all, buyer)
            .Select(o => o.Outlook!.OthersAtClose!.Likely)
            .ToList();
        if (others.Count < Opportunities.MinimumComparable)
        {
            return null;
        }

        var fewer = others.Count(n => n < mine.Likely) + (0.5 * others.Count(n => n == mine.Likely));
        return new CompetitionRank((int)Math.Round(100 * fewer / others.Count), others.Count);
    }

    /// <summary>
    /// Gets up to <paramref name="take"/> similar plots with a clearly better estimated final chance (at least a tenth
    /// better) that the player's characters can buy, best first.
    /// </summary>
    public static IReadOnlyList<Opportunity> BetterAlternatives(Opportunity target, IEnumerable<Opportunity> all, int take = 3)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(all);
        var mine = target.RankingChance ?? target.Outlook?.CurrentChance ?? 0;
        return Similar(target, all)
            .Where(o => o.Eligibility.Status != EligibilityStatus.Ineligible)
            .Where(o => (o.RankingChance ?? 0) > mine * 1.1)
            .OrderByDescending(o => o.RankingChance)
            .ThenBy(o => o.Plot.Price)
            .Take(take)
            .ToList();
    }

    /// <summary>
    /// Warns when a count is early: more than a day left and plots like this usually get most of their entries after
    /// this point. Returns null when the count can be read as it is.
    /// </summary>
    public static string? SurgeWarning(PlotOutlook outlook, GrowthModel growth, PlotTraits plot)
    {
        ArgumentNullException.ThrowIfNull(outlook);
        ArgumentNullException.ThrowIfNull(growth);
        if (!outlook.Count.EntriesOpen || outlook.OthersAtClose is not { } p || p.HoursLeft <= 24 || outlook.Count.Reported is null)
        {
            return null;
        }

        var share = growth.At(p.HoursLeft, plot, outlook.Popularity).Share;
        if (share > 1 - EarlyShare)
        {
            return null;
        }

        var lastDay = growth.LateShare(24, plot, outlook.Popularity);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Early count: plots like this usually get about {Math.Round((1 - share) * 100)}% of their entries after this point, and {Math.Round(lastDay * 100)}% in the last day. Don't judge it by today's number.");
    }

    /// <summary>
    /// Gets how a plot's entries usually build up through the entry period: the expected count at each checkpoint for a
    /// lottery ending at <paramref name="likelyFinal"/>, from the growth model's curve for plots like this.
    /// </summary>
    public static IReadOnlyList<CurvePoint> TypicalCurve(GrowthModel growth, PlotTraits plot, Popularity band, double likelyFinal)
    {
        ArgumentNullException.ThrowIfNull(growth);
        var points = new List<CurvePoint>();
        var period = growth.PeriodHours;
        for (var hours = period; hours > 0; hours -= period / 24)
        {
            points.Add(new CurvePoint(hours, likelyFinal * growth.At(hours, plot, band).Share));
        }

        points.Add(new CurvePoint(0, likelyFinal));
        return points;
    }

    /// <summary>
    /// Summarises how accurate predictions have been, from finished lotteries only. Says so plainly when there isn't
    /// enough yet, and never claims accuracy without measured results.
    /// </summary>
    public static string AccuracySummary(PredictionPerformance? performance, double? hoursLeft = null)
    {
        var bucket = hoursLeft is { } h ? performance?.For(h) : performance?.Overall;
        if (performance is null || bucket is not { Reliable: true, Coverage: { } coverage, MeanLogError: { } error })
        {
            var lotteries = performance?.Lotteries ?? 0;
            return lotteries == 0
                ? "Not measured yet: no finished lotteries to check against. EstateKeeper checks itself after each lottery."
                : string.Create(CultureInfo.InvariantCulture, $"Not enough finished lotteries yet to say ({lotteries} so far). EstateKeeper checks itself after each lottery.");
        }

        var typical = Math.Round((Math.Exp(error) - 1) * 100);
        var stage = hoursLeft is { } at ? $" with {PredictionPerformance.Stages[PredictionPerformance.StageOf(at)]}" : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"From {bucket.Lotteries} finished lotteries{stage}: {Math.Round(coverage * 100)}% of final counts landed inside the expected range (about half should), and estimates were typically within {typical}% of the real count.");
    }

    private static IEnumerable<Opportunity> Similar(Opportunity target, IEnumerable<Opportunity> all) => Comparable(target, all);

    /// <summary>
    /// Gets the open plots comparable with <paramref name="target"/>: same world and size, open to the same kind of
    /// buyer. With <paramref name="buyer"/> (the player's own, when known) and a plot open to that buyer, only plots
    /// open to that buyer count, so a personal buyer isn't compared with FC-only plots.
    /// </summary>
    public static IEnumerable<Opportunity> Comparable(Opportunity target, IEnumerable<Opportunity> all, BuyerType? buyer = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(all);
        var mine = buyer switch
        {
            BuyerType.Personal when target.Plot.AllowsPersonal => (Personal: true, Company: false),
            BuyerType.FreeCompany when target.Plot.AllowsFreeCompany => (Personal: false, Company: true),
            _ => (Personal: target.Plot.AllowsPersonal, Company: target.Plot.AllowsFreeCompany),
        };
        return all
            .Where(o => !ReferenceEquals(o, target) && !o.Plot.IsAt(target.Plot.World, target.Plot.District, target.Plot.Ward, target.Plot.Plot))
            .Where(o => string.Equals(o.Plot.World, target.Plot.World, StringComparison.OrdinalIgnoreCase))
            .Where(o => o.Plot.Size == target.Plot.Size)
            .Where(o => (o.Plot.AllowsPersonal && mine.Personal) || (o.Plot.AllowsFreeCompany && mine.Company))
            .Where(o => o.Open && o.Outlook?.OthersAtClose is not null);
    }
}

/// <summary>
/// The lottery entry simulator: an illustrative calculator for "what if" questions, such as how much a late rush
/// would cost, or whether to stack entries on one plot or spread them over several.
/// </summary>
public static class EntrySimulator
{
    /// <summary>Gets the chance that one of <paramref name="yours"/> entries wins among <paramref name="others"/> other entries.</summary>
    public static double Chance(int others, int yours) => yours <= 0 ? 0 : yours / (double)(Math.Max(0, others) + yours);

    /// <summary>
    /// Gets the chance that at least one entry wins when one entry goes on each plot, given each plot's other entries.
    /// </summary>
    public static double SpreadChance(IEnumerable<int> othersPerPlot)
    {
        ArgumentNullException.ThrowIfNull(othersPerPlot);
        var miss = othersPerPlot.Aggregate(1.0, (m, others) => m * (Math.Max(0, others) / (Math.Max(0, others) + 1.0)));
        return 1 - miss;
    }

    /// <summary>
    /// Gets the chance range at the close for <paramref name="yours"/> entries when other players end with between
    /// <paramref name="othersLow"/> and <paramref name="othersHigh"/> entries: the low chance comes from the busy end.
    /// </summary>
    public static (double Low, double High) FinalRange(int othersLow, int othersHigh, int yours) =>
        (Chance(Math.Max(othersLow, othersHigh), yours), Chance(Math.Min(othersLow, othersHigh), yours));

    /// <summary>Gets the gil the extra entries need: each entry is a deposit of the plot's price (refunded if it doesn't win).</summary>
    public static long DepositFor(int entries, long price) => Math.Max(0, entries) * Math.Max(0, price);
}
