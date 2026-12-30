using EstateKeeper.Core.Live;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Core.Planning;

/// <summary>What a click on a column heading over the plots sorts by, in the list for sale and in the watched plots.</summary>
/// <param name="List">The sort of the plots for sale.</param>
/// <param name="Watched">The sort of the watched plots.</param>
/// <param name="Marks">Whether the heading has the arrow while the list is sorted that way.</param>
public sealed record PlotHeading(PlotSort List, WatchlistSort Watched, bool Marks = true)
{
    /// <summary>
    /// The plot's address: fewest entries first (Renomaly, 2026-12-30). The arrow stays over the entries, the column that is
    /// sorted.
    /// </summary>
    public static readonly PlotHeading Plot = new(PlotSort.LowestCurrent, WatchlistSort.Competition, Marks: false);

    /// <summary>The price: lowest first.</summary>
    public static readonly PlotHeading Price = new(PlotSort.Cheapest, WatchlistSort.Price);

    /// <summary>The entries: fewest first.</summary>
    public static readonly PlotHeading Entries = new(PlotSort.LowestCurrent, WatchlistSort.Competition);

    /// <summary>The chance: best first.</summary>
    public static readonly PlotHeading Chance = new(PlotSort.BestOdds, WatchlistSort.WinningChance);

    /// <summary>Gets whether the heading has the arrow.</summary>
    /// <param name="watching">Whether the watched plots show.</param>
    /// <param name="list">The sort of the plots for sale.</param>
    /// <param name="watched">The sort of the watched plots.</param>
    public bool IsMarked(bool watching, PlotSort list, WatchlistSort watched) => Marks && (watching ? watched == Watched : list == List);
}
