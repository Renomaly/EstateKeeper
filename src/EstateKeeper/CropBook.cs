using EstateKeeper.Core.Gardening;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>The names and pictures of the game's crops, seeds and soils in the player's language, and which crops give which.</summary>
internal sealed class CropBook
{
    private readonly Dictionary<int, (string Name, uint Icon)> known = [];
    private readonly Dictionary<uint, (string Name, uint Icon)> items = [];
    private HashSet<uint>? gathered;

    /// <summary>Gets every seed and soil that crossing them takes: those are remembered in bags and at retainers.</summary>
    public static IReadOnlySet<uint> Supplies { get; } = Crops.All.Where(c => !c.PotOnly).Select(c => c.Seed).Concat(Soils.ForCrossing.Select(s => s.Item)).Append(Soils.Potting).ToHashSet();

    /// <summary>Gets which crops give which when crossed. Empty until there's a list EstateKeeper may use.</summary>
    public CrossTable Crosses { get; private set; } = CrossTable.Empty;

    /// <summary>Gets what the game calls a crop.</summary>
    public string Name(Crop crop) => Of(crop).Name;

    /// <summary>Gets the picture of a crop.</summary>
    public uint Icon(Crop crop) => Of(crop).Icon;

    /// <summary>Gets what the game calls a seed or a soil.</summary>
    public string Name(uint item) => Of(item).Name;

    /// <summary>Gets the picture of a seed or a soil.</summary>
    public uint Icon(uint item) => Of(item).Icon;

    /// <summary>Gets whether botanists or miners gather a seed or a soil.</summary>
    public bool Gathered(uint item)
    {
        gathered ??= [.. Plugin.DataManager.GetExcelSheet<GatheringItem>().Select(g => g.Item.RowId).Where(Supplies.Contains)];
        return gathered.Contains(item);
    }

    private (string Name, uint Icon) Of(Crop crop)
    {
        if (!known.TryGetValue(crop.Id, out var found))
        {
            known[crop.Id] = found = (ItemSources.Name(crop.Item), ItemSources.Icon(crop.Item));
        }

        return found;
    }

    private (string Name, uint Icon) Of(uint item)
    {
        if (!items.TryGetValue(item, out var found))
        {
            items[item] = found = (ItemSources.Name(item), ItemSources.Icon(item));
        }

        return found;
    }
}
