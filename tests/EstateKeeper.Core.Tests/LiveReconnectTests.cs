using EstateKeeper.Core.Live;
using Xunit;

namespace EstateKeeper.Core.Tests;

// What PaissaDB's maintainer agreed to (2027-01-02): one reconnect after the daily close, one reload of each watched world
// after a reconnect, no polling, and 429 waits respected.
public class LiveReconnectTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Closed = Start.AddHours(24);

    private static LiveReconnect UpSince(DateTimeOffset at)
    {
        var reconnect = new LiveReconnect();
        reconnect.Connected(at);
        return reconnect;
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(0.5, 25)]
    [InlineData(1, 45)]
    public void The_daily_close_gets_one_reconnect_after_a_random_delay(double random, int seconds) =>
        Assert.Equal(Closed.AddSeconds(seconds), UpSince(Start).Ended(Closed, true, null, random));

    [Fact]
    public void The_longest_delay_ends_before_live_data_counts_as_paused() => Assert.True(LiveReconnect.DailyDelayMax < LivePause.Grace);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void If_that_one_fails_it_stops(bool closedCleanly)
    {
        var reconnect = UpSince(Start);
        reconnect.Ended(Closed, true, null, 0);

        Assert.Null(reconnect.Ended(Closed.AddSeconds(6), closedCleanly, null, 0));
    }

    [Fact]
    public void The_next_daily_close_gets_its_own()
    {
        var reconnect = UpSince(Start);
        reconnect.Ended(Closed, true, null, 0);
        reconnect.Connected(Closed.AddSeconds(6));

        Assert.NotNull(reconnect.Ended(Closed.AddSeconds(6).AddHours(24), true, null, 0));
    }

    [Fact]
    public void A_clean_close_before_a_day_is_over_stops() => Assert.Null(UpSince(Start).Ended(Start.AddHours(3), true, null, 0));

    [Fact]
    public void A_clean_close_without_a_connection_stops() => Assert.Null(new LiveReconnect().Ended(Start, true, null, 0));

    [Fact]
    public void A_lost_connection_gets_five_quick_tries()
    {
        var reconnect = UpSince(Start);
        for (var i = 1; i <= LiveReconnect.MaxTries; i++)
        {
            Assert.Equal(Start.AddSeconds(i), reconnect.Ended(Start, false, null, 0));
        }

        Assert.Null(reconnect.Ended(Start, false, null, 0));
    }

    [Fact]
    public void A_rate_limit_is_waited_out()
    {
        var ends = Closed.AddMinutes(5);
        Assert.Equal(ends, UpSince(Start).Ended(Closed, true, ends, 0));
        Assert.Equal(ends, UpSince(Start).Ended(Closed, false, ends, 0));

        // The one reconnect was refused with a 429: it's put off, and still the only one.
        var reconnect = UpSince(Start);
        reconnect.Ended(Closed, true, null, 0);
        Assert.Equal(ends, reconnect.Ended(Closed.AddSeconds(6), false, ends, 0));
        Assert.Null(reconnect.Ended(ends.AddSeconds(1), false, null, 0));
    }

    [Fact]
    public void Each_world_is_loaded_once_more_after_a_reconnect()
    {
        var reconnect = UpSince(Start);
        Assert.False(reconnect.ReloadDue("Adamantoise", Start, Closed));

        reconnect.OweReload(["Adamantoise", "Cactuar"], asked: false);
        Assert.True(reconnect.ReloadDue("Adamantoise", Start, Closed));
        Assert.False(reconnect.ReloadDue("Jenova", Start, Closed));

        reconnect.Loading("Adamantoise");
        Assert.False(reconnect.ReloadDue("Adamantoise", Closed, Closed.AddDays(1)));
        Assert.True(reconnect.ReloadDue("Cactuar", Start, Closed));
    }

    [Fact]
    public void A_connection_that_keeps_dropping_does_not_load_at_every_drop()
    {
        var reconnect = new LiveReconnect();
        var loadedAt = Start;
        var loads = 0;
        for (var at = Start; at < Start.AddHours(2); at = at.AddMinutes(3))
        {
            reconnect.Connected(at);
            reconnect.OweReload(["Adamantoise"], asked: false);
            if (reconnect.ReloadDue("Adamantoise", loadedAt, at))
            {
                reconnect.Loading("Adamantoise");
                loadedAt = at;
                loads++;
            }
        }

        Assert.Equal(3, loads);
    }

    [Fact]
    public void A_reconnect_the_player_asks_for_loads_at_once()
    {
        var reconnect = new LiveReconnect();
        reconnect.OweReload(["Adamantoise"], asked: true);
        reconnect.OweReload(["Adamantoise"], asked: false);

        Assert.True(reconnect.ReloadDue("Adamantoise", Start, Start.AddSeconds(10)));
    }
}
