using Dalamud.Game.Text.SeStringHandling.Payloads;
using EstateKeeper.Core.Housing;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Opens the game's own map of a residential district with a flag on a plot, the same way a map link in chat does.
/// Plot positions come from the game's HousingMapMarkerInfo sheet (one row per district, one subrow per plot).
/// </summary>
internal static unsafe class PlotMap
{
    private const string MapWindow = "AreaMap";

    /// <summary>The plot whose flag EstateKeeper last put on the map.</summary>
    private static (ResidentialDistrict District, int Plot)? shownPlot;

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

    /// <summary>Gets where the game's map shows a plot, on the ground plane (x, z), or null when that isn't known.</summary>
    public static System.Numerics.Vector2? PlaceOf(ResidentialDistrict district, int plot) => Find(district, plot) is { } spot ? new(spot.X, spot.Z) : null;

    /// <summary>Says whether the game's map is open showing this plot's flag (as far as EstateKeeper put it there).</summary>
    public static bool IsShowing(ResidentialDistrict district, int plot) => shownPlot == (district, plot) && MapOpen();

    /// <summary>
    /// The Map button (Renomaly, 2026-12-11): opens the map on the plot, or closes it when it's already open on that plot.
    /// With the map open on another plot, it moves the flag to this one.
    /// </summary>
    public static void Toggle(ResidentialDistrict district, int plot)
    {
        if (IsShowing(district, plot))
        {
            Close();
            return;
        }

        Open(district, plot);
    }

    private static bool MapOpen()
    {
        var addon = Plugin.GameGui.GetAddonByName(MapWindow);
        return addon.Address != nint.Zero && ((AtkUnitBase*)addon.Address)->IsVisible;
    }

    private static void Close()
    {
        var addon = Plugin.GameGui.GetAddonByName(MapWindow);
        if (addon.Address != nint.Zero)
        {
            ((AtkUnitBase*)addon.Address)->Close(true);
        }

        shownPlot = null;
    }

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
            var opened = Plugin.GameGui.OpenMapWithMapLink(link);
            shownPlot = opened ? (district, plot) : null;
            return opened;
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
