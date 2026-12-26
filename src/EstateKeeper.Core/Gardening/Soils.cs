namespace EstateKeeper.Core.Gardening;

/// <summary>A soil that raises the chance of a cross. Its name comes from the game when shown.</summary>
/// <param name="Item">The item.</param>
/// <param name="CrossesIn100">How many of 100 crosses take in it, as players measured it.</param>
public sealed record Soil(uint Item, int CrossesIn100);

/// <summary>The game's soils. Their names come from the game when shown.</summary>
public static class Soils
{
    /// <summary>A plain soil, for a bed that can't be crossed. It's the cheapest.</summary>
    public const uint Potting = 16026;

    /// <summary>Gets every soil, from the plain one on: the Shroud's, La Noscea's and Thanalan's, each from grade 1 to 3.</summary>
    public static IReadOnlyList<uint> All { get; } = [Potting, 7761, 7762, 7763, 7758, 7759, 7760, 7764, 7765, 7766];

    /// <summary>Gets Grade 3 Thanalan Topsoil, which crosses the most.</summary>
    public static Soil Best { get; } = new(7766, 89);

    /// <summary>Gets the three Thanalan topsoils: only they raise the chance of a cross.</summary>
    public static IReadOnlyList<Soil> ForCrossing { get; } = [Best, new(7765, 71), new(7764, 50)];

    /// <summary>Gets the three Shroud topsoils: a bed gives more crops in them.</summary>
    public static IReadOnlyList<uint> ForCrops { get; } = [7761, 7762, 7763];

    /// <summary>Gets one of the Thanalan topsoils, or null for a soil that doesn't raise it.</summary>
    /// <param name="item">The soil item.</param>
    public static Soil? Crossing(uint item) => ForCrossing.FirstOrDefault(s => s.Item == item);

    /// <summary>
    /// Gets what a soil is good for. The game still promises better crops from La Noscean topsoils, but since patch 6.0 the
    /// only crop that has a high quality is the Blood Pepper.
    /// </summary>
    /// <param name="item">The soil item.</param>
    public static string GoodFor(uint item) => item switch
    {
        7761 or 7762 or 7763 => "Often gives more crops.",
        7758 or 7759 or 7760 => "Often gives Blood Peppers of higher quality. No other crop has any.",
        7764 or 7765 or 7766 => "Often crosses with the crop beside it.",
        _ => "Plain soil: the cheapest, and it does nothing extra.",
    };
}
