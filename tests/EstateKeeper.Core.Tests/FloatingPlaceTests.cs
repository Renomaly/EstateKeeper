using System.Numerics;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

public class FloatingPlaceTests
{
    private static readonly Vector2 Min = new(100, 50), Max = new(2020, 1130), Size = new(40), BadgeSize = new(30, 19);

    private static FloatingPlace At(float x, float y, float over = 8) => FloatingPlace.Of(new(x, y), Size, over, Min, Max);

    [Theory]
    [InlineData(8)]
    [InlineData(0)]
    public void The_button_touches_every_edge(float over)
    {
        Assert.Equal(Min, At(-500, -500, over).Button);
        Assert.Equal(Max - Size, At(9000, 9000, over).Button);
        Assert.Equal(new Vector2(1980, 50), At(9000, -500, over).Button);
    }

    [Fact]
    public void Away_from_the_edges_the_number_sticks_out()
    {
        var place = At(500, 500);
        Assert.Equal((new Vector2(500, 492), new Vector2(548, 540)), (place.From, place.To));
        Assert.Equal(new Vector2(518, 493), place.Badge(new(518, 493), BadgeSize));
    }

    [Fact]
    public void In_the_upper_right_corner_the_number_stays_on_screen()
    {
        var place = At(9000, -500);
        Assert.Equal((new Vector2(1980, 50), new Vector2(2020, 90)), (place.From, place.To));
        Assert.Equal(new Vector2(1990, 50), place.Badge(new(1998, 43), BadgeSize));
    }

    [Fact]
    public void A_few_pixels_from_the_edge_the_number_moves_only_as_far_as_it_must()
    {
        var place = At(1977, 53);
        Assert.Equal(new Vector2(1977, 53), place.Button);
        Assert.Equal(new Vector2(1990, 50), place.Badge(new(1995, 46), BadgeSize));
    }
}
