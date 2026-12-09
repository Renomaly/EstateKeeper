using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>Public worlds grouped by data center, read once from the game's World sheet.</summary>
internal sealed class WorldDirectory
{
    public WorldDirectory()
    {
        Worlds = Plugin.DataManager.GetExcelSheet<World>()
            .Where(w => w.IsPublic)
            .Select(w => new WorldEntry(w.Name.ToString(), w.DataCenter.IsValid ? w.DataCenter.Value.Name.ToString() : string.Empty))
            .Where(w => w.Name.Length > 0 && w.DataCenter.Length > 0)
            .OrderBy(w => w.DataCenter, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<WorldEntry> Worlds { get; }

    public string DataCenterOf(string world) =>
        Worlds.FirstOrDefault(w => w.Name.Equals(world, StringComparison.OrdinalIgnoreCase))?.DataCenter ?? string.Empty;

    internal sealed record WorldEntry(string Name, string DataCenter);
}
