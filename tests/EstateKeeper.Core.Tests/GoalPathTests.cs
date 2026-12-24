using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Regression tests for costing goal paths in order (audit finding P3/P4, 2026-12-20).</summary>
public class GoalPathTests
{
    private const ulong Me = 1;

    private static readonly TrackedCharacter[] Characters = [new() { ContentId = Me, Name = "A" }];

    private static SavingPlan Plan(IReadOnlyList<Budget> goals, long gil, Func<Budget, long>? furnishing = null, IReadOnlyList<RelocationPlan>? moves = null) =>
        SavingPlan.Build(new SavingSources
        {
            Now = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            Goals = goals,
            Characters = Characters,
            Entries = new EntryLedger([], new LotteryClock()),
            Gil = [new GilSnapshot { CharacterId = Me, Gil = gil }],
            Moves = moves ?? [],
            Furnishing = furnishing ?? (_ => 0),
        });

    private static (Budget Small, Budget Large) FcPath()
    {
        var small = HousingGoals.Create(PlotSize.Small, BuyerType.FreeCompany);
        var large = HousingGoals.Create(PlotSize.Large, BuyerType.FreeCompany);
        small.IncludeWishlist = false;
        large.IncludeWishlist = false;
        small.NextGoalId = large.Id;
        return (small, large);
    }

    [Fact]
    public void LaterStepIsMeasuredOnGilLeftAfterEarlierStep()
    {
        var (small, large) = FcPath();
        var plan = Plan([small, large], 33_900_000);
        var (first, second) = (plan.Goals[0], plan.Goals[1]);
        Assert.Equal((4_200_000, GoalState.Ready), (first.Cost.Total, first.State));

        // Before the fix both steps showed 100% funded against all 33.9M.
        Assert.Equal((29_700_000, GoalState.ToGo), (second.Have, second.State));
        Assert.True(second.Progress < 1f);
        Assert.Same(small, second.Earlier);
        Assert.Equal(NextStepKind.FinishEarlierStep, GoalNextStep.For(second, LotteryPhase.Entry));
    }

    [Fact]
    public void FcToFcStepIsAMoveWithCreditAndNoSecondPermit()
    {
        var (small, large) = FcPath();
        var plan = Plan([small, large], 0);
        Assert.False(plan.Goals[0].Moves);
        Assert.True(plan.Goals[1].Moves);

        // 15% of the small plot's 3.75M comes off, and the 3M permit isn't bought.
        Assert.Equal(new GoalCost(50_000_000, 562_500, 0, 0, 0), plan.Goals[1].Cost);
        Assert.Contains(large.Lines, GoalPathMath.IsPermit);
    }

    [Fact]
    public void WholePathAddsStepsWithoutDoubleCountingGil()
    {
        var (small, large) = FcPath();
        var plan = Plan([small, large], 33_900_000);
        Assert.Equal(33_900_000, plan.Goals.Sum(g => g.Have));
        Assert.Equal(53_637_500, plan.Goals.Sum(g => g.Cost.Total));
        Assert.Equal(53_637_500 - 33_900_000, plan.Goals.Sum(g => g.ToGo));
        Assert.Equal(0, plan.Goals[0].ToGo);
    }

    [Fact]
    public void PersonalThenFcIsNotAMove()
    {
        var personal = HousingGoals.Create(PlotSize.Small, BuyerType.Personal);
        var fc = HousingGoals.Create(PlotSize.Medium, BuyerType.FreeCompany);
        personal.NextGoalId = fc.Id;
        var second = Plan([personal, fc], 0).Goals[1];
        Assert.False(second.Moves);
        Assert.Equal((0, 1_000_000), (second.Cost.Back, second.Cost.Permit));
    }

    [Fact]
    public void PersonalGoalsForDifferentCharactersAreNotAMove()
    {
        // QA review on PR 66: two personal houses for different characters are two purchases, not a move.
        var first = HousingGoals.Create(PlotSize.Small, BuyerType.Personal);
        var second = HousingGoals.Create(PlotSize.Medium, BuyerType.Personal);
        first.Scope = second.Scope = BudgetScope.Character;
        first.CharacterId = 1;
        second.CharacterId = 2;
        Assert.False(GoalPathMath.Moves(second, first));

        second.CharacterId = 1;
        Assert.True(GoalPathMath.Moves(second, first));
    }

    [Fact]
    public void EachStepCountsOnlyItsOwnFurnishings()
    {
        var (small, large) = FcPath();
        small.IncludeWishlist = large.IncludeWishlist = true;
        var wishlist = new[] { new WishlistItem { GoalId = large.Id, EstimatedPrice = 1_000_000, Quantity = 1 } };
        var plan = Plan([small, large], 0, g => HousingGoals.ItemsFor(g, wishlist).Sum(w => w.RemainingCost));
        Assert.Equal([0, 1_000_000], plan.Goals.Select(g => g.Cost.Furnishing));
        Assert.Equal(4_200_000 + 50_000_000 - 562_500 + 1_000_000, plan.Goals.Sum(g => g.Cost.Total));
    }

    [Fact]
    public void ApartmentThenHouseIsANewPurchase()
    {
        var flat = HousingGoals.Create(null, BuyerType.Personal);
        var house = HousingGoals.Create(PlotSize.Medium, BuyerType.Personal);
        Assert.False(GoalPathMath.Moves(house, flat));
    }

    [Fact]
    public void CompletedStepCostsNothingButStillGivesTheCredit()
    {
        var (small, large) = FcPath();
        small.Status = GoalStatus.Completed;
        var plan = Plan([small, large], 30_000_000);
        var next = plan.Goals[0];
        Assert.Same(large, next.Goal);
        Assert.Equal((30_000_000, 562_500), (next.Have, next.Cost.Back));
        Assert.Null(next.Earlier);
        Assert.Equal(0, plan.Goals[1].Have);
    }

    [Fact]
    public void ReplacingAnOwnedHouseUsesTheRelocationPlanPrice()
    {
        var estate = Guid.NewGuid();
        var goal = HousingGoals.Create(PlotSize.Large, BuyerType.Personal);
        goal.ReplacesEstateId = estate;
        var move = new RelocationPlan { EstateId = estate, FromSize = PlotSize.Medium, FromPrice = 20_000_000 };
        var stand = Plan([goal], 0, moves: [move]).Goals[0];
        Assert.True(stand.Moves);
        Assert.Equal((3_000_000, 0), (stand.Cost.Back, stand.Cost.Permit));
    }

    [Fact]
    public void CreditNeverExceedsThePlotPrice()
    {
        var estate = Guid.NewGuid();
        var goal = new Budget { GoalGil = 1_000_000, Size = PlotSize.Small, ReplacesEstateId = estate };
        var move = new RelocationPlan { EstateId = estate, FromPrice = 50_000_000 };
        var stand = Plan([goal], 0, moves: [move]).Goals[0];
        Assert.Equal((1_000_000, 0), (stand.Cost.Back, stand.Cost.Total));
        Assert.Equal(GoalState.Ready, stand.State);
    }

    [Fact]
    public void AGoalFollowsOnlyOneGoal()
    {
        // QA on PR 66: linking to a goal that already followed another left it on two paths.
        var cottage = HousingGoals.Create(PlotSize.Small, BuyerType.Personal);
        var medium = HousingGoals.Create(PlotSize.Medium, BuyerType.FreeCompany);
        var large = HousingGoals.Create(PlotSize.Large, BuyerType.Personal);
        var goals = new List<Budget> { cottage, medium, large };
        HousingGoals.LeadTo(goals, cottage, medium);

        var unlinked = HousingGoals.LeadTo(goals, large, medium);

        Assert.Same(cottage, unlinked);
        Assert.Null(cottage.NextGoalId);
        Assert.Equal(medium.Id, large.NextGoalId);
        Assert.Same(large, HousingGoals.LeadingTo(goals, medium));
        Assert.Equal([large, medium], HousingGoals.Path(goals, medium));
        Assert.Single(HousingGoals.Path(goals, cottage));
    }

    [Fact]
    public void LeadingToNothingUnlinksOnlyThisGoal()
    {
        var (small, large) = FcPath();
        var goals = new List<Budget> { small, large };
        Assert.Null(HousingGoals.LeadTo(goals, small, null));
        Assert.Null(small.NextGoalId);
    }
}
