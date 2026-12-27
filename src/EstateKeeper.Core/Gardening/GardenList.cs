using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>A home and what there is to say about its garden.</summary>
/// <param name="Home">The home.</param>
/// <param name="Page">Its garden.</param>
public sealed record HomeGarden(Estate Home, GardenPage Page);

/// <summary>The gardens of all homes on one page.</summary>
public static class GardenList
{
    /// <summary>
    /// Puts the gardens in the order Renomaly asked for (2026-12-26): "Crops at risk of dying. Crops requiring watering.
    /// Crops ready to harvest. Gardens requiring planting. Healthy gardens." Those that are alike stay in the player's own
    /// order.
    /// </summary>
    /// <param name="gardens">The homes with a garden.</param>
    /// <param name="toPlant">Gets how many beds of a garden are free to be planted, or null to count all empty ones.</param>
    public static IReadOnlyList<HomeGarden> Sorted(IEnumerable<HomeGarden> gardens, Func<HomeGarden, int>? toPlant = null)
    {
        ArgumentNullException.ThrowIfNull(gardens);
        return [.. gardens.OrderBy(g => Urgency(g.Page, toPlant?.Invoke(g) ?? g.Page.Counts.Empty))];
    }

    // The first crop to be lost comes first, then the most to harvest or to plant. Dead crops hold beds that could be planted.
    private static (int Rank, DateTimeOffset At, int Fewer) Urgency(GardenPage page, int toPlant)
    {
        var counts = page.Counts;
        return counts.Wilting > 0 ? (0, counts.NextDiesAt ?? DateTimeOffset.MinValue, -counts.Wilting)
            : counts.ToWater > 0 ? (1, page.WaterBy ?? DateTimeOffset.MinValue, -counts.ToWater)
            : counts.Ready > 0 ? (2, default, -counts.Ready)
            : counts.Dead > 0 ? (3, default, -counts.Dead)
            : toPlant > 0 ? (4, default, -toPlant)
            : counts.Growing > 0 ? (5, Earlier(counts.NextWaterAt, counts.NextReadyAt) ?? DateTimeOffset.MaxValue, 0)
            : (6, default, 0);
    }

    private static DateTimeOffset? Earlier(DateTimeOffset? one, DateTimeOffset? other) => one is null || other < one ? other : one;
}
