using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Counts remembered pieces of one quality (general shopping, Renomaly 2026-12-17). Places remember a Shopping tab
/// item's total under its id and its HQ pieces again under id + <see cref="HqOffset"/>, as the game numbers HQ items.
/// </summary>
public static class HeldQuality
{
    /// <summary>What the game adds to an item id for its high-quality version.</summary>
    public const uint HqOffset = 1_000_000;

    /// <summary>Gets the normal and high-quality pieces of an item a place holds.</summary>
    /// <param name="stock">The place.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>NQ and HQ pieces.</returns>
    public static (int Nq, int Hq) Of(FurnishingStock stock, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(stock);
        var total = stock.Items.GetValueOrDefault(itemId);
        var hq = Math.Min(total, stock.Items.GetValueOrDefault(itemId + HqOffset));
        return (total - hq, hq);
    }

    /// <summary>
    /// Gets the places as they look to a line that counts only <paramref name="quality"/>: each holds just that
    /// quality's pieces of the item, so the usual availability rules (retrieval, other characters) apply unchanged.
    /// </summary>
    /// <param name="stocks">Every remembered place.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="quality">What the line counts.</param>
    /// <returns>The places that hold some, holding only that item.</returns>
    public static List<FurnishingStock> Only(IEnumerable<FurnishingStock> stocks, uint itemId, ItemQuality quality)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        var result = new List<FurnishingStock>();
        foreach (var stock in stocks)
        {
            var (nq, hq) = Of(stock, itemId);
            var count = quality.Have(nq, hq);
            if (count > 0)
            {
                result.Add(new FurnishingStock
                {
                    Key = stock.Key,
                    Place = stock.Place,
                    Label = stock.Label,
                    CharacterId = stock.CharacterId,
                    EstateId = stock.EstateId,
                    SeenAt = stock.SeenAt,
                    Items = new Dictionary<uint, int> { [itemId] = count },
                });
            }
        }

        return result;
    }
}
