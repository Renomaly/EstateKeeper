using Dalamud.Game.Text.SeStringHandling.Payloads;
using EstateKeeper.Core.Housing;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Opens the game's own map of a residential district with a flag on a plot, the same way a map link in chat does.
/// Plot positions come from the game's HousingMapMarkerInfo sheet (one row per district, one subrow per plot).
/// </summary>
internal static class PlotMap
{
    private static readonly Dictionary<(ResidentialDistrict, int), (uint Territory, uint Map, float X, float Z)> Cache = [];

    /// <summary>The district's territory, as PaissaDB also numbers them.</summary>
    private static uint TerritoryOf(ResidentialDistrict district) => district switch
    {
        ResidentialDistrict.Mist => 339,
        ResidentialDistrict.LavenderBeds => 340,
        ResidentialDistrict.Goblet => 341,
        ResidentialDistrict.Shirogane => 641,
        _ => 979,
    };

    /// <summary>Says whether the game data has a map position for this plot.</summary>
    public static bool Has(ResidentialDistrict district, int plot) => Find(district, plot) is not null;

    /// <summary>Opens the map with a flag on the plot. Returns false when the plot's position isn't known.</summary>
    public static bool Open(ResidentialDistrict district, int plot)
    {
        if (Find(district, plot) is not { } spot)
        {
            return false;
        }

        try
        {
            var link = new MapLinkPayload(spot.Territory, spot.Map, (int)(spot.X * 1000), (int)(spot.Z * 1000));
            return Plugin.GameGui.OpenMapWithMapLink(link);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't open the map for a plot.");
            return false;
        }
    }

    private static (uint Territory, uint Map, float X, float Z)? Find(ResidentialDistrict district, int plot)
    {
        if (plot < 1)
        {
            return null;
        }

        if (Cache.TryGetValue((district, plot), out var known))
        {
            return known;
        }

        try
        {
            var territory = TerritoryOf(district);
            foreach (var row in Plugin.DataManager.GetSubrowExcelSheet<HousingMapMarkerInfo>())
            {
                if (plot - 1 >= row.Count)
                {
                    continue;
                }

                var marker = row[plot - 1];
                if (marker.Map.ValueNullable is not { } map || map.TerritoryType.RowId != territory)
                {
                    continue;
                }

                var found = (territory, map.RowId, marker.X, marker.Z);
                Cache[(district, plot)] = found;
                return found;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't read plot map positions.");
        }

        return null;
    }
}
