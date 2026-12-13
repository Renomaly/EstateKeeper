using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>Every housing furnishing in the game, read once from the game's data.</summary>
internal sealed class FurnitureCatalog
{
    private readonly List<Furnishing> all;

    public FurnitureCatalog()
    {
        var indoor = Plugin.DataManager.GetExcelSheet<HousingFurniture>()
            .Where(f => f.Item.RowId != 0 && f.Item.IsValid)
            .Select(f => new Furnishing(f.Item.RowId, f.Item.Value.Name.ToString(), f.Item.Value.Icon, false, f.Item.Value.ItemSearchCategory.RowId != 0));
        var outdoor = Plugin.DataManager.GetExcelSheet<HousingYardObject>()
            .Where(f => f.Item.RowId != 0 && f.Item.IsValid)
            .Select(f => new Furnishing(f.Item.RowId, f.Item.Value.Name.ToString(), f.Item.Value.Icon, true, f.Item.Value.ItemSearchCategory.RowId != 0));
        all = indoor.Concat(outdoor)
            .Where(f => f.Name.Length > 0)
            .DistinctBy(f => f.ItemId)
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public int Count => all.Count;

    public IReadOnlyList<Furnishing> Search(string text, int limit = 40)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        return all
            .Where(f => words.All(w => f.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();
    }

    public Furnishing? Find(uint itemId) => all.FirstOrDefault(f => f.ItemId == itemId);

    /// <summary>Finds a furnishing by its exact name (any case), for layout files that only name items.</summary>
    public Furnishing? FindByName(string name) => all.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets every furnishing's item id.</summary>
    public HashSet<uint> AllIds() => all.Select(f => f.ItemId).ToHashSet();

    /// <summary>Gets whether the item can be listed on the market board.</summary>
    public bool IsMarketable(uint itemId) => Find(itemId)?.Marketable ?? true;

    internal sealed record Furnishing(uint ItemId, string Name, uint Icon, bool Outdoor, bool Marketable);
}
