using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Tests;

public class UiHelpersTests
{
    private static readonly LotteryClock Clock = new();

    private static DateTimeOffset Utc(int y, int mo, int d, int h = 0, int mi = 0) => new(y, mo, d, h, mi, 0, TimeSpan.Zero);

    [Fact]
    public void Upcoming_events_alternate_and_start_after_now()
    {
        var events = Clock.UpcomingEvents(Utc(2026, 12, 9), 4);

        Assert.Equal(
            [
                new LotteryEvent(LotteryEventKind.EntryCloses, Utc(2026, 12, 12, 14, 59)),
                new LotteryEvent(LotteryEventKind.ResultsClose, Utc(2026, 12, 16, 14, 59)),
                new LotteryEvent(LotteryEventKind.EntryCloses, Utc(2026, 12, 21, 14, 59)),
                new LotteryEvent(LotteryEventKind.ResultsClose, Utc(2026, 12, 25, 14, 59)),
            ],
            events);
    }

    [Fact]
    public void Upcoming_events_during_results_start_with_results_close()
    {
        var events = Clock.UpcomingEvents(Utc(2026, 12, 14), 2);

        Assert.Equal(LotteryEventKind.ResultsClose, events[0].Kind);
        Assert.Equal(LotteryEventKind.EntryCloses, events[1].Kind);
    }

    [Fact]
    public void Event_exactly_at_now_is_not_upcoming()
    {
        var events = Clock.UpcomingEvents(Utc(2026, 12, 12, 14, 59), 1);

        Assert.Equal(Utc(2026, 12, 16, 14, 59), Assert.Single(events).At);
    }

    [Fact]
    public void Progress_runs_from_zero_to_one_through_a_phase()
    {
        Assert.Equal(0f, Clock.StateAt(Utc(2026, 12, 7, 14, 59)).Progress);
        Assert.Equal(0.5f, Clock.StateAt(Utc(2026, 12, 10, 2, 59)).Progress, 3);
        Assert.Equal(0.5f, Clock.StateAt(Utc(2026, 12, 14, 14, 59)).Progress, 3);
    }

    [Theory]
    [InlineData(4 * 1440 + 12 * 60 + 3, 0, "4d 12h 03m")]
    [InlineData(12 * 60 + 3, 0, "12h 03m")]
    [InlineData(3, 12, "3m 12s")]
    [InlineData(-1, 0, "0m 00s")]
    public void Countdown_is_formatted(int minutes, int seconds, string expected)
    {
        Assert.Equal(expected, AlertMessages.Countdown(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(5, "5m ago")]
    [InlineData(185, "3h ago")]
    [InlineData(1440, "24h ago")]
    [InlineData(2 * 1440 + 30, "2d ago")]
    public void Ago_is_formatted(int minutes, string expected)
    {
        Assert.Equal(expected, AlertMessages.Ago(TimeSpan.FromMinutes(minutes)));
    }
}
