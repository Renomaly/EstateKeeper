using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class InstalledFixturesTests
{
    // Small Forge's Walls and its parts are real rows from the game's sheets.
    private const uint ForgeWalls = 33245;
    private const uint SomeRoof = 1;

    private static readonly InstalledFixtures Fixtures = new(
        [(ForgeWalls, 327723), (SomeRoof, 1025)],
        [new ExteriorSet(327680, 0, 0), new ExteriorSet(327723, 1127, 3678)]);

    [Fact]
    public void Nothing_loaded_is_not_a_bare_house()
    {
        Assert.Null(Fixtures.Outside([0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Empty(Fixtures.Outside([1026, 3678, 0, 0, 0, 0, 0, 0])!);
    }

    [Fact]
    public void A_whole_exterior_counts_as_its_one_item() =>
        Assert.Equal(new Dictionary<uint, int> { [ForgeWalls] = 1 }, Fixtures.Outside([1127, 3678, 2595, 547, 1571, 4131, 2083, 3107]));

    [Fact]
    public void Separate_exterior_parts_count_on_their_own() =>
        Assert.Equal(new Dictionary<uint, int> { [SomeRoof] = 1 }, Fixtures.Outside([1025, 3678, 0, 0, 0, 0, 0, 0]));

    [Fact]
    public void An_installed_exterior_counts_only_for_a_project_at_that_house()
    {
        var house = Guid.NewGuid();
        List<FurnishingStock> stocks =
        [
            new() { Key = $"estate:{house}:exterior", Place = StockPlace.PlacedOutdoors, EstateId = house, Items = Fixtures.Outside([1127, 3678, 0, 0, 0, 0, 0, 0])! },
        ];

        Assert.Equal(0, Availability.For(ForgeWalls, 1, stocks, 1, Guid.NewGuid(), house, [], new AvailabilityOptions()).Missing);
        Assert.Equal(1, Availability.For(ForgeWalls, 1, stocks, 1, Guid.NewGuid(), Guid.NewGuid(), [], new AvailabilityOptions()).Missing);
    }
}
