using EstateKeeper.Core.Live;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LivePauseTests
{
    private static readonly DateTimeOffset Lost = new(2026, 12, 23, 14, 14, 0, TimeSpan.FromHours(11));

    private static LivePause Paused()
    {
        var pause = new LivePause();
        pause.Lost(Lost);
        pause.Stopped();
        return pause;
    }

    [Fact]
    public void Never_lost_says_nothing() => Assert.Null(new LivePause().Since(Lost));

    [Theory]
    [InlineData(5, false)]
    [InlineData(59, false)]
    [InlineData(60, true)]
    public void A_short_reconnect_says_nothing(int seconds, bool paused)
    {
        var pause = new LivePause();
        pause.Lost(Lost);

        Assert.Equal(paused ? Lost : null, pause.Since(Lost.AddSeconds(seconds)));
    }

    [Fact]
    public void Once_reconnecting_stops_it_is_paused_straight_away() => Assert.Equal(Lost, Paused().Since(Lost));

    // DalamudQA on PR 93: Reconnect within a minute of the loss hid the line while still disconnected.
    [Fact]
    public void Trying_again_keeps_saying_so_until_connected()
    {
        var pause = Paused();
        pause.Lost(Lost.AddSeconds(20));

        Assert.Equal(Lost, pause.Since(Lost.AddSeconds(20)));

        pause.Connected();
        Assert.Null(pause.Since(Lost.AddSeconds(25)));
        Assert.Null(pause.Since(Lost.AddHours(1)));
    }

    [Fact]
    public void A_later_loss_starts_afresh()
    {
        var pause = Paused();
        pause.Connected();
        pause.Lost(Lost.AddHours(1));

        Assert.Null(pause.Since(Lost.AddHours(1).AddSeconds(30)));
        Assert.Equal(Lost.AddHours(1), pause.Since(Lost.AddHours(1).AddMinutes(1)));
    }

    [Fact]
    public void Reconnecting_as_the_window_opens_says_nothing_unless_it_takes_long()
    {
        var pause = Paused();
        pause.Opened(Lost.AddMinutes(10));

        Assert.Null(pause.Since(Lost.AddMinutes(10).AddSeconds(9)));
        Assert.Equal(Lost, pause.Since(Lost.AddMinutes(10).AddSeconds(10)));
    }

    [Fact]
    public void Text_gives_the_date_only_when_it_was_another_day()
    {
        Assert.Equal("Live data paused since 2:14 PM", LivePause.Text(Lost, Lost.AddHours(3)));
        Assert.Equal("Live data paused since 23 Dec, 2:14 PM", LivePause.Text(Lost, Lost.AddHours(12)));
    }
}
