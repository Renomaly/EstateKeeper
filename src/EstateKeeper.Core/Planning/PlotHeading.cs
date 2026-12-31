using EstateKeeper.Core.Live;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Core.Planning;

/// <summary>What a click on a column heading over the plots sorts by, in the list for sale and in the watched plots.</summary>
/// <param name="List">The sort of the plots for sale.</param>
/// <param name="Watched">The sort of the watched plots.</param>
public sealed record PlotHeading(PlotSort List, WatchlistSort Watched)
{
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
    public bool IsMarked(bool watching, PlotSort list, WatchlistSort watched) => watching ? watched == Watched : list == List;
}
