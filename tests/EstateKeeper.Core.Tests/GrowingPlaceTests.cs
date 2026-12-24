using System.Numerics;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

/// <summary>Where the mini window stands while it gets taller and shorter with what it shows.</summary>
public class GrowingPlaceTests
{
    private const float Wide = 312;
    private static readonly (Vector2 At, Vector2 Size) Screen = (Vector2.Zero, new Vector2(1920, 1080));

    private readonly GrowingPlace place = new();
    private Vector2 at;
    private float tall;

    [Fact]
    public void Its_upper_edge_stays_while_there_is_room_below()
    {
        Leave(1500, 200, 300);
        Assert.Equal(200, Grow(500));
        Assert.Equal(200, Grow(880));
        Assert.Equal(200, Grow(150));
    }

    [Fact]
    public void It_moves_up_when_its_foot_would_leave_the_screen_and_back_down_later()
    {
        Leave(1500, 700, 300);
        Assert.Equal(580, Grow(500));
        Assert.Equal(480, Grow(600));
        Assert.Equal(680, Grow(400));
        Assert.Equal(700, Grow(380));
        Assert.Equal(700, Grow(200));
        Assert.Equal(1500, at.X);
    }

    [Fact]
    public void A_window_the_player_moves_meanwhile_stays_where_they_put_it()
    {
        Leave(1500, 700, 300);
        Assert.Equal(580, Grow(500));

        Leave(1400, 300, 500);
        Assert.Equal(300, Grow(500));
        Assert.Equal(300, Grow(200));
    }

    [Fact]
    public void A_window_moved_only_sideways_keeps_its_way_back_down()
    {
        Leave(1500, 700, 300);
        Assert.Equal(580, Grow(500));
        at.X = 40;
        Assert.Equal(700, Grow(300));
        Assert.Equal(40, at.X);
    }

    [Fact]
    public void A_window_left_partly_off_the_screen_gets_no_further_off_it()
    {
        // 120 of its 300 are below the screen.
        Leave(1500, 900, 300);
        Assert.Equal(900, Grow(300));
        Assert.Equal(900, Grow(200));
        Assert.Equal(700, Grow(500));

        // And with its upper edge above the screen it stays there.
        Leave(1500, -30, 300);
        Assert.Equal(-30, Grow(500));
        Assert.Equal(-30, Grow(200));
    }

    [Fact]
    public void Its_header_never_leaves_the_screen_by_itself()
    {
        Leave(1500, 700, 300);
        Assert.Equal(0, Grow(1400));
        Assert.Equal(700, Grow(300));
    }

    [Fact]
    public void Outside_the_games_window_it_stays_where_it_is()
    {
        Leave(2400, 900, 300);
        Assert.Equal(new Vector2(2400, 900), place.For((at, new Vector2(Wide, tall)), 700, null));
    }

    [Fact]
    public void It_follows_a_game_window_that_gets_smaller_and_larger_again()
    {
        Leave(100, 700, 300);
        Assert.Equal(700, Grow(300));
        var small = (Vector2.Zero, new Vector2(1280, 720));
        at = place.For((at, new Vector2(Wide, tall)), 300, small);
        Assert.Equal(420, at.Y);
        Assert.Equal(700, Grow(300));
    }

    [Fact]
    public void It_goes_on_whole_pixels()
    {
        Leave(1500, 700, 300);
        Assert.Equal(579, Grow(500.4f));
    }

    private void Leave(float x, float y, float high) => (at, tall) = (new Vector2(x, y), high);

    private float Grow(float to)
    {
        at = place.For((at, new Vector2(Wide, tall)), to, Screen);
        tall = to;
        return at.Y;
    }
}
