using EstateKeeper.Core.Live;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LivePauseTests
{
    private static readonly DateTimeOffset Lost = new(2026, 12, 23, 14, 14, 0, TimeSpan.FromHours(11));

    // Reconnecting has stopped, live data is wanted and nothing is under way: the case the notice is for.
    private static DateTimeOffset? Since(bool wanted = true, bool connected = false, bool lost = true, bool gaveUp = true, int quietSeconds = 0, int seconds = 0) =>
        LivePause.Since(wanted, connected, lost ? Lost : null, gaveUp, Lost.AddSeconds(quietSeconds), Lost.AddSeconds(seconds));

    [Fact]
    public void Once_reconnecting_stops_it_is_paused_straight_away() => Assert.Equal(Lost, Since());

    [Fact]
    public void Says_nothing_when_live_data_is_not_paused()
    {
        Assert.Null(Since(connected: true, seconds: 600));
        Assert.Null(Since(lost: false, seconds: 600));
        Assert.Null(Since(lost: false, gaveUp: false, seconds: 600));
    }

    [Fact]
    public void Says_nothing_when_live_data_is_off_or_no_world_is_watched() => Assert.Null(Since(wanted: false, seconds: 600));

    [Theory]
    [InlineData(5, false)]
    [InlineData(59, false)]
    [InlineData(60, true)]
    public void A_short_reconnect_says_nothing(int seconds, bool paused) =>
        Assert.Equal(paused ? Lost : null, Since(gaveUp: false, seconds: seconds));

    [Fact]
    public void Reconnecting_as_the_window_opens_says_nothing_unless_it_fails()
    {
        Assert.Null(Since(gaveUp: false, quietSeconds: 610, seconds: 600));
        Assert.Equal(Lost, Since(gaveUp: false, quietSeconds: 610, seconds: 610));
    }

    [Fact]
    public void Text_gives_the_date_only_when_it_was_another_day()
    {
        Assert.Equal("Live data paused since 2:14 PM", LivePause.Text(Lost, Lost.AddHours(3)));
        Assert.Equal("Live data paused since 23 Dec, 2:14 PM", LivePause.Text(Lost, Lost.AddHours(12)));
    }
}
