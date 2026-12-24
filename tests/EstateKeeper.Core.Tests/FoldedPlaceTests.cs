using System.Numerics;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

/// <summary>Where the bar of a minimised window goes, and where the window opens again.</summary>
public class FoldedPlaceTests
{
    private static readonly Vector2 Whole = new(760, 700);
    private static readonly Vector2 Bar = new(257, 44);
    private static readonly (Vector2 At, Vector2 Size) Screen = (Vector2.Zero, new Vector2(1920, 1080));

    private readonly FoldedPlace place = new();

    [Fact]
    public void The_bar_goes_where_the_header_wants_it_and_the_window_opens_where_it_was()
    {
        var at = new Vector2(300, 200);
        var bar = Fold(at);
        Assert.Equal(new Vector2(803, 200), bar);
        Assert.Equal(at, Open(bar));
        Assert.Equal(bar, Fold(at));
    }

    [Fact]
    public void A_moved_bar_opens_the_window_around_itself()
    {
        Fold(new Vector2(300, 200));
        var opened = Open(new Vector2(1000, 90));
        Assert.Equal(new Vector2(497, 90), opened);
        Assert.Equal(new Vector2(1000, 90), Fold(opened));
    }

    [Theory]
    [InlineData(900, 1036, 397, 380)] // At the foot of the screen.
    [InlineData(1663, 1036, 1160, 380)] // In its lower right corner.
    [InlineData(1800, 300, 1160, 300)] // Partly off its right side.
    [InlineData(10, 300, 0, 300)] // Near its left side, where the window has no room beside the bar.
    [InlineData(-100, -20, 0, 0)]
    public void A_window_opens_on_the_screen_and_the_bar_goes_back_to_where_it_was(float x, float y, float opensX, float opensY)
    {
        Fold(new Vector2(300, 200));
        var bar = new Vector2(x, y);
        var opened = Open(bar);
        Assert.Equal(new Vector2(opensX, opensY), opened);
        Assert.Equal(bar, Fold(opened));
        Assert.Equal(opened, Open(bar));
    }

    [Fact]
    public void The_bar_of_a_window_partly_off_the_screen_is_on_it_and_the_window_goes_back()
    {
        var at = new Vector2(1500, 600);
        var bar = Fold(at);
        Assert.Equal(new Vector2(1920 - 257, 600), bar);
        Assert.Equal(at, Open(bar));
    }

    [Fact]
    public void A_window_that_came_up_minimised_opens_around_its_bar()
    {
        place.Belongs(new Vector2(Whole.X - Bar.X, 0));
        var bar = new Vector2(1000, 90);
        var opened = Open(bar);
        Assert.Equal(new Vector2(497, 90), opened);
        Assert.Equal(bar, Fold(opened));
    }

    [Fact]
    public void A_window_moved_since_it_opened_is_minimised_where_it_is()
    {
        Fold(new Vector2(300, 200));
        Open(new Vector2(900, 1036));

        var moved = new Vector2(400, 100);
        Assert.Equal(new Vector2(903, 100), Fold(moved));
        Assert.Equal(moved, Open(new Vector2(903, 100)));
    }

    [Fact]
    public void A_window_sized_since_it_opened_has_its_bar_in_its_new_corner()
    {
        var at = new Vector2(300, 200);
        Open(Fold(at));

        var wider = new Vector2(1100, 700);
        var bar = place.Fold((at, wider), (at + new Vector2(1100 - 257, 0), Bar), Screen);
        Assert.Equal(new Vector2(1143, 200), bar);
        Assert.Equal(at, place.Open(bar, wider, Screen));
    }

    [Fact]
    public void A_window_that_comes_up_where_its_bar_was_moves_onto_the_screen()
    {
        // After the game was closed with the window minimised: it has never been minimised this time.
        Assert.Equal(new Vector2(1160, 380), Open(new Vector2(1600, 1030)));
        Assert.Equal(new Vector2(100, 60), Open(new Vector2(100, 60)));
    }

    [Fact]
    public void A_window_larger_than_the_screen_opens_at_its_upper_left_corner()
    {
        var large = new Vector2(2000, 1500);
        Assert.Equal(Vector2.Zero, place.Open(new Vector2(900, 700), large, Screen));
    }

    [Fact]
    public void Outside_the_games_window_nothing_is_moved()
    {
        var at = new Vector2(1700, 900);
        var bar = place.Fold((at, Whole), (Corner(at), Bar), null);
        Assert.Equal(Corner(at), bar);

        var elsewhere = new Vector2(2600, 1300);
        Assert.Equal(elsewhere - (Corner(at) - at), place.Open(elsewhere, Whole, null));
    }

    [Fact]
    public void Both_land_on_whole_pixels_so_a_bar_that_stayed_is_known_again()
    {
        var at = new Vector2(300, 200);
        var bar = place.Fold((at, Whole), (new Vector2(802.6f, 211.4f), Bar), Screen);
        Assert.Equal(new Vector2(803, 211), bar);
        Assert.Equal(at, Open(bar));
    }

    private static Vector2 Corner(Vector2 at) => at + new Vector2(Whole.X - Bar.X, 0);

    private Vector2 Fold(Vector2 at) => place.Fold((at, Whole), (Corner(at), Bar), Screen);

    private Vector2 Open(Vector2 bar) => place.Open(bar, Whole, Screen);
}
