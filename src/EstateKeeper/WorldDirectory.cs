using EstateKeeper.Core.Money;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>Public worlds grouped by data center, read once from the game's World sheet.</summary>
internal sealed class WorldDirectory
{
    public WorldDirectory()
    {
        // The World sheet's DataCenter column holds the first data centre of the region (Aether for every North
        // American world, Elemental for Japan, Chaos for Europe); the world's own one is the next column,
        // LogicalDataCenter, which this Lumina version doesn't name yet, so it's read by its column index.
        var centres = Plugin.DataManager.GetExcelSheet<WorldDCGroupType>();
        var raw = Plugin.DataManager.Excel.GetSheet<RawRow>(name: "World");
        Worlds = Plugin.DataManager.GetExcelSheet<World>()
            .Where(w => w.IsPublic)
            .Select(w => (World: w, Centre: LogicalCentre(raw, centres, w.RowId) ?? (w.DataCenter.IsValid ? w.DataCenter.Value : (WorldDCGroupType?)null)))
            .Select(x => new WorldEntry(
                x.World.RowId,
                x.World.Name.ToString(),
                x.Centre is { } c ? c.Name.ToString() : string.Empty,
                x.Centre is { } r ? r.Region.RowId : 0u))
            .Where(w => w.Name.Length > 0 && w.DataCenter.Length > 0 && !IsTestWorld(w))
            .OrderBy(w => w.DataCenter, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<WorldEntry> Worlds { get; }

    private const int LogicalDataCenterColumn = 3;

    private static WorldDCGroupType? LogicalCentre(ExcelSheet<RawRow> raw, ExcelSheet<WorldDCGroupType> centres, uint world)
    {
        try
        {
            if (raw.GetRowOrDefault(world) is not { } row || row.Columns.Count <= LogicalDataCenterColumn)
            {
                return null;
            }

            var id = Convert.ToUInt32(row.ReadColumn(LogicalDataCenterColumn), System.Globalization.CultureInfo.InvariantCulture);
            return id != 0 && centres.GetRowOrDefault(id) is { } centre && centre.Name.ToString().Length > 0 ? centre : null;
        }
        catch (Exception ex) when (ex is InvalidCastException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    // The game marks its cloud test data centre ("NA Cloud DC (Beta)", worlds Cloudtest01/02) as public,
    // but it has no housing or market board to speak of, so it stays out of every list.
    private static bool IsTestWorld(WorldEntry world) =>
        world.DataCenter.Contains("Cloud", StringComparison.OrdinalIgnoreCase)
        || world.Name.StartsWith("Cloudtest", StringComparison.OrdinalIgnoreCase);

    public string DataCenterOf(string world) =>
        Worlds.FirstOrDefault(w => w.Name.Equals(world, StringComparison.OrdinalIgnoreCase))?.DataCenter ?? string.Empty;

    /// <summary>Gets the game's world id (also PaissaDB's), or null if the name is unknown.</summary>
    public string? NameOf(uint id) => Worlds.FirstOrDefault(w => w.Id == id)?.Name;

    public uint? IdOf(string world) =>
        Worlds.FirstOrDefault(w => w.Name.Equals(world, StringComparison.OrdinalIgnoreCase))?.Id;

    /// <summary>Gets Universalis' name for the world's region, such as "North-America", or null if unknown.</summary>
    public string? RegionOf(string world) =>
        Worlds.FirstOrDefault(w => w.Name.Equals(world, StringComparison.OrdinalIgnoreCase)) is { } entry
            ? UniversalisPrices.RegionName(entry.DataCenter, entry.Region)
            : null;

    internal sealed record WorldEntry(uint Id, string Name, string DataCenter, uint Region);
}
