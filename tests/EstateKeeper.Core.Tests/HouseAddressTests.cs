using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class HouseAddressTests
{
    private static ulong Id(byte unit, int wardIndex, int room, ushort territory, ushort world) =>
        unit | ((ulong)(ushort)(wardIndex | (room << 6)) << 16) | ((ulong)territory << 32) | ((ulong)world << 48);

    [Fact]
    public void DecodesAHouse()
    {
        var address = HouseAddress.Decode(Id(unit: 26, wardIndex: 13, room: 0, territory: 340, world: 73));

        Assert.NotNull(address);
        Assert.Equal(73u, address.WorldId);
        Assert.Equal(ResidentialDistrict.LavenderBeds, address.District);
        Assert.Equal(14, address.Ward);
        Assert.Equal(27, address.Plot);
        Assert.False(address.IsApartment);
    }

    [Fact]
    public void DecodesAnApartment()
    {
        var address = HouseAddress.Decode(Id(unit: 0x81, wardIndex: 2, room: 42, territory: 979, world: 73));

        Assert.NotNull(address);
        Assert.True(address.IsApartment);
        Assert.True(address.ApartmentSubdivision);
        Assert.Equal(ResidentialDistrict.Empyreum, address.District);
        Assert.Equal(3, address.Ward);
        Assert.Equal(42, address.Room);
        Assert.Equal(0, address.Plot);
    }

    [Fact]
    public void DecodesAPrivateChamber()
    {
        var address = HouseAddress.Decode(Id(unit: 4, wardIndex: 0, room: 7, territory: 339, world: 73));

        Assert.NotNull(address);
        Assert.Equal((1, 5, 7), (address.Ward, address.Plot, address.Room));
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(ulong.MaxValue)]
    public void NoHouse(ulong id) => Assert.Null(HouseAddress.Decode(id));

    [Fact]
    public void UnknownTerritoryIsIgnored() =>
        Assert.Null(HouseAddress.Decode(Id(unit: 1, wardIndex: 0, room: 0, territory: 132, world: 73)));
}
