namespace EstateKeeper.Core.Decorating;

/// <summary>A part of a home that has a plan of its own: a floor, or the yard.</summary>
/// <param name="Floor">The floor, or null for the yard.</param>
/// <param name="Pieces">How many pieces the layout has there.</param>
public readonly record struct PlanPart(HouseFloor? Floor, int Pieces)
{
    /// <summary>Gets its name.</summary>
    public string Name => Floor is { } floor ? FurnishingRows.NameOf(floor) : "Yard";
}

/// <summary>How a plan fits into a picture. North is up, and one yalm is as long across as it is down.</summary>
/// <param name="Yalm">How long a yalm is in the picture.</param>
/// <param name="X">Where the home's middle is, from the left.</param>
/// <param name="Y">Where the home's middle is, from the top.</param>
public readonly record struct PlanFit(float Yalm, float X, float Y)
{
    /// <summary>Gets where a place is in the picture.</summary>
    /// <param name="east">How far east of the middle it is, in yalms.</param>
    /// <param name="south">How far south of the middle it is, in yalms.</param>
    /// <returns>Where it is, from the left and from the top.</returns>
    public (float X, float Y) At(float east, float south) => (X + (east * Yalm), Y + (south * Yalm));
}

/// <summary>Draws up a layout's plan, floor by floor.</summary>
public static class FloorPlan
{
    // The room around the outermost pieces, and the least a picture shows: a floor with one chair isn't all chair.
    private const float Margin = 1.2f, Least = 12;

    /// <summary>Gets the parts of the home the layout uses, from the top of the house down, and the yard last.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The parts.</returns>
    public static IReadOnlyList<PlanPart> Parts(LayoutPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return [.. plan.Spots.GroupBy(s => s.Floor).OrderBy(g => g.Key is null).ThenByDescending(g => g.Key).Select(g => new PlanPart(g.Key, g.Count()))];
    }

    /// <summary>Gets the part that has the most of a furnishing.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="itemId">The furnishing.</param>
    /// <returns>The part, or null when the layout doesn't use it.</returns>
    public static PlanPart? PartWith(LayoutPlan plan, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Parts(plan with { Spots = [.. plan.Spots.Where(s => s.ItemId == itemId)] }) is { Count: > 0 } parts ? parts.MaxBy(p => p.Pieces) : null;
    }

    /// <summary>
    /// Gets the part a layout opens on: the floor the player is on, or the next one on the way through the house, that has
    /// something ready to place. Without any it's the floor the player is on, or the one they come in by.
    /// </summary>
    /// <param name="plan">The plan, with at least one piece.</param>
    /// <param name="ready">The furnishings that are ready to place.</param>
    /// <param name="stands">The floor the player is on, or null while they're somewhere else.</param>
    /// <returns>The part.</returns>
    public static PlanPart OpensOn(LayoutPlan plan, IReadOnlySet<uint> ready, HouseFloor? stands = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(ready);
        int Turn(HouseFloor? part) => part is not { } floor ? int.MaxValue : floor == stands ? -1 : Array.IndexOf(PlacingRows.Way, floor);
        return Parts(plan)
            .OrderByDescending(p => plan.Spots.Any(s => s.Floor == p.Floor && ready.Contains(s.ItemId)))
            .ThenBy(p => Turn(p.Floor))
            .First();
    }

    /// <summary>
    /// Fits a part of the home into a picture. The floors share one, so a staircase stays where it is from floor to floor.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="yard">Whether it's the yard.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <returns>How it fits.</returns>
    public static PlanFit Fit(LayoutPlan plan, bool yard, float width, float height)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var spots = plan.Spots.Where(s => s.Outdoor == yard).ToList();
        if (spots.Count == 0)
        {
            return new PlanFit(Math.Min(width, height) / Least, width / 2, height / 2);
        }

        var (west, east, north, south) = (spots.Min(s => s.X), spots.Max(s => s.X), spots.Min(s => s.Y), spots.Max(s => s.Y));
        var yalm = Math.Min(width / Math.Max(Least, east - west + (2 * Margin)), height / Math.Max(Least, south - north + (2 * Margin)));
        return new PlanFit(yalm, (width / 2) - ((west + east) / 2 * yalm), (height / 2) - ((north + south) / 2 * yalm));
    }
}
