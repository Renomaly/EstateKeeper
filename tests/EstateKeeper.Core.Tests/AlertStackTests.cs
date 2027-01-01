using EstateKeeper.Core.Notifications;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class AlertStackTests
{
    [Fact]
    public void Three_show_when_they_fit_and_a_fourth_waits() =>
        Assert.Equal(3, Showing([200, 200, 200, 200], 1000, 10));

    [Fact]
    public void One_that_would_leave_the_screen_waits() =>
        Assert.Equal(2, Showing([400, 400, 400], 1044, 15));

    [Fact]
    public void The_space_between_them_counts()
    {
        Assert.Equal(2, Showing([500, 490], 1000, 10));
        Assert.Equal(1, Showing([500, 491], 1000, 10));
    }

    [Fact]
    public void A_small_one_does_not_overtake_one_that_waits() =>
        Assert.Equal(1, Showing([600, 600, 50], 1000, 10));

    [Fact]
    public void The_oldest_shows_even_when_it_is_taller_than_the_screen() =>
        Assert.Equal(1, Showing([1200, 100], 1000, 10));

    [Fact]
    public void One_that_is_not_measured_yet_is_drawn_and_those_behind_it_wait()
    {
        Assert.Equal(1, Showing([null, 100], 1000, 10));
        Assert.Equal(2, Showing([100, null, 100], 1000, 10));
        Assert.Equal(0, Showing([], 1000, 10));
    }

    /// <summary>Caretaker stands in the cards' corner: they go on above him, or under him in a stack from the top.</summary>
    [Fact]
    public void They_go_past_Caretaker()
    {
        Assert.Equal(590, AlertStack.Place(1000, 200, Up, (600, 980), 10));
        Assert.Equal(410, AlertStack.Place(0, 200, Down, (20, 400), 10));
    }

    /// <summary>One that has room before it gets to him stays where it is, wherever he stands.</summary>
    [Theory]
    [InlineData(100, 400)]
    [InlineData(100, 790)]
    public void One_that_does_not_touch_him_stays(float from, float to)
    {
        Assert.Equal(1000, AlertStack.Place(1000, 200, Up, (from, to), 10));
        Assert.Equal(1000, AlertStack.Place(1000, 200, Up, null, 10));
    }

    /// <summary>Beyond him it would leave the screen, so it stays, partly behind him.</summary>
    [Fact]
    public void One_without_room_beyond_him_stays_on_the_screen()
    {
        Assert.Equal(1000, AlertStack.Place(1000, 200, Up, (150, 980), 10));
        Assert.Equal(0, AlertStack.Place(0, 200, Down, (20, 850), 10));
    }

    [Fact]
    public void Those_that_find_no_room_past_him_wait()
    {
        Assert.Equal(3, AlertStack.Showing([(200, (300, 700)), (200, (300, 700)), (50, (300, 700))], Up, 10));
        Assert.Equal(1, AlertStack.Showing([(200, (250, 700)), (300, (250, 700)), (50, (250, 700))], Up, 10));
    }

    private static readonly AlertScreen Up = new(0, 1000, true), Down = new(0, 1000, false);

    private static int Showing(float?[] heights, float room, float gap) =>
        AlertStack.Showing(heights.Select(h => (h, ((float, float)?)null)), new AlertScreen(0, room, true), gap);
}
