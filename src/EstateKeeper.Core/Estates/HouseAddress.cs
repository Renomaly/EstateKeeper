using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Estates;

/// <summary>A decoded game <c>HouseId</c>. Ward, plot and room are 1-based like the game shows.</summary>
/// <param name="WorldId">The world id.</param>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1 to 30.</param>
/// <param name="Plot">The plot, 1 to 60, or 0 for an apartment.</param>
/// <param name="Room">The room number, or 0 for a house.</param>
/// <param name="IsApartment">Whether it is an apartment.</param>
/// <param name="ApartmentSubdivision">Whether an apartment is in the subdivision building.</param>
public sealed record HouseAddress(uint WorldId, ResidentialDistrict District, int Ward, int Plot, int Room, bool IsApartment, bool ApartmentSubdivision)
{
    /// <summary>The ward territory ids of each district.</summary>
    private static readonly Dictionary<ushort, ResidentialDistrict> Territories = new()
    {
        [339] = ResidentialDistrict.Mist,
        [340] = ResidentialDistrict.LavenderBeds,
        [341] = ResidentialDistrict.Goblet,
        [641] = ResidentialDistrict.Shirogane,
        [979] = ResidentialDistrict.Empyreum,
    };

    /// <summary>
    /// Decodes the game's 64-bit house id: byte 0 is the plot (or apartment flag 0x80 plus division),
    /// bits 0-5 of the ushort at byte 2 the ward index and bits 6-15 the room, then the ward's
    /// territory type id and the world id. Returns null for "no house" values and unknown territories.
    /// </summary>
    public static HouseAddress? Decode(ulong id)
    {
        if (id == 0 || id == ulong.MaxValue)
        {
            return null;
        }

        var unit = (byte)(id & 0xFF);
        var data2 = (ushort)((id >> 16) & 0xFFFF);
        var territory = (ushort)((id >> 32) & 0xFFFF);
        var world = (uint)((id >> 48) & 0xFFFF);
        if (!Territories.TryGetValue(territory, out var district))
        {
            return null;
        }

        var ward = (data2 & 0x3F) + 1;
        var room = data2 >> 6;
        if (room == 0x3FF)
        {
            room = 0; // workshop
        }

        var isApartment = (unit & 0x80) != 0 && (unit & 0x7F) < 2;
        var plot = isApartment ? 0 : (unit & 0x7F) + 1;
        if (ward is < 1 or > HousingInfo.Wards || (!isApartment && plot > HousingInfo.PlotsPerWard))
        {
            return null;
        }

        return new HouseAddress(world, district, ward, plot, room, isApartment, isApartment && (unit & 0x7F) == 1);
    }
}
