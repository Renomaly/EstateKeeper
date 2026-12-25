using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ReMakePlaceFollowUpTests
{
    private const string Layout = """
    {
      "interiorFurniture": [ { "name": "Riviera Bed", "itemId": 6000 } ],
      "interiorFixture": [
        { "level": "", "type": "District", "name": "Mist" },
        { "level": "Ground Floor", "type": "Light", "name": "Wisteria Ceiling Lamp", "itemId": 7001 },
        { "level": "Ground Floor", "type": "Side Door", "name": "Chamber Door" }
      ],
      "exteriorFixture": [ { "level": "", "type": "Window", "name": "Riviera Arched Window", "itemId": 7002 } ]
    }
    """;

    [Fact]
    public void FixturesAreLeftOutUnlessAsked()
    {
        Assert.Equal([6000u], ReMakePlaceLayout.Parse(Layout).Select(i => i.ItemId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FixturesThatAreLeftOutAreKnown(bool exterior)
    {
        // DalamudQA on PR 127, 2026-12-24: an older project's walls and floors were "No longer in the design".
        var left = ReMakePlaceLayout.LeftFixtures(Layout, exterior);

        Assert.NotEmpty(left);
        Assert.All(left, f => Assert.True(f.Fixture));
        Assert.Equal(!exterior, left.Any(f => f.ItemId == 7002));
        Assert.Equal(!exterior, left.Any(f => f.Outdoor));
        Assert.DoesNotContain(left, f => f.Name == "District");
        Assert.DoesNotContain(ReMakePlaceLayout.Parse(Layout, exterior), i => i.ItemId != 0 && left.Any(f => f.ItemId == i.ItemId && f.Outdoor == i.Outdoor));
    }

    [Fact]
    public void OnlyExteriorFixturesComeInWhenAsked()
    {
        var items = ReMakePlaceLayout.Parse(Layout, includeFixtures: true);

        // The room's lamp and chamber door stay out, as designs often list ones they don't need (Renomaly, 2026-12-22).
        Assert.Equal([6000u, 7002u], items.Select(i => i.ItemId).Order());
        Assert.False(items.Single(i => i.ItemId == 6000).Fixture);
        var window = items.Single(i => i.ItemId == 7002);
        Assert.True(window.Fixture);
        Assert.True(window.Outdoor);
    }

    [Fact]
    public void WallsOnPartitionsStayWhenTheRoomsOwnWallIsLeftOut()
    {
        const string json = """
        {
          "interiorFurniture": [
            { "name": "Highland Partition", "itemId": 6000, "properties": { "material": { "name": "Masonwork Interior Wall", "itemId": 8831 } } },
            { "name": "Highland Partition", "itemId": 6000, "properties": { "material": { "name": "Masonwork Interior Wall", "itemId": 8831 } } }
          ],
          "interiorFixture": [ { "level": "Basement", "type": "Wall", "name": "Masonwork Interior Wall", "itemId": 8831 } ]
        }
        """;

        Assert.Equal(2, ReMakePlaceLayout.Parse(json, includeFixtures: true).Single(i => i.ItemId == 8831).Count);
    }

    [Theory]
    [InlineData(EstateKind.Apartment, null, 150, 0)]
    [InlineData(EstateKind.PrivateChamber, null, 150, 0)]
    [InlineData(EstateKind.PersonalHouse, PlotSize.Small, 300, 40)]
    [InlineData(EstateKind.PersonalHouse, PlotSize.Medium, 450, 60)]
    [InlineData(EstateKind.FreeCompanyHouse, PlotSize.Large, 600, 80)]
    public void LimitsFollowTheHome(EstateKind kind, PlotSize? size, int indoor, int outdoor)
    {
        Assert.Equal(new PlacementLimit(indoor, outdoor), PlacementLimits.For(kind, size));
    }

    [Fact]
    public void WarnsOnlyWhenOver()
    {
        Assert.Empty(PlacementLimits.Warnings(EstateKind.Apartment, null, 150, 0));
        Assert.Empty(PlacementLimits.Warnings(EstateKind.PersonalHouse, null, 999, 99));
        Assert.Equal(
            ["This design places 412 indoor furnishings, but an apartment holds 150.", "This design places 3 yard furnishings, but an apartment has no yard."],
            PlacementLimits.Warnings(EstateKind.Apartment, null, 412, 3));
        Assert.Equal(
            ["This design places 45 yard furnishings, but a Small house's yard holds 40."],
            PlacementLimits.Warnings(EstateKind.PersonalHouse, PlotSize.Small, 250, 45));
    }

    [Fact]
    public void ItemsNothingSellsAreCountedApartFromUnpriced()
    {
        static ItemAvailability Missing(uint id) => new(id, 1, new Dictionary<OwnershipState, int>(), 0, 0, []);
        var b = ProjectBreakdown.Of(
        [
            (new AcquisitionLine(1, "Tree", Missing(1), [], new Unresolved(1, UnresolvedReason.NoSource)), false),
            (new AcquisitionLine(2, "Bench", Missing(2), [], new Unresolved(1, UnresolvedReason.Unpriced)), false),
        ]);

        Assert.Equal(1, b.NotSold);
        Assert.Equal(1, b.Unpriced);
    }

    [Fact]
    public void ASourceTurnedOffIsNeitherNotSoldNorUnpriced()
    {
        static ItemAvailability Missing(uint id) => new(id, 1, new Dictionary<OwnershipState, int>(), 0, 0, []);
        var b = ProjectBreakdown.Of([(new AcquisitionLine(3, "Lamp", Missing(3), [], new Unresolved(1, UnresolvedReason.SourceOff)), false)]);

        Assert.Equal(0, b.NotSold);
        Assert.Equal(0, b.Unpriced);
    }
}
