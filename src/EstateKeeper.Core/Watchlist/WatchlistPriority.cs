using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Watchlist;

/// <summary>What the Overview knows about one watched plot right now.</summary>
/// <param name="Plot">The watched plot.</param>
/// <param name="ForSale">Whether it is for sale (taking entries or first come, first served).</param>
/// <param name="FitsGoal">Whether an active housing goal wants it.</param>
/// <param name="Entries">Its entry count, when known.</param>
/// <param name="NewlyForSale">Whether it went up for sale in the last day.</param>
/// <param name="EntriesAdded">Entries added in the last day, when a count from a day ago is known.</param>
public sealed record WatchStatus(WatchedPlot Plot, bool ForSale, bool FitsGoal, int? Entries, bool NewlyForSale, int? EntriesAdded)
{
    /// <summary>Gets whether something worth saying happened: it went up for sale, or its entries jumped.</summary>
    public bool Changed => NewlyForSale || EntriesAdded >= WatchlistPriority.SignificantJump;

    /// <summary>Gets whether the plot is worth a line of its own on the Overview: it's for sale or something changed.</summary>
    public bool Notable => ForSale || Changed;
}

/// <summary>
/// Orders the watchlist for the Overview (audit 2026-12-20): plots for sale that fit a goal first, then plots that
/// changed in the last day, then other plots for sale, then favourites, then the rest in the player's own order.
/// </summary>
public static class WatchlistPriority
{
    /// <summary>Entries added in a day that count as a significant jump.</summary>
    public const int SignificantJump = 3;

    /// <summary>How far back "today" looks for changes.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(1);

    /// <summary>Orders plots by what needs a look first. The sort is stable, so ties keep the player's order.</summary>
    public static IReadOnlyList<WatchStatus> Order(IEnumerable<WatchStatus> plots)
    {
        ArgumentNullException.ThrowIfNull(plots);
        return plots
            .Select((p, i) => (p, i))
            .OrderByDescending(x => x.p.ForSale && x.p.FitsGoal)
            .ThenByDescending(x => x.p.Changed)
            .ThenByDescending(x => x.p.ForSale)
            .ThenByDescending(x => x.p.Plot.Want == PlotWant.Favourite)
            .ThenBy(x => x.i)
            .Select(x => x.p)
            .ToList();
    }

    /// <summary>
    /// Gets how many entries a plot gained in the last day: its count now minus the last usable count seen at least a
    /// day ago in the same entry period. Null when there's no count from a day ago to compare with.
    /// </summary>
    public static int? EntriesAdded(
        IEnumerable<LotteryObservation> observations,
        string world,
        ResidentialDistrict district,
        int ward,
        int plot,
        DateTimeOffset cycleStart,
        int? entriesNow,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(observations);
        if (entriesNow is not { } current)
        {
            return null;
        }

        var cutoff = now - Window;
        var cycle = cycleStart.ToUniversalTime();
        var before = observations
            .Where(o => o.IsUsable
                && o.District == district && o.Ward == ward && o.Plot == plot
                && string.Equals(o.World, world, StringComparison.OrdinalIgnoreCase)
                && o.CycleStart.ToUniversalTime() == cycle
                && o.ObservedAt <= cutoff)
            .OrderByDescending(o => o.ObservedAt)
            .FirstOrDefault();
        return before is null ? null : Math.Max(0, current - before.Entries);
    }
}
