using EstateKeeper.Core.Entries;

namespace EstateKeeper.Core.Tests;

public class EntryRecordTests
{
    private static readonly DateTimeOffset Start = new(2026, 8, 21, 14, 59, 0, TimeSpan.Zero);

    private static LotteryEntry Entry(int cycle, EntryOutcome outcome) =>
        new() { CycleStart = Start.AddDays(9 * cycle), Outcome = outcome, RecordedAt = Start.AddDays(9 * cycle) };

    [Fact]
    public void CountsWinsLossesAndTheCurrentLosingRun()
    {
        var record = EntryRecord.Of(
        [
            Entry(0, EntryOutcome.Refunded),
            Entry(1, EntryOutcome.Claimed),
            Entry(2, EntryOutcome.Lost),
            Entry(3, EntryOutcome.Refunded),
            Entry(4, EntryOutcome.Entered),
            Entry(1, EntryOutcome.Forfeited),
        ]);

        Assert.Equal(2, record.Won);
        Assert.Equal(3, record.Lost);
        Assert.Equal(1, record.Pending);
        Assert.Equal(2, record.LossStreak);
        Assert.Equal(0.4, record.WinRate!.Value, 3);
        Assert.Equal(5, record.Cycles);
    }

    [Fact]
    public void AddsUpRefundedDeposits()
    {
        var a = Entry(0, EntryOutcome.Refunded);
        a.Deposit = 47_500_000;
        var b = Entry(1, EntryOutcome.Lost);
        b.Deposit = 3_000_000;
        Assert.Equal(47_500_000, EntryRecord.Of([a, b]).GilRefunded);
    }

    [Fact]
    public void NothingDecidedHasNoWinRate()
    {
        var record = EntryRecord.Of([Entry(0, EntryOutcome.Entered)]);
        Assert.Null(record.WinRate);
        Assert.Equal(0, record.LossStreak);
    }
}
