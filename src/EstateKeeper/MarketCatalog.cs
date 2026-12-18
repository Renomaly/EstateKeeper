using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Every item sold on the market board, by a merchant for gil or at an exchange for Poetics or scrips, for the Shopping tab's search (Renomaly approved
/// estatekeeper/general-shopping-list-concept.png, 2026-12-17; merchant-only items from step 2, 2026-12-18). Read
/// from game data the first time it's needed.
/// </summary>
internal sealed class MarketCatalog
{
    private readonly List<MarketItem> all;
    private readonly Dictionary<uint, MarketItem> byId;
    private readonly Dictionary<string, MarketItem> byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Initializes a new instance of the <see cref="MarketCatalog"/> class.</summary>
    /// <param name="exchangeable">Items exchanges hand over for Poetics or scrips (general shopping step 3), also searchable.</param>
    public MarketCatalog(IReadOnlyCollection<uint>? exchangeable = null)
    {
        var exchanges = exchangeable is null ? [] : new HashSet<uint>(exchangeable);
        var soldByMerchants = new HashSet<uint>();
        foreach (var shop in Plugin.DataManager.GetSubrowExcelSheet<GilShopItem>())
        {
            foreach (var entry in shop)
            {
                soldByMerchants.Add(entry.Item.RowId);
            }
        }

        all = Plugin.DataManager.GetExcelSheet<Item>()
            .Where(i => i.RowId != 0 && (Marketable(i) || (soldByMerchants.Contains(i.RowId) && i.PriceMid > 0) || exchanges.Contains(i.RowId)))
            .Select(i => new MarketItem(
                i.RowId,
                i.Name.ToString(),
                i.Icon,
                i.ItemUICategory.IsValid ? i.ItemUICategory.Value.Name.ToString() : string.Empty,
                i.CanBeHq,
                Math.Max(1, (int)i.StackSize),
                i.IsUnique,
                Marketable(i)))
            .Where(i => i.Name.Length > 0)
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        byId = all.ToDictionary(i => i.ItemId);
        foreach (var item in all)
        {
            byName.TryAdd(item.Name, item);
        }
    }

    /// <summary>Finds items whose name holds every word typed; names that start with the text come first.</summary>
    public IReadOnlyList<MarketItem> Search(string text, int limit = 30)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        var trimmed = text.Trim();
        return all
            .Where(i => words.All(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(i => !i.Name.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
            .Take(limit)
            .ToList();
    }

    /// <summary>Gets an item by id, or null when neither the market board nor a merchant sells it.</summary>
    public MarketItem? Find(uint itemId) => byId.GetValueOrDefault(itemId);

    /// <summary>Finds an item by its exact name (any case), for pasted lists.</summary>
    public MarketItem? FindByName(string name) => byName.GetValueOrDefault(name.Trim());

    private static bool Marketable(Item item) => item.ItemSearchCategory.RowId != 0 && !item.IsUntradable;

    /// <summary>An item sold on the market board, by a merchant, or both.</summary>
    /// <param name="ItemId">The item.</param>
    /// <param name="Name">Its name in the client's language.</param>
    /// <param name="Icon">Its icon.</param>
    /// <param name="Category">The game's item category, such as "Materials" or "Medicine".</param>
    /// <param name="CanBeHq">Whether it exists in high quality.</param>
    /// <param name="StackSize">How many fit in one slot.</param>
    /// <param name="Unique">Whether a character may hold only one.</param>
    /// <param name="Marketable">Whether players can sell it on the market board; false for items only merchants sell.</param>
    internal sealed record MarketItem(uint ItemId, string Name, uint Icon, string Category, bool CanBeHq, int StackSize, bool Unique, bool Marketable = true);
}
