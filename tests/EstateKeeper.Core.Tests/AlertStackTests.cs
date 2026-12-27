using EstateKeeper.Core.Notifications;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class AlertStackTests
{
    [Fact]
    public void Three_show_when_they_fit_and_a_fourth_waits() =>
        Assert.Equal(3, AlertStack.Showing([200, 200, 200, 200], 1000, 10));

    [Fact]
    public void One_that_would_leave_the_screen_waits() =>
        Assert.Equal(2, AlertStack.Showing([400, 400, 400], 1044, 15));

    [Fact]
    public void The_space_between_them_counts()
    {
        Assert.Equal(2, AlertStack.Showing([500, 490], 1000, 10));
        Assert.Equal(1, AlertStack.Showing([500, 491], 1000, 10));
    }

    [Fact]
    public void A_small_one_does_not_overtake_one_that_waits() =>
        Assert.Equal(1, AlertStack.Showing([600, 600, 50], 1000, 10));

    [Fact]
    public void The_oldest_shows_even_when_it_is_taller_than_the_screen() =>
        Assert.Equal(1, AlertStack.Showing([1200, 100], 1000, 10));

    [Fact]
    public void One_that_is_not_measured_yet_is_drawn_and_those_behind_it_wait()
    {
        Assert.Equal(1, AlertStack.Showing([null, 100], 1000, 10));
        Assert.Equal(2, AlertStack.Showing([100, null, 100], 1000, 10));
        Assert.Equal(0, AlertStack.Showing([], 1000, 10));
    }
}
