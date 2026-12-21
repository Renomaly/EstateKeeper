using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Tests;

public class GoalNextStepTests
{
    private const ulong Me = 1;

    private static readonly TrackedCharacter[] Characters = [new() { ContentId = Me, Name = "A" }];

    private static BudgetStatus StatusOf(Budget goal, long gil, long inLottery = 0)
    {
        var entries = inLottery > 0
            ? new[] { new LotteryEntry { CharacterId = Me, Deposit = inLottery, Outcome = EntryOutcome.Entered } }
            : [];
        return BudgetMath.Status(goal, Characters, [new GilSnapshot { CharacterId = Me, Gil = gil }], entries, []);
    }

    private static Budget House(PlotSize size = PlotSize.Small)
    {
        var goal = HousingGoals.Create(size, BuyerType.FreeCompany);
        goal.IncludeWishlist = false;
        return goal;
    }

    private static GoalNextStep NextFor(Budget goal, long gil, LotteryPhase phase, long inLottery = 0, params Budget[] path)
    {
        var steps = path.Length == 0 ? new[] { goal } : path;
        var plan = GoalPathMath.Plan(steps, g => StatusOf(g, gil, inLottery));
        return GoalNextStep.For(goal, GoalPathMath.StatusOnPath(StatusOf(goal, gil, inLottery), plan.StepOf(goal)), plan, phase);
    }

    [Fact]
    public void FundedHouseEntersDuringEntries()
    {
        Assert.Equal(NextStepKind.EnterNow, NextFor(House(), 10_000_000, LotteryPhase.Entry).Kind);
        Assert.Equal(NextStepKind.WaitForEntries, NextFor(House(), 10_000_000, LotteryPhase.Results).Kind);
    }

    [Fact]
    public void ShortGoalSavesTheShortfall()
    {
        var next = NextFor(House(), 1_000_000, LotteryPhase.Entry);
        Assert.Equal(NextStepKind.SaveGil, next.Kind);
        Assert.Equal(3_200_000, next.Shortfall);
    }

    [Fact]
    public void CoveredOnlyByDepositsCollectsRefunds() =>
        Assert.Equal(NextStepKind.CollectRefunds, NextFor(House(), 2_000_000, LotteryPhase.Results, inLottery: 5_000_000).Kind);

    [Fact]
    public void LaterPathStepWaitsForTheEarlierOne()
    {
        var small = House();
        var large = House(PlotSize.Large);
        small.NextGoalId = large.Id;
        var next = NextFor(large, 100_000_000, LotteryPhase.Entry, 0, small, large);
        Assert.Equal(NextStepKind.FinishEarlierStep, next.Kind);
        Assert.Same(small, next.EarlierStep);
    }

    [Fact]
    public void CompletedEarlierStepNoLongerBlocks()
    {
        var small = House();
        var large = House(PlotSize.Large);
        small.NextGoalId = large.Id;
        small.Status = GoalStatus.Completed;
        Assert.Equal(NextStepKind.EnterNow, NextFor(large, 100_000_000, LotteryPhase.Entry, 0, small, large).Kind);
    }

    [Fact]
    public void ApartmentIsBoughtDirectly()
    {
        var apartment = HousingGoals.Create(null, BuyerType.Personal);
        apartment.IncludeWishlist = false;
        Assert.Equal(NextStepKind.BuyApartment, NextFor(apartment, 10_000_000, LotteryPhase.Entry).Kind);
    }

    [Fact]
    public void PausedGoalHasNoNextStep()
    {
        var goal = House();
        goal.Status = GoalStatus.Paused;
        Assert.Equal(NextStepKind.None, NextFor(goal, 10_000_000, LotteryPhase.Entry).Kind);
    }

    [Theory]
    [InlineData(30, new long[] { 21, 4 }, SharedGilVerdict.CoversAll)]
    [InlineData(22, new long[] { 21, 4 }, SharedGilVerdict.OneAtATime)]
    [InlineData(10, new long[] { 21, 4 }, SharedGilVerdict.NotEnough)]
    public void SharedGilJudgesTheGoalsTogether(long available, long[] needs, SharedGilVerdict verdict) =>
        Assert.Equal(verdict, SharedGil.Judge(available, needs));
}
