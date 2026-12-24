using Dalamud.Game;
using EstateKeeper.Core.Decorating;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>Every housing furnishing in the game, read once from the game's data.</summary>
internal sealed class FurnitureCatalog
{
    private readonly List<Furnishing> all;
    private readonly Dictionary<uint, Furnishing> byId;
    private readonly Dictionary<string, Furnishing> byName;
    private readonly Dictionary<DyeBin, uint> spectrum = [];
    private readonly Dictionary<uint, string> catalogCategory = [];
    private readonly HashSet<uint> paintingIds;
    private readonly List<string> kinds = [];

    public FurnitureCatalog()
    {
        kinds.AddRange(Plugin.DataManager.GetExcelSheet<FurnitureCatalogCategory>().Select(c => c.Category.ToString()).Where(c => c.Length > 0));

        // The housing catalog's own categories (Tables, Partitions, Wall-mounted…), the names players see in game.
        foreach (var row in Plugin.DataManager.GetExcelSheet<FurnitureCatalogItemList>())
        {
            if (row.Item.RowId != 0 && row.Category.IsValid)
            {
                catalogCategory.TryAdd(row.Item.RowId, row.Category.Value.Category.ToString());
            }
        }

        foreach (var row in Plugin.DataManager.GetExcelSheet<YardCatalogItemList>())
        {
            if (row.Item.RowId != 0 && row.Category.IsValid)
            {
                catalogCategory.TryAdd(row.Item.RowId, row.Category.Value.Category.ToString());
            }
        }

        var indoor = Plugin.DataManager.GetExcelSheet<HousingFurniture>()
            .Where(f => f.Item.RowId != 0 && f.Item.IsValid)
            .Select(f => new Furnishing(f.Item.RowId, f.Item.Value.Name.ToString(), f.Item.Value.Icon, false, f.Item.Value.ItemSearchCategory.RowId != 0, CategoryOf(f.Item.Value, false)));
        var outdoor = Plugin.DataManager.GetExcelSheet<HousingYardObject>()
            .Where(f => f.Item.RowId != 0 && f.Item.IsValid)
            .Select(f => new Furnishing(f.Item.RowId, f.Item.Value.Name.ToString(), f.Item.Value.Icon, true, f.Item.Value.ItemSearchCategory.RowId != 0, CategoryOf(f.Item.Value, true)));
        // Paintings (ItemUICategory 95) hang in picture frames and dyes colour furnishings: Re:MakePlace layouts list
        // both, so the catalog knows them too (Renomaly's layout file, 2026-12-14).
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        var paintings = items
            .Where(i => i.ItemUICategory.RowId == PaintingCategory)
            .Select(i => new Furnishing(i.RowId, i.Name.ToString(), i.Icon, false, i.ItemSearchCategory.RowId != 0, CategoryOf(i, false)));
        var dyeIds = Plugin.DataManager.GetExcelSheet<Stain>()
            .SelectMany(s => s.Item)
            .Where(r => r.RowId != 0 && r.IsValid)
            .Select(r => r.RowId)
            .ToHashSet();
        // Since patch 7.5 most colours use one of three spectrum dyes (Renomaly, 2026-12-14). Found by English name,
        // so the lookup works in every client language.
        var english = Plugin.DataManager.GetExcelSheet<Item>(ClientLanguage.English);
        foreach (var bin in new[] { DyeBin.Standard, DyeBin.Wide1, DyeBin.Wide2 })
        {
            var wanted = DyeSpectrum.ItemName(bin)!;
            if (english.FirstOrDefault(i => i.Name.ToString().Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { RowId: not 0 } row)
            {
                spectrum[bin] = row.RowId;
                dyeIds.Add(row.RowId);
            }
        }

        // Fixtures (walls, floors, lights, roofs, windows, doors…), for "Include exterior fixtures" on import (approved
        // mock-up, 2026-12-21) and for adding by hand. Found by the English names of their item categories, so it works in every client language.
        var fixtureCategories = Plugin.DataManager.GetExcelSheet<ItemUICategory>(ClientLanguage.English)
            .Where(c => IndoorFixtureCategories.Contains(c.Name.ToString()) || OutdoorFixtureCategories.Contains(c.Name.ToString()))
            .ToDictionary(c => c.RowId, c => OutdoorFixtureCategories.Contains(c.Name.ToString()));
        var fixtures = items
            .Where(i => fixtureCategories.ContainsKey(i.ItemUICategory.RowId))
            .Select(i => new Furnishing(i.RowId, i.Name.ToString(), i.Icon, fixtureCategories[i.ItemUICategory.RowId], i.ItemSearchCategory.RowId != 0, FixtureCategory))
            .ToList();
        paintingIds = items.Where(i => i.ItemUICategory.RowId == PaintingCategory).Select(i => i.RowId).ToHashSet();

        var dyes = dyeIds
            .Select(id => items.GetRowOrDefault(id))
            .Where(i => i is not null)
            .Select(i => new Furnishing(i!.Value.RowId, i.Value.Name.ToString(), i.Value.Icon, false, i.Value.ItemSearchCategory.RowId != 0, DyeCategory));
        all = indoor.Concat(outdoor).Concat(paintings).Concat(dyes).Concat(fixtures)
            .Where(f => f.Name.Length > 0)
            .DistinctBy(f => f.ItemId)
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        byId = all.ToDictionary(f => f.ItemId);
        byName = new Dictionary<string, Furnishing>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in all)
        {
            byName.TryAdd(f.Name, f);
        }
    }

    private const uint PaintingCategory = 95;

    public int Count => all.Count;

    /// <summary>Gets every furnishing, by name.</summary>
    public IReadOnlyList<Furnishing> All => all;

    /// <summary>Gets the kinds of indoor furnishings, in the order of the game's own catalogue.</summary>
    public IReadOnlyList<string> Kinds => kinds;

    public Furnishing? Find(uint itemId) => byId.GetValueOrDefault(itemId);

    /// <summary>Finds a furnishing by its exact name (any case), for layout files that only name items.</summary>
    public Furnishing? FindByName(string name) => byName.GetValueOrDefault(name);

    /// <summary>
    /// Finds the dye item for a layout colour: the stain with exactly that colour (housing dyes first), then the spectrum dye
    /// it belongs to since patch 7.5, or its own dye item for Pure White, Jet Black and general-purpose dyes.
    /// </summary>
    public uint? DyeFor(uint rgb)
    {
        if (StainRow(rgb) is not { } found)
        {
            return null;
        }

        var englishName = Plugin.DataManager.GetExcelSheet<Stain>(ClientLanguage.English).GetRowOrDefault(found.RowId)?.Name.ToString() ?? string.Empty;
        if (spectrum.TryGetValue(DyeSpectrum.Of(englishName), out var bin))
        {
            return bin;
        }

        var own = found.Item.FirstOrDefault(i => i.RowId != 0 && i.IsValid).RowId;
        return own != 0 ? own : null;
    }

    /// <summary>Gets every exterior fixture item, with the game's fixture row it installs.</summary>
    public IEnumerable<(uint ItemId, uint Row)> FixtureRows()
    {
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        return all.Where(f => f.Category == FixtureCategory && f.Outdoor).Select(f => (f.ItemId, items.GetRow(f.ItemId).AdditionalData.RowId));
    }

    /// <summary>Gets the game's dye colour (Stain row) for a layout colour, or null when no dye has that colour.</summary>
    public uint? StainFor(uint rgb) => StainRow(rgb)?.RowId;

    private static Stain? StainRow(uint rgb) => Plugin.DataManager.GetExcelSheet<Stain>()
        .Where(s => s.RowId != 0 && (s.Color & 0xFFFFFF) == rgb)
        .OrderByDescending(s => s.IsHousingApplicable)
        .Select(s => (Stain?)s)
        .FirstOrDefault();

    /// <summary>Gets every furnishing's item id.</summary>
    public HashSet<uint> AllIds() => [.. byId.Keys];

    /// <summary>
    /// Gets whether the item can be listed on the market board. Items that aren't furnishings (Shopping tab lists)
    /// are read from the Item sheet, so an item only merchants sell isn't priced on the market board.
    /// </summary>
    public bool IsMarketable(uint itemId) => Find(itemId)?.Marketable
        ?? (Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not { } item || (item.ItemSearchCategory.RowId != 0 && !item.IsUntradable));

    /// <summary>The group name dyes share in Decorate's Category grouping.</summary>
    internal const string DyeCategory = "Dyes";

    /// <summary>The group name fixtures share in Decorate's Category grouping.</summary>
    internal const string FixtureCategory = "Fixtures";

    // The game's item categories for fixtures, by their English names.
    private static readonly HashSet<string> IndoorFixtureCategories = new(StringComparer.OrdinalIgnoreCase) { "Interior Wall", "Flooring", "Ceiling Light" };
    private static readonly HashSet<string> OutdoorFixtureCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Roof", "Exterior Wall", "Window", "Door", "Roof Decoration", "Exterior Wall Decoration", "Placard", "Fence",
    };

    /// <summary>
    /// Gets whether an item takes one of a home's furnishing slots. Dyes, paintings (they go in a frame) and fixtures
    /// don't (item-limit warning, approved mock-up 2026-12-21).
    /// </summary>
    public bool TakesSlot(uint itemId) => Find(itemId) is { } f && f.Category is not (DyeCategory or FixtureCategory) && !paintingIds.Contains(itemId);

    /// <summary>
    /// Gets the item's housing catalog category (Tables, Partitions, Wall-mounted…). The item's own UI category is
    /// "Furnishing" for almost everything indoors, so it's only the fallback (Renomaly's screenshot, 2026-12-16).
    /// </summary>
    private string CategoryOf(Item item, bool outdoor)
    {
        if (catalogCategory.TryGetValue(item.RowId, out var name) && name.Length > 0)
        {
            return name;
        }

        if (item.ItemUICategory.RowId == PaintingCategory)
        {
            return item.ItemUICategory.Value.Name.ToString();
        }

        return outdoor ? "Outdoor furnishings" : "Indoor furnishings";
    }

    /// <summary>A furnishing, painting or dye. Category is the game's item category, used to group project lists.</summary>
    internal sealed record Furnishing(uint ItemId, string Name, uint Icon, bool Outdoor, bool Marketable, string Category);
}
