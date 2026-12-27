using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class RunLedgerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    private static RunLedger Ledger(long limit = 10_000, long keep = 0) => new() { Limit = limit, KeepGil = keep, Started = Now };

    private static LedgerEntry Sent(RunLedger ledger, long price = 1_000, int quantity = 1, int count = 0, long gil = 50_000)
    {
        var entry = ledger.Plan(7, "Table", "World", true, quantity, price, Now)!;
        Assert.True(ledger.Send(entry, count, gil, Now));
        return entry;
    }

    [Fact]
    public void ACutOffRunOfTwoListsSaysWhatEachGot()
    {
        var first = Guid.NewGuid();
        var ledger = Ledger();
        ledger.Lists =
        [
            new RunRecordProject { ProjectId = first, Name = "First", Wanted = 1, Needed = 10, HaveBefore = 4 },
            new RunRecordProject { ProjectId = null, Name = "Unsorted", Wanted = 2, Needed = 3, HaveBefore = 1 },
        ];
        ledger.Shares = [new RunShare(first, 7, 1), new RunShare(null, 7, 2)];
        var bought = Sent(ledger, quantity: 2);
        ledger.Observe(bought, 2, 49_000, false, Now);
        Assert.Equal(PurchaseState.Confirmed, bought.State);

        var parts = ledger.ListsNow();

        Assert.Equal(2, parts.Count);
        Assert.Equal((1, 5), (parts[0].Bought, parts[0].HaveAfter));
        Assert.Equal((1, 2), (parts[1].Bought, parts[1].HaveAfter));
        Assert.Empty(Ledger().ListsNow());
    }

    [Fact]
    public void APurchaseThatArrivesAfterTheWaitIsNotBoughtTwice()
    {
        var ledger = Ledger();
        var slow = Sent(ledger);
        Assert.Equal(PurchaseState.Failed, ledger.Observe(slow, 0, 50_000, true, Now));
        Assert.True(slow.TimedOut);

        // Still nothing: carry on. A teleport fee alone is no sign either.
        Assert.Null(ledger.LateArrival(_ => 0, 50_000, Now));
        Assert.Null(ledger.LateArrival(_ => 0, 49_700, Now));

        // The piece and the gil turn up before the next purchase: it counts, and isn't bought again.
        Assert.Same(slow, ledger.LateArrival(_ => 1, 49_000, Now));
        Assert.Equal((PurchaseState.Confirmed, 1, 1_000L), (slow.State, slow.Got, slow.Paid));
        Assert.Equal(0, ledger.Outstanding(7, 1));
        Assert.Null(ledger.LateArrival(_ => 1, 49_000, Now));
    }

    [Fact]
    public void PiecesTheOtherPurchasesDoNotExplainPutTheEarlierOneInDoubt()
    {
        var ledger = Ledger();
        var slow = Sent(ledger);
        ledger.Observe(slow, 0, 50_000, true, Now);
        var next = Sent(ledger);
        ledger.Observe(next, 1, 49_000, false, Now);
        Assert.Equal(PurchaseState.Confirmed, next.State);

        // One piece is the second purchase's. One moved to a retainer and back changes nothing.
        Assert.Null(ledger.LateDoubt(_ => 1, Now));
        ledger.BagsChanged(7, -1);
        Assert.Null(ledger.LateDoubt(_ => 0, Now));
        ledger.BagsChanged(7, 1);
        Assert.Null(ledger.LateDoubt(_ => 1, Now));

        Assert.Same(slow, ledger.LateDoubt(_ => 2, Now));
        Assert.True(ledger.Blocked);
        ledger.Resolve(slow, false, Now);
        Assert.Null(ledger.LateDoubt(_ => 2, Now));
    }

    [Theory]
    [InlineData(3, 315, PurchaseEvidence.Bought)]
    [InlineData(3, 300, PurchaseEvidence.Bought)]
    [InlineData(1, 90, PurchaseEvidence.Unclear)]
    [InlineData(3, 90, PurchaseEvidence.Unclear)]
    [InlineData(0, 0, PurchaseEvidence.NoChange)]
    public void AMarketListingIsBoughtWholeAtItsPrice(int arrived, long paid, PurchaseEvidence expected)
    {
        var listing = new LedgerEntry { ItemId = 7, Market = true, Quantity = 3, Price = 315, GilBefore = 1_000 };
        Assert.Equal(expected, RunLedger.Evidence(listing, arrived, 1_000 - paid));
    }

    [Fact]
    public void ALateArrivalThatDoesNotAddUpBlocksSpending()
    {
        var ledger = Ledger();
        var slow = Sent(ledger);
        ledger.Observe(slow, 0, 50_000, true, Now);

        Assert.Same(slow, ledger.LateArrival(_ => 1, 40_000, Now));

        Assert.Equal(PurchaseState.Uncertain, slow.State);
        Assert.True(ledger.Blocked);
        Assert.Null(ledger.Plan(7, "Table", "World", true, 1, 1_000, Now));
    }

    [Fact]
    public void OnlyTheLastPurchaseIsLookedAtAgain()
    {
        var ledger = Ledger();
        var slow = Sent(ledger);
        ledger.Observe(slow, 0, 50_000, true, Now);
        var next = Sent(ledger, count: 0, gil: 50_000);
        ledger.Observe(next, 1, 49_000, false, Now);

        Assert.Null(ledger.LateArrival(_ => 1, 49_000, Now));
        Assert.Equal(PurchaseState.Failed, slow.State);
    }

    [Fact]
    public void APurchaseCanOnlyBeSentOnce()
    {
        var ledger = Ledger();
        var entry = ledger.Plan(7, "Table", "World", true, 1, 1_000, Now)!;
        Assert.True(ledger.Send(entry, 0, 50_000, Now));
        Assert.False(ledger.Send(entry, 0, 50_000, Now));
        ledger.Observe(entry, 1, 49_000, false, Now);
        Assert.Equal(PurchaseState.Confirmed, entry.State);
        Assert.False(ledger.Send(entry, 1, 49_000, Now));
    }

    [Fact]
    public void ConfirmedNeedsThePiecesAndTheGil()
    {
        var ledger = Ledger();
        var entry = Sent(ledger);
        Assert.Equal(PurchaseState.Sent, ledger.Observe(entry, 0, 50_000, false, Now));
        Assert.Equal(PurchaseState.Sent, ledger.Observe(entry, 1, 50_000, false, Now)); // Pieces without gil: wait.
        Assert.Equal(PurchaseState.Confirmed, ledger.Observe(entry, 1, 49_000, false, Now));
        Assert.Equal(1, entry.Got);
        Assert.Equal(1_000, entry.Paid);
        Assert.Equal(1_000, ledger.Confirmed);
    }

    [Fact]
    public void ATimeoutWithNoChangeFailsAndAnythingElseIsUncertain()
    {
        var ledger = Ledger();
        var nothing = Sent(ledger);
        Assert.Equal(PurchaseState.Failed, ledger.Observe(nothing, 0, 50_000, true, Now));
        Assert.Equal(0, ledger.Committed);

        var gilOnly = Sent(ledger);
        Assert.Equal(PurchaseState.Uncertain, ledger.Observe(gilOnly, 0, 49_000, true, Now));
        Assert.True(ledger.Blocked);
        Assert.Equal(1_000, ledger.Committed);
    }

    [Fact]
    public void NothingIsSpentWhileAPurchaseIsUncertain()
    {
        var ledger = Ledger();
        var entry = Sent(ledger);
        ledger.Observe(entry, 0, 49_500, true, Now);
        Assert.Null(ledger.Plan(8, "Chair", "World", true, 1, 100, Now));
        ledger.Resolve(entry, false, Now);
        Assert.False(ledger.Blocked);
        Assert.NotNull(ledger.Plan(8, "Chair", "World", true, 1, 100, Now));
    }

    [Fact]
    public void ACrashAfterSendingEndsUncertainAndIsNeverSentAgain()
    {
        var ledger = Ledger();
        var entry = Sent(ledger);
        var planned = ledger.Plan(8, "Chair", "World", true, 1, 100, Now);
        Assert.NotNull(planned);

        // The plugin reloads: the ledger comes back from disk as it was last saved.
        Assert.Equal(1, ledger.Recover(Now));
        Assert.Equal(PurchaseState.Uncertain, entry.State);
        Assert.DoesNotContain(planned, ledger.Entries);
        Assert.False(ledger.Send(entry, 0, 50_000, Now));
        Assert.Null(ledger.Plan(7, "Table", "World", true, 1, 1_000, Now));
        Assert.Equal(0, ledger.Outstanding(7, 1));
    }

    [Fact]
    public void NoChangeAfterAReloadIsNotAFailure()
    {
        var ledger = Ledger();
        var entry = Sent(ledger);
        ledger.Recover(Now);
        Assert.False(ledger.Reconcile(entry, 0, 50_000, Now));
        Assert.Equal(PurchaseState.Uncertain, entry.State);

        // The game catches up: the piece is there and exactly its price is gone.
        Assert.True(ledger.Reconcile(entry, 1, 49_000, Now));
        Assert.Equal(PurchaseState.Confirmed, entry.State);
        Assert.False(ledger.Blocked);
    }

    [Fact]
    public void ReconcilingNeedsTheExactPrice()
    {
        var ledger = Ledger();
        var entry = Sent(ledger);
        ledger.Recover(Now);
        Assert.False(ledger.Reconcile(entry, 1, 49_700, Now)); // A teleport fee or another purchase muddied the gil.
        Assert.Equal(PurchaseState.Uncertain, entry.State);
    }

    [Fact]
    public void TheLimitCountsUncertainAndInFlightPurchases()
    {
        var ledger = Ledger(limit: 2_500);
        var first = Sent(ledger);
        Assert.Equal(1_500, ledger.Remaining);
        ledger.Observe(first, 1, 49_000, false, Now);
        var second = Sent(ledger, gil: 49_000);
        Assert.Null(ledger.Plan(9, "Lamp", "World", true, 1, 600, Now));
        ledger.Observe(second, 1, 48_100, false, Now); // A merchant charged less than planned.
        Assert.Equal(1_900, ledger.Committed);
        Assert.NotNull(ledger.Plan(9, "Lamp", "World", true, 1, 600, Now));
        Assert.Null(ledger.Plan(9, "Lamp", "World", true, 1, 1, Now)); // A planned purchase already counts against the limit.
    }

    [Fact]
    public void SendingRespectsTheGilToKeep()
    {
        var ledger = Ledger(keep: 49_500);
        var entry = ledger.Plan(7, "Table", "World", true, 1, 1_000, Now)!;
        Assert.False(ledger.Send(entry, 0, 50_000, Now));
        Assert.Equal(PurchaseState.Planned, entry.State);
    }

    [Fact]
    public void OnlyOnePurchaseIsInFlightAtATime()
    {
        var ledger = Ledger();
        Sent(ledger);
        var other = ledger.Plan(8, "Chair", "World", true, 1, 100, Now)!;
        Assert.False(ledger.Send(other, 0, 50_000, Now));
    }

    [Fact]
    public void OutstandingLeavesOutConfirmedAndPossiblyBoughtPieces()
    {
        var ledger = Ledger(limit: 100_000);
        var first = Sent(ledger, quantity: 2, price: 2_000);
        ledger.Observe(first, 2, 48_000, false, Now);
        Assert.Equal(3, ledger.Outstanding(7, 5));
        var second = Sent(ledger, quantity: 2, price: 2_000, count: 2, gil: 48_000);
        Assert.Equal(1, ledger.Outstanding(7, 5));
        ledger.Observe(second, 2, 48_000, true, Now);
        Assert.Equal(PurchaseState.Failed, second.State);
        Assert.Equal(3, ledger.Outstanding(7, 5));
    }

    [Fact]
    public void AClosedRunSpendsNothing()
    {
        var ledger = Ledger();
        ledger.Closed = true;
        Assert.Null(ledger.Plan(7, "Table", "World", true, 1, 1, Now));
    }

    [Fact]
    public void GilFallingByMoreThanThePriceIsNeverConfirmed()
    {
        var ledger = Ledger();
        var entry = Sent(ledger);
        Assert.Equal(PurchaseState.Sent, ledger.Observe(entry, 1, 48_000, false, Now));
        Assert.Equal(PurchaseState.Uncertain, ledger.Observe(entry, 1, 48_000, true, Now));
    }

    [Fact]
    public void TheLedgerSurvivesSavingAndLoading()
    {
        var ledger = Ledger();
        var entry = Sent(ledger);
        var json = System.Text.Json.JsonSerializer.Serialize(ledger);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<RunLedger>(json)!;
        Assert.Equal(ledger.RunId, loaded.RunId);
        var back = Assert.Single(loaded.Entries);
        Assert.Equal(entry.Id, back.Id);
        Assert.Equal(PurchaseState.Sent, back.State);
        Assert.Equal(1, loaded.Recover(Now));
        Assert.True(loaded.Blocked);
    }
}
