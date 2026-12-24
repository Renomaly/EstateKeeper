using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A layout as a floor plan: which floors it has, and how they fit into a picture.</summary>
public sealed class FloorPlanTests
{
    private static readonly LayoutPlan House = new(LayoutHome.Medium,
    [
        In(1, HouseFloor.Ground, -6, -4), In(1, HouseFloor.Ground, 8, 5), In(2, HouseFloor.Ground, 0, 0),
        In(2, HouseFloor.Upper, 1, 1), In(1, HouseFloor.Basement, 2, 6),
        new LayoutSpot(3, true, null, 30, 30), new LayoutSpot(3, true, null, 34, 38),
    ]);

    [Fact]
    public void The_floors_come_from_the_top_down_and_the_yard_last()
    {
        Assert.Equal([("Upper floor", 1), ("Ground floor", 3), ("Basement", 1), ("Yard", 2)], FloorPlan.Parts(House).Select(p => (p.Name, p.Pieces)));
        Assert.Empty(FloorPlan.Parts(new LayoutPlan(null, [])));
    }

    [Theory]
    [InlineData(null, HouseFloor.Ground)] // Nothing is ready: where the player comes in,
    [InlineData(HouseFloor.Basement, HouseFloor.Basement)] // or where they are.
    [InlineData(null, HouseFloor.Upper, 5u)] // The only ready piece is upstairs.
    [InlineData(HouseFloor.Ground, HouseFloor.Upper, 5u)]
    [InlineData(null, HouseFloor.Ground, 1u, 5u)]
    [InlineData(HouseFloor.Upper, HouseFloor.Upper, 1u, 5u)]
    [InlineData(HouseFloor.Upper, HouseFloor.Ground, 1u)] // Down again, by way of the ground floor.
    [InlineData(HouseFloor.Upper, null, 3u)]
    [InlineData(null, HouseFloor.Ground, 9u)] // Not in the layout.
    public void A_layout_opens_where_something_is_ready_to_place(HouseFloor? stands, HouseFloor? opens, params uint[] ready)
    {
        var house = House with { Spots = [.. House.Spots, In(5, HouseFloor.Upper, 3, 3)] };
        Assert.Equal(opens, FloorPlan.OpensOn(house, ready.ToHashSet(), stands).Floor);
        Assert.Null(FloorPlan.OpensOn(new LayoutPlan(null, [new LayoutSpot(3, true, null, 30, 30)]), ready.ToHashSet(), stands).Floor);
    }

    [Fact]
    public void A_furnishing_is_looked_for_where_most_of_it_goes()
    {
        Assert.Equal(new PlanPart(HouseFloor.Ground, 2), FloorPlan.PartWith(House, 1));
        Assert.Equal(new PlanPart(HouseFloor.Upper, 1), FloorPlan.PartWith(House, 2));
        Assert.Equal(new PlanPart(null, 2), FloorPlan.PartWith(House, 3));
        Assert.Null(FloorPlan.PartWith(House, 4));
    }

    [Fact]
    public void Every_piece_is_in_the_picture_with_north_up()
    {
        var fit = FloorPlan.Fit(House, yard: false, 400, 300);
        foreach (var spot in House.Spots.Where(s => !s.Outdoor))
        {
            var (x, y) = fit.At(spot.X, spot.Y);
            Assert.InRange(x, 10, 390);
            Assert.InRange(y, 10, 290);
        }

        Assert.True(fit.At(0, -5).Y < fit.At(0, 5).Y);
        Assert.True(fit.At(-5, 0).X < fit.At(5, 0).X);

        // The yard has a picture of its own, in the middle of which it is.
        var (left, top) = FloorPlan.Fit(House, yard: true, 400, 300).At(32, 34);
        Assert.Equal((200f, 150f), (MathF.Round(left), MathF.Round(top)));
    }

    [Fact]
    public void One_chair_does_not_fill_the_picture()
    {
        var one = new LayoutPlan(LayoutHome.Small, [In(1, HouseFloor.Ground, 3, 3)]);
        Assert.Equal(20, FloorPlan.Fit(one, yard: false, 240, 300).Yalm);
        Assert.Equal((120f, 150f), FloorPlan.Fit(one, yard: false, 240, 300).At(3, 3));
        Assert.Equal((120f, 150f), FloorPlan.Fit(one, yard: true, 240, 300).At(0, 0));
    }

    [Theory]
    [InlineData(LayoutHome.Small, 0f, HouseFloor.Ground)]
    [InlineData(LayoutHome.Small, -7f, HouseFloor.Basement)]
    [InlineData(LayoutHome.Small, 7.5f, HouseFloor.Ground)]
    [InlineData(LayoutHome.Large, 7f, HouseFloor.Upper)]
    [InlineData(LayoutHome.Apartment, -1f, HouseFloor.Ground)]
    public void The_player_is_on_the_floor_they_stand_on(LayoutHome home, float height, HouseFloor floor) =>
        Assert.Equal(floor, new LayoutPlan(home, []).FloorAt(height));

    private static LayoutSpot In(uint item, HouseFloor floor, float x, float y) => new(item, false, floor, x, y);
}
