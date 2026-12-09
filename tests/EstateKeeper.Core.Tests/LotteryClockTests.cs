using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Tests;

public class LotteryClockTests
{
    private static readonly LotteryClock Clock = new();

    private static DateTimeOffset Utc(int y, int mo, int d, int h = 0, int mi = 0) => new(y, mo, d, h, mi, 0, TimeSpan.Zero);

    [Fact]
    public void Published_august_2026_schedule_is_reproduced()
    {
        // Source schedule: results Aug 17-21, entry Aug 21-26, results Aug 26-30, all at 7:59 AM PDT (14:59 UTC).
        var cycle = Clock.CycleAt(Utc(2026, 8, 23));

        Assert.Equal(Utc(2026, 8, 21, 14, 59), cycle.EntryStartsAt);
        Assert.Equal(Utc(2026, 8, 26, 14, 59), cycle.ResultsStartAt);
        Assert.Equal(Utc(2026, 8, 30, 14, 59), cycle.EndsAt);
    }

    [Fact]
    public void Published_january_2024_schedule_is_reproduced_backwards()
    {
        // Source schedule: bidding Jan 1-6 2024, results Jan 6-10, closing 9:59 AM EST (14:59 UTC).
        var cycle = Clock.CycleAt(Utc(2024, 1, 3));

        Assert.Equal(Utc(2024, 1, 1, 14, 59), cycle.EntryStartsAt);
        Assert.Equal(Utc(2024, 1, 6, 14, 59), cycle.ResultsStartAt);
        Assert.Equal(Utc(2024, 1, 10, 14, 59), cycle.EndsAt);
    }

    [Fact]
    public void Phase_flips_exactly_at_the_boundary()
    {
        var before = Clock.StateAt(Utc(2026, 8, 26, 14, 58));
        var at = Clock.StateAt(Utc(2026, 8, 26, 14, 59));

        Assert.Equal(LotteryPhase.Entry, before.Phase);
        Assert.Equal(TimeSpan.FromMinutes(1), before.Remaining);
        Assert.Equal(LotteryPhase.Results, at.Phase);
        Assert.Equal(Utc(2026, 8, 30, 14, 59), at.PhaseEndsAt);
    }

    [Fact]
    public void Cycle_end_starts_the_next_entry_period()
    {
        var state = Clock.StateAt(Utc(2026, 8, 30, 14, 59));

        Assert.Equal(LotteryPhase.Entry, state.Phase);
        Assert.Equal(Utc(2026, 8, 30, 14, 59), state.Cycle.EntryStartsAt);
    }

    [Fact]
    public void Cycles_from_are_consecutive()
    {
        var cycles = Clock.CyclesFrom(Utc(2026, 12, 9), 3).ToList();

        Assert.Equal(3, cycles.Count);
        Assert.Equal(Utc(2026, 12, 7, 14, 59), cycles[0].EntryStartsAt);
        Assert.Equal(cycles[0].EndsAt, cycles[1].EntryStartsAt);
        Assert.Equal(cycles[1].EndsAt, cycles[2].EntryStartsAt);
    }

    [Fact]
    public void Observe_keeps_anchor_when_schedule_matches()
    {
        var clock = new LotteryClock();

        Assert.False(clock.Observe(LotteryPhase.Entry, Utc(2026, 12, 12, 14, 59)));
        Assert.False(clock.Observe(LotteryPhase.Results, Utc(2026, 12, 16, 14, 59).AddSeconds(-30)));
        Assert.Equal(LotteryClock.DefaultAnchor, clock.Anchor);
    }

    [Fact]
    public void Observe_shifts_schedule_after_a_delay()
    {
        var clock = new LotteryClock();

        // Say maintenance pushed the results end back by 2 days.
        Assert.True(clock.Observe(LotteryPhase.Results, Utc(2026, 12, 18, 14, 59)));

        var next = clock.StateAt(Utc(2026, 12, 19));
        Assert.Equal(LotteryPhase.Entry, next.Phase);
        Assert.Equal(Utc(2026, 12, 23, 14, 59), next.PhaseEndsAt);
    }

    [Fact]
    public void Custom_rules_are_respected()
    {
        var clock = new LotteryClock(Utc(2026, 1, 1), new LotteryRules(TimeSpan.FromDays(1), TimeSpan.FromDays(2)));
        var cycle = clock.CycleAt(Utc(2026, 1, 7, 12));

        Assert.Equal(Utc(2026, 1, 7), cycle.EntryStartsAt);
        Assert.Equal(Utc(2026, 1, 8), cycle.ResultsStartAt);
        Assert.Equal(Utc(2026, 1, 10), cycle.EndsAt);
    }

    [Fact]
    public void Non_positive_phase_lengths_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new LotteryClock(rules: new LotteryRules(TimeSpan.Zero, TimeSpan.FromDays(4))));
    }
}
