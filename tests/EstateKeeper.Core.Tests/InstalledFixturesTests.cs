using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class InstalledFixturesTests
{
    // Real rows from the game's sheets.
    private const uint MasonworkWall = 8831;
    private const uint DarkWoodFlooring = 51249;
    private const uint RoughStoneFlooring = 28961;
    private const uint ForgeWalls = 33245;
    private const uint SquareLamp = 51250;
    private const uint Chandelier = 28962;
    private const uint SomeRoof = 1;

    private static readonly InstalledFixtures Fixtures = new(
        [(MasonworkWall, 66070), (DarkWoodFlooring, 65595), (RoughStoneFlooring, 65579), (ForgeWalls, 327723), (SquareLamp, 65852), (Chandelier, 65834), (SomeRoof, 1025)],
        [new ExteriorSet(327680, 0, 0), new ExteriorSet(327723, 1127, 3678)]);

    [Fact]
    public void Rooms_count_each_floor()
    {
        var found = Fixtures.Inside([66070, 65595, 65852, 0, 0, 0, 66070, 65579, 65834]);

        Assert.Equal(
            new Dictionary<uint, int> { [MasonworkWall] = 2, [DarkWoodFlooring] = 1, [SquareLamp] = 1, [RoughStoneFlooring] = 1, [Chandelier] = 1 },
            found);
    }

    [Fact]
    public void Rooms_accept_the_number_without_its_base() =>
        Assert.Equal(1, Fixtures.Inside([534])![MasonworkWall]);

    [Fact]
    public void Nothing_loaded_is_not_an_empty_home()
    {
        Assert.Null(Fixtures.Inside([0, -1, 0]));
        Assert.Null(Fixtures.Outside([0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Empty(Fixtures.Inside([65537])!);
    }

    [Fact]
    public void A_whole_exterior_counts_as_its_one_item() =>
        Assert.Equal(new Dictionary<uint, int> { [ForgeWalls] = 1 }, Fixtures.Outside([1127, 3678, 2595, 547, 1571, 4131, 2083, 3107]));

    [Fact]
    public void Separate_exterior_parts_count_on_their_own()
    {
        Assert.Equal(new Dictionary<uint, int> { [SomeRoof] = 1 }, Fixtures.Outside([1025, 3678, 0, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void Installed_fixtures_and_walls_on_partitions_add_up_for_the_project()
    {
        var house = Guid.NewGuid();
        List<FurnishingStock> stocks =
        [
            new() { Key = $"estate:{house}:placed", Place = StockPlace.PlacedIndoors, EstateId = house, Items = new() { [MasonworkWall] = 14 } },
            new() { Key = $"estate:{house}:fixtures", Place = StockPlace.PlacedIndoors, EstateId = house, Items = Fixtures.Inside([66070, 66070])! },
        ];

        Assert.Equal(0, Availability.For(MasonworkWall, 16, stocks, 1, Guid.NewGuid(), house, [], new AvailabilityOptions()).Missing);
        Assert.Equal(16, Availability.For(MasonworkWall, 16, stocks, 1, Guid.NewGuid(), Guid.NewGuid(), [], new AvailabilityOptions()).Missing);
    }
}
