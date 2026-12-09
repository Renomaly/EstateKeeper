using EstateKeeper.Core.Money;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>Public worlds grouped by data center, read once from the game's World sheet.</summary>
internal sealed class WorldDirectory
{
    public WorldDirectory()
    {
        Worlds = Plugin.DataManager.GetExcelSheet<World>()
            .Where(w => w.IsPublic)
            .Select(w => new WorldEntry(
                w.RowId,
                w.Name.ToString(),
                w.DataCenter.IsValid ? w.DataCenter.Value.Name.ToString() : string.Empty,
                w.DataCenter.IsValid ? w.DataCenter.Value.Region.RowId : 0u))
            .Where(w => w.Name.Length > 0 && w.DataCenter.Length > 0 && !IsTestWorld(w))
            .OrderBy(w => w.DataCenter, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<WorldEntry> Worlds { get; }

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
