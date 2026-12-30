namespace EstateKeeper.Core.Gardening;

/// <summary>What becomes of a crop while nobody comes by.</summary>
public enum AwayFate
{
    /// <summary>It dies, also when it's watered right before the player leaves.</summary>
    Dies,

    /// <summary>It lives if it's watered right before the player leaves, and not otherwise.</summary>
    LivesWatered,

    /// <summary>It's ready when the player is back.</summary>
    Ready,

    /// <summary>It goes on growing.</summary>
    Grows,
}

/// <summary>A crop, and what becomes of it while nobody comes by.</summary>
/// <param name="Spot">Its bed.</param>
/// <param name="Fate">What becomes of it.</param>
/// <param name="WaterBy">By when somebody else would have to water it if the player does before they leave, or null when it needs no more.</param>
public sealed record AwayCrop(BedSpot Spot, AwayFate Fate, DateTimeOffset? WaterBy);

/// <summary>
/// Works out what a garden comes to while the player is away: "What if I'm away for five days?" (Renomaly, 2026-12-27). It only
/// tells. Nothing is planned or paused for it.
/// </summary>
public static class GardenAway
{
    /// <summary>Goes through what grows in a garden, bed by bed.</summary>
    /// <param name="page">The garden, as it is when the player leaves.</param>
    /// <param name="until">When they're back.</param>
    public static IReadOnlyList<AwayCrop> Of(GardenPage page, DateTimeOffset until)
    {
        ArgumentNullException.ThrowIfNull(page);
        return [.. page.Spots.Where(s => s.Reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting).Select(s => Of(s, page.Clock.Now, until))];
    }

    private static AwayCrop Of(BedSpot spot, DateTimeOffset now, DateTimeOffset until)
    {
        var ready = spot.Reading.ReadyAt;
        AwayFate Lives() => ready <= until ? AwayFate.Ready : AwayFate.Grows;

        // One that EstateKeeper doesn't know may be one of the thirstiest, and one it knows not to wilt never does.
        var lasts = spot.Bed.Growing is { } crop ? crop.Wilts : TimeSpan.FromHours(24);
        var dies = now + lasts + BedReading.DiesAfter;
        if (dies is { } dead && dead <= until && !(ready <= dead))
        {
            return new(spot, AwayFate.Dies, dead);
        }

        return new(spot, spot.Reading.DiesAt <= until ? AwayFate.LivesWatered : Lives(), null);
    }
}
