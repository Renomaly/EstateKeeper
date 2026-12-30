using EstateKeeper.Core.Live;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Planning;

/// <summary>What the Plots list is sorted by until the player picks something else (Renomaly, 2026-12-30: fewest entries).</summary>
public static class PlotSortDefault
{
    /// <summary>The sort a new player starts with.</summary>
    public const PlotSort Sort = PlotSort.LowestCurrent;

    /// <summary>
    /// Gives every saved filter whose sort no longer exists the default one. An older version can save such a sort again, so
    /// this happens at every start. Then it moves a list that is still on the default from before, Best chance, to the new one. That happens once: a player who
    /// goes back to Best chance keeps it. Saved data can't tell whether somebody chose Best chance or never changed it, so
    /// only a sort that came with a preset they picked is known to be theirs. Returns true when a sort changed.
    /// </summary>
    /// <param name="data">The saved data.</param>
    /// <param name="presetPicked">Whether the list shows a preset the player picked.</param>
    public static bool Settle(EstateData data, bool presetPicked)
    {
        ArgumentNullException.ThrowIfNull(data);
        var replaced = Replace(data.PlotFilter);
        foreach (var filter in data.PlotPresets.Select(p => p.Filter).Append(data.PlanFilter))
        {
            replaced |= Replace(filter);
        }

        if (data.PlotSortSettled)
        {
            return replaced;
        }

        data.PlotSortSettled = true;
        if (presetPicked || data.PlotFilter.Sort != PlotSort.BestOdds)
        {
            return replaced;
        }

        data.PlotFilter.Sort = Sort;
        return true;
    }

    private static bool Replace(PlotFilter? filter)
    {
        if (filter is null || Enum.IsDefined(filter.Sort))
        {
            return false;
        }

        filter.Sort = Sort;
        return true;
    }
}
