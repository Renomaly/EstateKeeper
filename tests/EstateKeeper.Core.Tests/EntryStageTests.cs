using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Tests;

public class EntryStageTests
{
    private static readonly LotteryCycle Cycle = new LotteryClock().CycleAt(new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero));

    private static LotteryEntry Entry(EntryOutcome outcome, ulong character = 1, BuyerType buyer = BuyerType.FreeCompany) => new()
    {
        CharacterId = character,
        World = "Adamantoise",
        District = ResidentialDistrict.Mist,
        Ward = 1,
        Plot = 1,
        Buyer = buyer,
        Deposit = 3_000_000,
        CycleStart = Cycle.EntryStartsAt,
        Outcome = outcome,
    };

    [Theory]
    [InlineData(EntryOutcome.Entered, DrawResult.Waiting)]
    [InlineData(EntryOutcome.Won, DrawResult.Won)]
    [InlineData(EntryOutcome.Claimed, DrawResult.Won)]
    [InlineData(EntryOutcome.Forfeited, DrawResult.Won)]
    [InlineData(EntryOutcome.Lost, DrawResult.NotWon)]
    [InlineData(EntryOutcome.Refunded, DrawResult.NotWon)]
    public void ResultIsSeparateFromTheDeposit(EntryOutcome outcome, DrawResult result) =>
        Assert.Equal(result, EntryStage.ResultOf(outcome));

    [Theory]
    [InlineData(EntryOutcome.Entered, DepositState.Held)]
    [InlineData(EntryOutcome.Won, DepositState.ClaimDue)]
    [InlineData(EntryOutcome.Claimed, DepositState.PaidForPlot)]
    [InlineData(EntryOutcome.Forfeited, DepositState.HalfKept)]
    [InlineData(EntryOutcome.Lost, DepositState.RefundDue)]
    [InlineData(EntryOutcome.Refunded, DepositState.Refunded)]
    public void DepositFollowsTheOutcome(EntryOutcome outcome, DepositState deposit) =>
        Assert.Equal(deposit, EntryStage.DepositOf(outcome, Cycle, Cycle.EndsAt));

    [Fact]
    public void AnUncollectedRefundExpiresAfterTheWindow()
    {
        Assert.Equal(DepositState.RefundDue, EntryStage.DepositOf(EntryOutcome.Lost, Cycle, Cycle.EndsAt + EntryLedger.RefundWindow - TimeSpan.FromMinutes(1)));
        Assert.Equal(DepositState.RefundExpired, EntryStage.DepositOf(EntryOutcome.Lost, Cycle, Cycle.EndsAt + EntryLedger.RefundWindow));
    }

    [Fact]
    public void ResultsCanOnlyBeMarkedOnceTheyAreOut()
    {
        var entry = Entry(EntryOutcome.Entered);
        Assert.False(EntryStage.CanMarkResult(entry, Cycle, Cycle.ResultsStartAt - TimeSpan.FromMinutes(1)));
        Assert.True(EntryStage.CanMarkResult(entry, Cycle, Cycle.ResultsStartAt));
        Assert.False(EntryStage.CanMarkResult(Entry(EntryOutcome.Lost), Cycle, Cycle.ResultsStartAt));
    }

    [Fact]
    public void AtLeastOneWinsNeedsEveryChance()
    {
        Assert.Equal(0.5 + (0.5 * 0.2), EntryStage.AtLeastOneWins([0.5, 0.2])!.Value, 6);
        Assert.Null(EntryStage.AtLeastOneWins([0.5, null]));
        Assert.Null(EntryStage.AtLeastOneWins([]));
    }

    [Fact]
    public void FiltersByCharacterAndBuyer()
    {
        var entries = new[]
        {
            Entry(EntryOutcome.Lost, 1, BuyerType.Personal),
            Entry(EntryOutcome.Lost, 1, BuyerType.FreeCompany),
            Entry(EntryOutcome.Lost, 2, BuyerType.FreeCompany),
        };
        Assert.Equal(3, EntryStage.Filter(entries, null, null).Count());
        Assert.Equal(2, EntryStage.Filter(entries, 1, null).Count());
        Assert.Equal(2, EntryStage.Filter(entries, null, BuyerType.FreeCompany).Count());
        Assert.Single(EntryStage.Filter(entries, 2, BuyerType.FreeCompany));
    }

    [Fact]
    public void CorrectionsOfferEveryOtherOutcome()
    {
        Assert.DoesNotContain(EntryOutcome.Refunded, EntryStage.Corrections(EntryOutcome.Refunded));
        Assert.Contains(EntryOutcome.Entered, EntryStage.Corrections(EntryOutcome.Refunded));
        Assert.Equal(5, EntryStage.Corrections(EntryOutcome.Refunded).Count);
    }

    [Fact]
    public void LedgerCorrectCanGoBack()
    {
        var store = new List<LotteryEntry> { Entry(EntryOutcome.Refunded) };
        var ledger = new EntryLedger(store, new LotteryClock());
        ledger.Correct(store[0].Id, EntryOutcome.Won);
        Assert.Equal(EntryOutcome.Won, store[0].Outcome);
        Assert.Throws<InvalidOperationException>(() => ledger.SetOutcome(store[0].Id, EntryOutcome.Entered));
    }
}
