using EstateKeeper.Core.Gardening;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>The names and pictures of the game's crops, seeds and soils in the player's language, and which crops give which.</summary>
internal sealed class CropBook
{
    private readonly Dictionary<int, (string Name, uint Icon)> known = [];
    private readonly Dictionary<uint, (string Name, uint Icon)> items = [];
    private readonly Dictionary<int, string> many = [];
    private readonly Dictionary<int, string> one = [];
    private HashSet<uint>? gathered;
    private Dictionary<uint, string>? areas;
    private Dictionary<uint, IReadOnlyList<GatherTime>>? times;
    private CropNames? names;

    /// <summary>Gets every seed and soil that growing in a garden patch takes, and Fish Meal: plans know their prices.</summary>
    public static IReadOnlySet<uint> Supplies { get; } = Crops.All.Where(c => !c.PotOnly).Select(c => c.Seed).Concat(Soils.ForCrossing.Select(s => s.Item)).Concat(Soils.ForCrops).Append(Soils.Potting).Append(TendPlan.Fertilizer).ToHashSet();

    /// <summary>Gets all of those and the seeds of flowers: they're remembered in bags and at retainers.</summary>
    public static IReadOnlySet<uint> Everything { get; } = Crops.All.Select(c => c.Seed).Concat(Supplies).ToHashSet();

    /// <summary>Gets which crops give which when crossed.</summary>
    public CrossTable Crosses { get; private set; } = CrossTable.Known;

    /// <summary>Gets what the game calls its crops: one of them, more of them, and their seeds.</summary>
    public CropNames Names => names ??= new(Name, Many, c => Name(c.Seed)) { Single = Single };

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
        gathered ??= [.. Plugin.DataManager.GetExcelSheet<GatheringItem>().Select(g => g.Item.RowId).Where(Everything.Contains)];
        return gathered.Contains(item);
    }

    /// <summary>Gets the area a seed or a soil is gathered in, such as "North Shroud", or null when the game's tables don't say.</summary>
    public string? GatheredAt(uint item)
    {
        ReadPlaces();
        return areas!.GetValueOrDefault(item);
    }

    /// <summary>Gets when the spots of a seed or a soil are there, or none when they always are.</summary>
    public IReadOnlyList<GatherTime> AppearsAt(uint item)
    {
        ReadPlaces();
        return times!.GetValueOrDefault(item) ?? [];
    }

    private void ReadPlaces()
    {
        if (areas is null)
        {
            (areas, times) = ([], []);
            var points = Plugin.DataManager.GetSubrowExcelSheet<GatheringItemPoint>();
            foreach (var row in Plugin.DataManager.GetExcelSheet<GatheringItem>().Where(g => Everything.Contains(g.Item.RowId)))
            {
                var area = points.TryGetRow(row.RowId, out var at)
                    ? at.Select(p => p.GatheringPoint.ValueNullable?.TerritoryType.ValueNullable?.PlaceName.ValueNullable?.Name.ToString()).FirstOrDefault(n => n is { Length: > 0 })
                    : null;
                if (area is not null)
                {
                    areas.TryAdd(row.Item.RowId, area);
                }

                if (area is not null && at.Select(p => Plugin.DataManager.GetExcelSheet<GatheringPointTransient>().GetRowOrDefault(p.GatheringPoint.RowId)?.GatheringRarePopTimeTable.ValueNullable).FirstOrDefault(t => t is not null) is { RowId: > 0 } table)
                {
                    times!.TryAdd(row.Item.RowId, GatherTime.Of(table.StartTime, table.Duration));
                }
            }
        }
    }

    // The game writes them in small letters in the middle of a sentence. In a title they look like the name itself.
    private string Many(Crop crop)
    {
        if (!many.TryGetValue(crop.Id, out var found))
        {
            var says = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(crop.Item)?.Plural.ToString() ?? string.Empty;
            many[crop.Id] = found = CropNames.Titled(says, Name(crop));
        }

        return found;
    }

    private string Single(Crop crop)
    {
        if (!one.TryGetValue(crop.Id, out var found))
        {
            var says = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(crop.Item)?.Singular.ToString() ?? string.Empty;
            one[crop.Id] = found = CropNames.Titled(says, Name(crop));
        }

        return found;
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
