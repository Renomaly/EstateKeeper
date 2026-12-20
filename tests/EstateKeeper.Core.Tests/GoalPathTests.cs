using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Regression tests for costing goal paths in order (audit finding P3/P4, 2026-12-20).</summary>
public class GoalPathTests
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
        var plan = GoalPathMath.Plan([small, large], g => StatusOf(g, 33_900_000));

        var first = plan.Steps[0];
        var second = plan.Steps[1];
        Assert.Equal(4_200_000, first.Cost);
        Assert.Equal(Funding.FullyFunded, first.Funding);
        Assert.Equal(29_700_000, first.After);

        // Before the fix both steps showed 100% funded against all 33.9M.
        Assert.Equal(29_700_000, second.Before);
        Assert.NotEqual(Funding.FullyFunded, second.Funding);
        Assert.True(second.Progress < 1f);
    }

    [Fact]
    public void FcToFcStepIsARelocationWithCreditAndNoSecondPermit()
    {
        var (small, large) = FcPath();
        var plan = GoalPathMath.Plan([small, large], g => StatusOf(g, 0));
        var second = plan.Steps[1];

        Assert.Equal(PathStepKind.NewPurchase, plan.Steps[0].Kind);
        Assert.Equal(PathStepKind.Relocation, second.Kind);
        Assert.Equal(562_500, second.Credit); // 15% of the small plot's 3.75M
        Assert.Equal(3_000_000, second.PermitSkipped);
        Assert.Equal(50_000_000 - 562_500, second.Cost);
        Assert.Equal(4_200_000 + 50_000_000 - 562_500, plan.Total);
    }

    [Fact]
    public void WholePathAddsStepsWithoutDoubleCountingGil()
    {
        var (small, large) = FcPath();
        var plan = GoalPathMath.Plan([small, large], g => StatusOf(g, 33_900_000));
        Assert.Equal(33_900_000, plan.Have);
        Assert.Equal(53_637_500, plan.Total);
        Assert.Equal(53_637_500 - 33_900_000, plan.Shortfall);
        Assert.Equal(plan.Shortfall, plan.Steps[1].Shortfall);
    }

    [Fact]
    public void PersonalThenFcIsNotARelocation()
    {
        var personal = HousingGoals.Create(PlotSize.Small, BuyerType.Personal);
        var fc = HousingGoals.Create(PlotSize.Medium, BuyerType.FreeCompany);
        personal.NextGoalId = fc.Id;
        var plan = GoalPathMath.Plan([personal, fc], g => StatusOf(g, 0));
        Assert.Equal(PathStepKind.NewPurchase, plan.Steps[1].Kind);
        Assert.Equal(0, plan.Steps[1].Credit);
        Assert.Equal(0, plan.Steps[1].PermitSkipped);
    }

    [Fact]
    public void PersonalGoalsForDifferentCharactersAreNotARelocation()
    {
        // QA review on PR 66: two personal houses for different characters are two purchases, not a move.
        var first = HousingGoals.Create(PlotSize.Small, BuyerType.Personal);
        var second = HousingGoals.Create(PlotSize.Medium, BuyerType.Personal);
        first.Scope = second.Scope = BudgetScope.Character;
        first.CharacterId = 1;
        second.CharacterId = 2;
        Assert.Equal(PathStepKind.NewPurchase, GoalPathMath.KindOf(second, first));

        second.CharacterId = 1;
        Assert.Equal(PathStepKind.Relocation, GoalPathMath.KindOf(second, first));
    }

    [Fact]
    public void EachStepCountsOnlyItsOwnWishlist()
    {
        var (small, large) = FcPath();
        small.IncludeWishlist = large.IncludeWishlist = true;
        var wishlist = new[] { new WishlistItem { GoalId = large.Id, EstimatedPrice = 1_000_000, Quantity = 1 } };
        BudgetStatus Of(Budget g) => BudgetMath.Status(g, Characters, [new GilSnapshot { CharacterId = Me, Gil = 0 }], [], HousingGoals.ItemsFor(g, wishlist));
        var plan = GoalPathMath.Plan([small, large], Of);
        Assert.Equal(Of(small).Needed, plan.Steps[0].Cost);
        Assert.Equal(4_200_000 + 50_000_000 - 562_500 + 1_000_000, plan.Total);
    }

    [Fact]
    public void ApartmentThenHouseIsANewPurchase()
    {
        var flat = HousingGoals.Create(null, BuyerType.Personal);
        var house = HousingGoals.Create(PlotSize.Medium, BuyerType.Personal);
        Assert.Equal(PathStepKind.NewPurchase, GoalPathMath.KindOf(house, flat));
    }

    [Fact]
    public void CompletedStepCostsNothingButStillGivesTheCredit()
    {
        var (small, large) = FcPath();
        small.Status = GoalStatus.Completed;
        var plan = GoalPathMath.Plan([small, large], g => StatusOf(g, 30_000_000));

        Assert.True(plan.Steps[0].Done);
        Assert.Equal(0, plan.Steps[0].Cost);
        Assert.Equal(30_000_000, plan.Steps[1].Before);
        Assert.Equal(562_500, plan.Steps[1].Credit);
        Assert.Equal(plan.Steps[1].Cost, plan.Total);
    }

    [Fact]
    public void ReplacingAnOwnedHouseUsesTheRelocationPlanPrice()
    {
        var estate = Guid.NewGuid();
        var goal = HousingGoals.Create(PlotSize.Large, BuyerType.Personal);
        goal.ReplacesEstateId = estate;
        var move = new RelocationPlan { EstateId = estate, FromSize = PlotSize.Medium, FromPrice = 20_000_000 };
        var plan = GoalPathMath.Plan([goal], g => StatusOf(g, 0), [move]);

        Assert.Equal(PathStepKind.Relocation, plan.Steps[0].Kind);
        Assert.Equal(3_000_000, plan.Steps[0].Credit);
        Assert.Equal(3_000_000, plan.Steps[0].PermitSkipped);
    }

    [Fact]
    public void CreditNeverExceedsThePlotPrice()
    {
        var estate = Guid.NewGuid();
        var goal = new Budget { GoalGil = 1_000_000, Size = PlotSize.Small, ReplacesEstateId = estate };
        var move = new RelocationPlan { EstateId = estate, FromPrice = 50_000_000 };
        var plan = GoalPathMath.Plan([goal], g => StatusOf(g, 0), [move]);
        Assert.Equal(1_000_000, plan.Steps[0].Credit);
        Assert.Equal(0, plan.Steps[0].Cost);
    }

    [Fact]
    public void AGoalOnItsOwnKeepsItsPlainStatus()
    {
        var goal = HousingGoals.Create(PlotSize.Medium, BuyerType.Personal);
        var own = StatusOf(goal, 10_000_000);
        var plan = GoalPathMath.Plan([goal], _ => own);
        var shown = GoalPathMath.StatusOnPath(own, plan.StepOf(goal));
        Assert.Equal(own, shown);
        Assert.False(plan.IsSequential);
    }

    [Fact]
    public void StatusOnPathMatchesTheStep()
    {
        var (small, large) = FcPath();
        var own = StatusOf(large, 33_900_000, inLottery: 3_000_000);
        var plan = GoalPathMath.Plan([small, large], g => StatusOf(g, 33_900_000, inLottery: 3_000_000));
        var step = plan.StepOf(large)!;
        var shown = GoalPathMath.StatusOnPath(own, step);

        Assert.Equal(step.Before, shown.Available);
        Assert.Equal(step.Cost, shown.Needed);
        Assert.Equal(step.Shortfall, shown.Shortfall);
        Assert.Equal(3_000_000, shown.InLottery);
    }

    [Fact]
    public void FundedOnlyIfRefundedWhenDepositsWouldCoverTheStep()
    {
        var goal = HousingGoals.Create(PlotSize.Small, BuyerType.Personal);
        var plan = GoalPathMath.Plan([goal], g => StatusOf(g, 2_000_000, inLottery: 3_000_000));
        Assert.Equal(Funding.FundedIfRefunded, plan.Steps[0].Funding);
    }

    [Fact]
    public void ExistingPermitLinesAreNotEdited()
    {
        var (small, large) = FcPath();
        GoalPathMath.Plan([small, large], g => StatusOf(g, 0));
        Assert.Contains(large.Lines, GoalPathMath.IsPermit);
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
