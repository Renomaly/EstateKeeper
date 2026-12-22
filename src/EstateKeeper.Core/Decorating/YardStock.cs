namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Keeps a house's yard apart from its inside. The game only has the yard and its storeroom while the player is
/// outside on the plot, so they are remembered under their own keys (Renomaly 2026-12-22: pieces placed in the yard
/// still showed as "to retrieve", because the yard was only read from inside the house).
/// </summary>
public static class YardStock
{
    /// <summary>Gets the key of the pieces placed in a house's yard.</summary>
    /// <param name="estateId">The house.</param>
    /// <returns>The key.</returns>
    public static string PlacedKey(Guid estateId) => $"estate:{estateId}:yard";

    /// <summary>Gets the key of a house's outdoor storeroom.</summary>
    /// <param name="estateId">The house.</param>
    /// <returns>The key.</returns>
    public static string StoreroomKey(Guid estateId) => $"estate:{estateId}:yard-storeroom";

    /// <summary>
    /// Moves outdoor pieces out of a house's indoor storeroom, where earlier versions remembered both together. Left
    /// there, they would count a second time and never go away, as the indoor storeroom is read without them. Does
    /// nothing once they are apart. Pieces are dropped, not moved, when the outdoor storeroom is already remembered.
    /// </summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="estateId">The house.</param>
    /// <param name="indoorKey">The indoor storeroom's key.</param>
    /// <param name="label">The outdoor storeroom's name, such as "your yard".</param>
    /// <param name="isOutdoor">Whether an item is an outdoor furnishing.</param>
    /// <returns>True when anything changed.</returns>
    public static bool Separate(List<FurnishingStock> stocks, Guid estateId, string indoorKey, string label, Func<uint, bool> isOutdoor)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(isOutdoor);
        if (stocks.FirstOrDefault(s => s.Key == indoorKey) is not { } indoor)
        {
            return false;
        }

        var outdoor = indoor.Items.Where(kv => isOutdoor(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        if (outdoor.Count == 0)
        {
            return false;
        }

        indoor.Items = indoor.Items.Where(kv => !outdoor.ContainsKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var key = StoreroomKey(estateId);
        if (stocks.All(s => s.Key != key))
        {
            stocks.Add(new FurnishingStock
            {
                Key = key, Place = StockPlace.Storeroom, Label = label, EstateId = estateId, SeenAt = indoor.SeenAt, Items = outdoor,
            });
        }

        return true;
    }

    /// <summary>
    /// Gets whether a yard read is really another of the player's yards. The game may keep the last yard it loaded
    /// while the player walks to a second house in the same ward, and nothing in the read says whose it is.
    /// </summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="estateId">The house the player is at.</param>
    /// <param name="place">Placed outdoors, or the storeroom.</param>
    /// <param name="read">What was just read.</param>
    /// <returns>True when it matches another yard exactly, so it shouldn't be recorded for this one.</returns>
    public static bool IsAnotherYard(IEnumerable<FurnishingStock> stocks, Guid estateId, StockPlace place, IReadOnlyDictionary<uint, int> read)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(read);
        return read.Count > 0 && stocks.Any(s => s.EstateId is { } other && other != estateId
            && s.Key == (place == StockPlace.Storeroom ? StoreroomKey(other) : PlacedKey(other))
            && s.Items.Count == read.Count
            && read.All(kv => s.Items.TryGetValue(kv.Key, out var n) && n == kv.Value));
    }
}
