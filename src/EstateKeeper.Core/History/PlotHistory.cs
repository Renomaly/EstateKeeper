using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.History;

/// <summary>One finished lottery, for display.</summary>
/// <param name="World">The world it was on.</param>
/// <param name="Ward">Its ward.</param>
/// <param name="Plot">Its plot.</param>
/// <param name="CycleStart">When that period's entries opened.</param>
/// <param name="Entries">The final count, or the highest count seen before, or null.</param>
/// <param name="Final">Whether <paramref name="Entries"/> is the confirmed final count.</param>
/// <param name="Personal">Whether characters could enter for themselves, or null when that wasn't seen.</param>
/// <param name="FreeCompany">Whether characters could enter for their Free Company, or null when that wasn't seen.</param>
public sealed record PlotPeriod(string World, int Ward, int Plot, DateTimeOffset CycleStart, int? Entries, bool Final, bool? Personal, bool? FreeCompany);

/// <summary>
/// What's known of the finished lotteries for a plot, newest first. Every ward of a district has the same plots, and the
/// second half of a ward (plots 31 to 60) repeats the first, so the same spot in other wards says something about it too.
/// </summary>
/// <param name="Here">The plot's own lotteries.</param>
/// <param name="Wards">Those of the same spot elsewhere on its world.</param>
/// <param name="Worlds">Those of the same spot on the other worlds of its data centre.</param>
/// <param name="Since">When entries opened for the oldest lottery that's known of any plot, or null when none is.</param>
public sealed record PlotPast(IReadOnlyList<PlotPeriod> Here, IReadOnlyList<PlotPeriod> Wards, IReadOnlyList<PlotPeriod> Worlds, DateTimeOffset? Since);

/// <summary>A plot's past lotteries, from the player's own history and what's shipped with EstateKeeper.</summary>
public static class PlotHistory
{
    private const int HalfWard = HousingInfo.PlotsPerWard / 2;

    /// <summary>Gets the number of the plot at the same spot in the other half of the ward: 28 for 58, and 58 for 28.</summary>
    public static int OtherHalf(int plot) => plot > HalfWard ? plot - HalfWard : plot + HalfWard;

    /// <summary>Finds every finished lottery that says something about a plot.</summary>
    /// <param name="world">The plot's world.</param>
    /// <param name="district">Its district.</param>
    /// <param name="ward">Its ward.</param>
    /// <param name="plot">Its number.</param>
    /// <param name="own">The player's own history.</param>
    /// <param name="shared">The final counts shipped with EstateKeeper.</param>
    /// <param name="counts">The counts shipped with it from while entries were open. They tell of lotteries whose final count nobody saw.</param>
    /// <param name="near">Whether another world is in the same data centre.</param>
    /// <param name="now">The time now. A lottery that still takes entries is left out.</param>
    public static PlotPast For(
        string world, ResidentialDistrict district, int ward, int plot, LotteryHistoryData own, IEnumerable<CycleOutcome> shared, IEnumerable<LotteryObservation> counts, Func<string, bool> near, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(shared);
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentNullException.ThrowIfNull(near);
        var other = OtherHalf(plot);
        var length = LotteryRules.Default.EntryLength;
        var finals = shared.ToList();
        bool Spot(ResidentialDistrict d, int number) => d == district && (number == plot || number == other);
        bool Ours(string name) => name.Equals(world, StringComparison.OrdinalIgnoreCase);

        var seen = counts.Where(c => c.IsUsable && c.Phase == ObservedPhase.Entry && Spot(c.District, c.Plot)).GroupBy(c => c.Key).Select(g => Highest([.. g]));
        var known = HistoryBundle.Merge((own.Outcomes ?? []).Where(o => Spot(o.District, o.Plot)), finals.Where(o => Spot(o.District, o.Plot)).Concat(seen))
            .Where(o => o.CycleStart + length <= now && o.Status != OutcomeStatus.Unknown)
            .OrderByDescending(o => o.CycleStart).ThenBy(o => o.World, StringComparer.Ordinal).ThenBy(o => o.Ward).ThenBy(o => o.Plot)
            .ToList();
        var here = known.Where(o => Ours(o.World) && o.Ward == ward && o.Plot == plot);
        var wards = known.Where(o => Ours(o.World) && (o.Ward != ward || o.Plot != plot));
        var worlds = known.Where(o => !Ours(o.World) && near(o.World));
        var starts = (own.Outcomes ?? []).Concat(finals).Select(o => o.CycleStart).ToList();
        return new PlotPast([.. here.Select(Period)], [.. wards.Select(Period)], [.. worlds.Select(Period)], starts.Count == 0 ? null : starts.Min());
    }

    private static PlotPeriod Period(CycleOutcome o)
    {
        var final = o.Status == OutcomeStatus.Confirmed;
        return new PlotPeriod(o.World, o.Ward, o.Plot, o.CycleStart, final ? o.ConfirmedEntries : o.AtLeast ?? o.EstimatedEntries, final, o.Personal, o.FreeCompany);
    }

    // Counts of one lottery from while its entries were open, as an outcome without a final count.
    private static CycleOutcome Highest(List<LotteryObservation> counts)
    {
        var last = counts.MaxBy(c => c.ObservedAt)!;
        return new CycleOutcome
        {
            World = last.World,
            DataCenter = last.DataCenter,
            District = last.District,
            Ward = last.Ward,
            Plot = last.Plot,
            Size = last.Size,
            Personal = last.Personal,
            FreeCompany = last.FreeCompany,
            Price = last.Price,
            CycleStart = last.CycleStart,
            Status = OutcomeStatus.Partial,
            AtLeast = counts.Max(c => c.Entries),
            SeenAt = last.ObservedAt,
        };
    }
}
