namespace EstateKeeper.Core.Decorating;

/// <summary>
/// How missing pieces are got, each piece in exactly one part, so that Homes and Shopping count alike (Renomaly, 2026-12-24:
/// "Decorate shows 276 missing, while Shopping shows 266 to buy for the same project").
/// </summary>
/// <param name="Buy">Bought for gil, also those without a price yet and those left out of shopping.</param>
/// <param name="Craft">Crafted by the player.</param>
/// <param name="Other">Got another way: for scrips or tokens, by hand, or not sold at all.</param>
public readonly record struct MissingPieces(int Buy, int Craft, int Other)
{
    /// <summary>Gets all of them.</summary>
    public int All => Buy + Craft + Other;

    /// <summary>Adds two together.</summary>
    /// <param name="a">The one.</param>
    /// <param name="b">The other.</param>
    public static MissingPieces operator +(MissingPieces a, MissingPieces b) => new(a.Buy + b.Buy, a.Craft + b.Craft, a.Other + b.Other);

    /// <summary>Gets the pieces that are got one way, or all of them.</summary>
    /// <param name="way">The way; anything but buying and crafting stands for all the other ways.</param>
    /// <returns>The pieces.</returns>
    public int By(GetBy? way) => way switch
    {
        null => All,
        GetBy.Buy => Buy,
        GetBy.Craft => Craft,
        _ => Other,
    };
}
