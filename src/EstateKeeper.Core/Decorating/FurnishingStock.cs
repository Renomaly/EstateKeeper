namespace EstateKeeper.Core.Decorating;

/// <summary>Where a remembered set of furnishings is kept.</summary>
public enum StockPlace
{
    /// <summary>Placed inside a house.</summary>
    PlacedIndoors,

    /// <summary>Placed in a house's yard.</summary>
    PlacedOutdoors,

    /// <summary>In a house's storeroom.</summary>
    Storeroom,

    /// <summary>In a character's inventory or saddlebag.</summary>
    Bags,

    /// <summary>With a retainer.</summary>
    Retainer,
}

/// <summary>
/// The furnishings EstateKeeper last saw in one place (a house, its storeroom, a character's bags, a retainer).
/// Only kept on the player's PC, and replaced whole each time the place is seen again.
/// </summary>
public sealed class FurnishingStock
{
    /// <summary>Gets or sets the key that identifies the place, such as "estate:{id}:storeroom" or "retainer:{id}".</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets what kind of place it is.</summary>
    public StockPlace Place { get; set; }

    /// <summary>Gets or sets a short name for the place, such as "your FC house" or a retainer's name.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Gets or sets the character the place belongs to (bags and retainers), or 0.</summary>
    public ulong CharacterId { get; set; }

    /// <summary>Gets or sets the estate the place belongs to (placed items and storerooms), or null.</summary>
    public Guid? EstateId { get; set; }

    /// <summary>Gets or sets when it was last seen.</summary>
    public DateTimeOffset SeenAt { get; set; }

    /// <summary>Gets or sets how many of each furnishing (by item id) were there.</summary>
    public Dictionary<uint, int> Items { get; set; } = [];

    /// <summary>
    /// Gets or sets the dyed pieces among them, by <see cref="FurnishingInventory.DyedKey"/> (item and colour), or
    /// null when none are dyed. Lets a layout skip dyes for pieces already that colour (Renomaly, 2026-12-21).
    /// </summary>
    public Dictionary<ulong, int>? Dyed { get; set; }

    /// <summary>
    /// Gets or sets the furnishings the player said are still here though the place hasn't been opened lately, or null
    /// when there are none. Forgotten as soon as EstateKeeper sees the place again.
    /// </summary>
    public List<uint>? Vouched { get; set; }
}

/// <summary>Where some of one furnishing are kept.</summary>
/// <param name="Stock">The place.</param>
/// <param name="Count">How many are there.</param>
public sealed record StockLocation(FurnishingStock Stock, int Count);

/// <summary>Answers "how many do I own, and where" from the remembered places.</summary>
public static class FurnishingInventory
{
    /// <summary>How long ago a place may have been seen to count as seen lately.</summary>
    public static readonly TimeSpan SeenLately = TimeSpan.FromDays(14);

    /// <summary>Takes the player's word that a furnishing is still where it was last seen.</summary>
    /// <param name="stock">The place.</param>
    /// <param name="itemId">The furnishing's item id.</param>
    /// <returns>What takes that back.</returns>
    public static Action Vouch(FurnishingStock stock, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(stock);
        if (stock.Vouched?.Contains(itemId) == true)
        {
            return () => { };
        }

        (stock.Vouched ??= []).Add(itemId);
        return () =>
        {
            stock.Vouched?.Remove(itemId);
            stock.Vouched = stock.Vouched is { Count: > 0 } ? stock.Vouched : null;
        };
    }

    /// <summary>Takes the player's word that a furnishing isn't where it was last seen anymore.</summary>
    /// <param name="stock">The place.</param>
    /// <param name="itemId">The furnishing's item id.</param>
    /// <returns>What takes that back.</returns>
    public static Action Forget(FurnishingStock stock, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(stock);
        var (items, dyed) = (stock.Items, stock.Dyed);
        var without = stock.Items = items.Where(i => i.Key != itemId).ToDictionary(i => i.Key, i => i.Value);
        stock.Dyed = dyed?.Where(d => d.Key >> 32 != itemId).ToDictionary(d => d.Key, d => d.Value) is { Count: > 0 } rest ? rest : null;
        return () =>
        {
            // Not when the place has been seen again since: then that's what is there.
            if (ReferenceEquals(stock.Items, without))
            {
                (stock.Items, stock.Dyed) = (items, dyed);
            }
        };
    }

    /// <summary>
    /// Replaces what a place holds. Returns true when anything changed (new place, other items or counts, or a
    /// new label), so the caller only saves when needed. <see cref="FurnishingStock.SeenAt"/> is always updated.
    /// </summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="seen">The place as just seen.</param>
    /// <returns>True when its contents or label changed.</returns>
    public static bool Record(List<FurnishingStock> stocks, FurnishingStock seen)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        ArgumentNullException.ThrowIfNull(seen);
        var items = seen.Items.Where(kv => kv.Key != 0 && kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        var dyed = seen.Dyed?.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value) is { Count: > 0 } d ? d : null;
        var existing = stocks.FirstOrDefault(s => s.Key == seen.Key);
        if (existing is null)
        {
            if (items.Count == 0)
            {
                return false; // Nothing worth remembering about an empty place we've never seen.
            }

            seen.Items = items;
            seen.Dyed = dyed;
            stocks.Add(seen);
            return true;
        }

        var changed = existing.Label != seen.Label
            || existing.Place != seen.Place
            || existing.Items.Count != items.Count
            || items.Any(kv => !existing.Items.TryGetValue(kv.Key, out var n) || n != kv.Value)
            || (existing.Dyed?.Count ?? 0) != (dyed?.Count ?? 0)
            || (dyed?.Any(kv => existing.Dyed is null || !existing.Dyed.TryGetValue(kv.Key, out var n) || n != kv.Value) ?? false)
            || existing.Vouched is not null;
        existing.Label = seen.Label;
        existing.Place = seen.Place;
        existing.CharacterId = seen.CharacterId;
        existing.EstateId = seen.EstateId;
        existing.SeenAt = seen.SeenAt;
        existing.Items = items;
        existing.Dyed = dyed;
        existing.Vouched = null;
        return changed;
    }

    /// <summary>Gets the key a dyed piece is kept under in <see cref="FurnishingStock.Dyed"/>.</summary>
    /// <param name="itemId">The furnishing's item id.</param>
    /// <param name="stain">The game's dye colour (Stain row).</param>
    /// <returns>The key.</returns>
    public static ulong DyedKey(uint itemId, uint stain) => ((ulong)itemId << 32) | stain;

    /// <summary>
    /// Gets how many of a layout's dyed pieces that take one dye item the player already owns in that colour, so they
    /// need no dye. Each furnishing and colour counts at most as many pieces as the layout dyes.
    /// </summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="pieces">The layout's dyed pieces.</param>
    /// <param name="dyeItemId">The dye item.</param>
    /// <returns>Pieces already dyed.</returns>
    public static int AlreadyDyed(IEnumerable<FurnishingStock> stocks, IEnumerable<DyedPiece>? pieces, uint dyeItemId)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        if (pieces is null)
        {
            return 0;
        }

        var owned = new Dictionary<ulong, int>();
        foreach (var (key, n) in stocks.Where(s => s.Dyed is not null).SelectMany(s => s.Dyed!))
        {
            owned[key] = owned.GetValueOrDefault(key) + n;
        }

        return pieces.Where(p => p.DyeItemId == dyeItemId && p.ItemId != 0)
            .GroupBy(p => DyedKey(p.ItemId, p.Stain))
            .Sum(g => Math.Min(g.Sum(p => p.Count), owned.GetValueOrDefault(g.Key)));
    }

    /// <summary>Gets how many of an item the player owns across every remembered place.</summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="itemId">The furnishing's item id.</param>
    /// <returns>The total count.</returns>
    public static int Owned(IEnumerable<FurnishingStock> stocks, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        return stocks.Sum(s => s.Items.TryGetValue(itemId, out var n) ? n : 0);
    }

    /// <summary>Gets where an item is kept, most first.</summary>
    /// <param name="stocks">All remembered places.</param>
    /// <param name="itemId">The furnishing's item id.</param>
    /// <returns>The places holding it.</returns>
    public static IReadOnlyList<StockLocation> Where(IEnumerable<FurnishingStock> stocks, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        return stocks
            .Where(s => s.Items.TryGetValue(itemId, out var n) && n > 0)
            .Select(s => new StockLocation(s, s.Items[itemId]))
            .OrderByDescending(l => l.Count)
            .ThenBy(l => l.Stock.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Gets every owned furnishing with its total count.</summary>
    /// <param name="stocks">All remembered places.</param>
    /// <returns>Item id to total count.</returns>
    public static Dictionary<uint, int> Totals(IEnumerable<FurnishingStock> stocks)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        var totals = new Dictionary<uint, int>();
        foreach (var (id, n) in stocks.SelectMany(s => s.Items))
        {
            totals[id] = totals.GetValueOrDefault(id) + n;
        }

        return totals;
    }

    /// <summary>
    /// Describes where an item is in a few words, such as "Mira 2, placed 6": the places with the most first, and several
    /// homes or storerooms as one.
    /// </summary>
    /// <param name="locations">Where it is, from <see cref="Where"/>.</param>
    /// <param name="character">The logged-in character, whose bags are just "bags".</param>
    /// <returns>A short phrase, or an empty string.</returns>
    public static string Brief(IReadOnlyList<StockLocation> locations, ulong character)
    {
        ArgumentNullException.ThrowIfNull(locations);
        var words = string.Join(", ", locations
            .GroupBy(l => l.Stock.Place switch
            {
                StockPlace.PlacedIndoors => "placed",
                StockPlace.PlacedOutdoors => "yard",
                StockPlace.Storeroom => "storeroom",
                StockPlace.Bags => l.Stock.CharacterId == character ? "bags" : $"{l.Stock.Label}'s bags",
                _ => l.Stock.Label,
            })
            .Select(g => (Place: g.Key, Count: g.Sum(l => l.Count)))
            .OrderByDescending(g => g.Count)
            .Select(g => $"{g.Place} {g.Count}"));
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>Describes where an item is, such as "1 placed, 1 in storeroom" or "6 with Ivy".</summary>
    /// <param name="locations">Where it is, from <see cref="Where"/>.</param>
    /// <returns>A short phrase, or an empty string.</returns>
    public static string Describe(IReadOnlyList<StockLocation> locations)
    {
        ArgumentNullException.ThrowIfNull(locations);
        return string.Join(", ", locations.Select(l => l.Stock.Place switch
        {
            StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors => $"{l.Count} placed in {l.Stock.Label}",
            StockPlace.Storeroom => $"{l.Count} in {l.Stock.Label}'s storeroom",
            StockPlace.Bags => $"{l.Count} in {l.Stock.Label}'s inventory",
            _ => $"{l.Count} with {l.Stock.Label}",
        }));
    }
}
