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
    }

    [Fact]
    public void NothingDecidedHasNoWinRate()
    {
        var record = EntryRecord.Of([Entry(0, EntryOutcome.Entered)]);
        Assert.Null(record.WinRate);
        Assert.Equal(0, record.LossStreak);
    }

    [Fact]
    public void ClearingOldEntriesKeepsTheRecordAndUnfinishedEntries()
    {
        var list = new List<LotteryEntry>
        {
            Entry(0, EntryOutcome.Claimed),
            Entry(1, EntryOutcome.Refunded),
            Entry(2, EntryOutcome.Lost), // refund not collected yet: kept
            Entry(3, EntryOutcome.Refunded),
        };
        var before = EntryRecord.Of(list);
        var ledger = new EntryLedger(list, new EstateKeeper.Core.Lottery.LotteryClock());
        var removed = ledger.ClearFinishedBefore(Start.AddDays(25));
        Assert.Equal(2, removed.Count);
        Assert.Equal(2, list.Count);

        var after = EntryRecord.Of(list).After(EntryRecord.Of(removed));
        Assert.Equal(before, after);
    }
}
