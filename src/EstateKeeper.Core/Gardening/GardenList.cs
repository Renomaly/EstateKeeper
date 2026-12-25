using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>In which order the page with all gardens has the homes. Saved as a number, so new choices go at the end.</summary>
public enum GardenOrder
{
    /// <summary>The garden that needs the player first.</summary>
    Urgent,

    /// <summary>The garden with something to harvest first.</summary>
    Ready,

    /// <summary>As the player has their homes.</summary>
    Homes,
}

/// <summary>Which beds the page with all gardens shows.</summary>
public enum GardenFilter
{
    /// <summary>All beds with something in them.</summary>
    Everything,

    /// <summary>Those to water today.</summary>
    ToWater,

    /// <summary>Those to harvest.</summary>
    Ready,
}

/// <summary>A home and what there is to say about its garden.</summary>
/// <param name="Home">The home.</param>
/// <param name="Page">Its garden.</param>
public sealed record HomeGarden(Estate Home, GardenPage Page);

/// <summary>The gardens of all homes on one page.</summary>
public static class GardenList
{
    /// <summary>Puts the homes in the order the player chose. Those that are alike stay in their own order.</summary>
    public static IReadOnlyList<HomeGarden> Sorted(IEnumerable<HomeGarden> gardens, GardenOrder order)
    {
        ArgumentNullException.ThrowIfNull(gardens);
        return order switch
        {
            GardenOrder.Homes => [.. gardens],
            GardenOrder.Ready => [.. gardens.OrderBy(g => FirstReady(g.Page)).ThenBy(g => Urgency(g.Page))],
            _ => [.. gardens.OrderBy(g => Urgency(g.Page))],
        };
    }

    /// <summary>Gets a garden's rows that a filter shows.</summary>
    public static IReadOnlyList<GardenRow> Shown(GardenPage page, GardenFilter filter)
    {
        ArgumentNullException.ThrowIfNull(page);
        return filter switch
        {
            GardenFilter.ToWater => [.. page.Rows.Where(r => r.Beds[0].Reading.ToWater)],
            GardenFilter.Ready => [.. page.Rows.Where(r => r.Beds[0].Reading.State == BedState.Ready)],
            _ => page.Rows,
        };
    }

    // What needs the player first: what wilts, what is to be watered, the most to harvest, dead crops, then what is due next.
    private static (int Rank, DateTimeOffset At, int Fewer) Urgency(GardenPage page)
    {
        var counts = page.Counts;
        if (counts.ToWater > 0)
        {
            var beds = page.Spots.Where(s => s.Reading.ToWater && (counts.Wilting == 0 || s.Reading.State == BedState.Wilting));
            return (counts.Wilting > 0 ? 0 : 1, beds.Min(s => counts.Wilting > 0 ? s.Reading.DiesAt : s.Reading.WaterBy) ?? DateTimeOffset.MinValue, -counts.ToWater);
        }

        return counts.Ready > 0 ? (2, default, -counts.Ready)
            : counts.Dead > 0 ? (3, default, -counts.Dead)
            : counts.Growing > 0 ? (4, Earlier(counts.NextWaterAt, counts.NextReadyAt) ?? DateTimeOffset.MaxValue, 0)
            : (5, default, 0);
    }

    private static DateTimeOffset FirstReady(GardenPage page) => page.Counts.Ready > 0 ? DateTimeOffset.MinValue : page.Counts.NextReadyAt ?? DateTimeOffset.MaxValue;

    private static DateTimeOffset? Earlier(DateTimeOffset? one, DateTimeOffset? other) => one is null || other < one ? other : one;
}
