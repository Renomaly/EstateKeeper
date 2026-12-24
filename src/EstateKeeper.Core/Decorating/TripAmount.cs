namespace EstateKeeper.Core.Decorating;

/// <summary>
/// How many pieces of an item a project's next trip buys, when the player wants fewer than are missing (Renomaly,
/// 2026-12-24: "The amount should be easily editable by clicking on it"). The project still needs them all.
/// </summary>
public sealed class TripAmount
{
    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets how many to buy.</summary>
    public int Buy { get; set; }

    /// <summary>Gets or sets how many were missing when the player said so. What has come since counts towards the trip.</summary>
    public int Missing { get; set; }

    /// <summary>Gets how many the trip still has to buy, or null when it buys whatever is missing: also once it has bought them.</summary>
    /// <param name="missing">How many are missing now.</param>
    /// <returns>The pieces, or null.</returns>
    public int? Left(int missing) => Buy - Math.Max(0, Missing - missing) is var left && left > 0 && left < missing ? left : null;
}
