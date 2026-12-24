using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LayoutPlanTests
{
    // A frame on the wall with a painting in it, a table with a lamp on it, a bed in the basement and one upstairs.
    private static string Layout(string size, float scale) => $$"""
        {
          "houseSize": "{{size}}",
          "interiorScale": {{scale}},
          "exteriorScale": {{scale}},
          "interiorFurniture": [
            { "itemId": 1, "transform": { "location": [ {{2 * scale}}, {{-3 * scale}}, {{1.5f * scale}} ] }, "properties": { "material": { "name": "Painting", "itemId": 2 } } },
            { "itemId": 3, "transform": { "location": [ {{4 * scale}}, 0, 0 ] }, "attachments": [ { "itemId": 4, "transform": { "location": [ {{4 * scale}}, 0, {{1 * scale}} ] } } ] },
            { "itemId": 5, "transform": { "location": [ 0, 0, {{-7 * scale}} ] } },
            { "itemId": 5, "transform": { "location": [ 0, 0, {{7 * scale}} ] } },
            { "itemId": 6 }
          ],
          "exteriorFurniture": [ { "itemId": 7, "transform": { "location": [ {{-6 * scale}}, {{5 * scale}}, 0 ] } } ]
        }
        """;

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void APlanSaysWhereEveryPieceGoesInYalms(float scale)
    {
        var plan = ReMakePlaceLayout.Plan(Layout("Medium", scale));

        Assert.Equal(LayoutHome.Medium, plan.Home);
        Assert.Equal(
            [
                new LayoutSpot(1, false, HouseFloor.Ground, 2, -3),
                new LayoutSpot(2, false, HouseFloor.Ground, 2, -3), // The painting is where its frame is.
                new LayoutSpot(3, false, HouseFloor.Ground, 4, 0),
                new LayoutSpot(4, false, HouseFloor.Ground, 4, 0),
                new LayoutSpot(5, false, HouseFloor.Basement, 0, 0),
                new LayoutSpot(5, false, HouseFloor.Upper, 0, 0),
                new LayoutSpot(7, true, null, -6, 5),
            ],
            plan.Spots);
    }

    [Theory]
    [InlineData("Small", HouseFloor.Ground)]
    [InlineData("Medium", HouseFloor.Upper)]
    [InlineData("Large", HouseFloor.Upper)]
    [InlineData("Apartment", HouseFloor.Ground)]
    public void OnlyMediumAndLargeHousesHaveAnUpperFloor(string size, HouseFloor high) =>
        Assert.Equal(high, ReMakePlaceLayout.Plan(Layout(size, 1)).Spots.Last(s => s.ItemId == 5).Floor);

    [Fact]
    public void AnApartmentHasOneFloor() =>
        Assert.All(ReMakePlaceLayout.Plan(Layout("Apartment", 1), LayoutSide.Interior).Spots, s => Assert.Equal(HouseFloor.Ground, s.Floor));

    [Fact]
    public void FloorsOfAPieceComeFromTheTopDown()
    {
        var plan = ReMakePlaceLayout.Plan(Layout("Large", 1));

        Assert.Equal([(HouseFloor.Upper, 1), (HouseFloor.Basement, 1)], plan.FloorsOf(5)!.Select(f => (f.Floor, f.Count)));
        Assert.Null(plan.FloorsOf(6)); // The file says nothing about where it goes.
        Assert.Null(plan.FloorsOf(7)); // The yard has no floors.
    }

    [Fact]
    public void OneSideOfALayoutIsReadAlone()
    {
        Assert.Equal([7u], ReMakePlaceLayout.Plan(Layout("Small", 1), LayoutSide.Exterior).Spots.Select(s => s.ItemId));
        Assert.DoesNotContain(ReMakePlaceLayout.Plan(Layout("Small", 1), LayoutSide.Interior).Spots, s => s.Outdoor);
    }

    [Fact]
    public void AFileThatSaysLittleStillGivesAPlan()
    {
        var plan = ReMakePlaceLayout.Plan("""{ "interiorFurniture": [ { "itemId": 1, "transform": { "location": [ 1, 2, 3 ] } }, { "itemId": 2, "transform": { "location": [ 1, 2 ] } } ] }""");

        Assert.Null(plan.Home);
        Assert.Equal([new LayoutSpot(1, false, HouseFloor.Ground, 1, 2)], plan.Spots);
        Assert.Throws<FormatException>(() => ReMakePlaceLayout.Plan("not a layout"));
    }

    [Fact]
    public void AProjectRemembersWhatThePlanSaysAboutIt()
    {
        var project = new DecorProject();
        var bed = new WishlistItem { ItemId = 5, ProjectId = project.Id, Quantity = 2 };
        var tree = new WishlistItem { ItemId = 7, ProjectId = project.Id, Quantity = 1 };
        var elsewhere = new WishlistItem { ItemId = 5, Quantity = 1 };
        var plan = ReMakePlaceLayout.Plan(Layout("Large", 1));

        Assert.True(plan.NoteOn(project, [bed, tree, elsewhere]));
        Assert.Equal(LayoutHome.Large, project.MadeFor);
        Assert.Equal([HouseFloor.Upper, HouseFloor.Basement], bed.Floors!.Select(f => f.Floor));
        Assert.Null(tree.Floors);
        Assert.Null(elsewhere.Floors);
        Assert.False(plan.NoteOn(project, [bed, tree, elsewhere])); // Nothing new the second time, so nothing to save.

        // A piece the next version of the file no longer places loses its floors.
        Assert.True(ReMakePlaceLayout.Plan(Layout("Large", 1), LayoutSide.Exterior).NoteOn(project, [bed, tree]));
        Assert.Null(bed.Floors);
    }
}
