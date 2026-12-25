namespace EstateKeeper.Core.Gardening;

/// <summary>The soils that matter for crossing seeds. Their names come from the game when shown.</summary>
/// <param name="Item">The item.</param>
/// <param name="CrossesIn100">How many of 100 crosses take in it, as players measured it.</param>
public sealed record Soil(uint Item, int CrossesIn100);

/// <summary>The soils for crossing seeds, from the one that crosses the most.</summary>
public static class Soils
{
    /// <summary>A plain soil, for a bed that can't be crossed. It's the cheapest.</summary>
    public const uint Potting = 16026;

    /// <summary>Gets Grade 3 Thanalan Topsoil, which crosses the most.</summary>
    public static Soil Best { get; } = new(7766, 89);

    /// <summary>Gets the three Thanalan topsoils: only they raise the chance of a cross.</summary>
    public static IReadOnlyList<Soil> ForCrossing { get; } = [Best, new(7765, 71), new(7764, 50)];
}
