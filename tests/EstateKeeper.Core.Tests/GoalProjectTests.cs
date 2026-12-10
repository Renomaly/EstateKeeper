using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Housing goals as projects: primary goals, status, paths between goals and goals sharing gil.</summary>
public class GoalProjectTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static List<TrackedCharacter> Characters() =>
    [
        new() { ContentId = 1, Name = "A One", AccountTag = "Main" },
        new() { ContentId = 2, Name = "A Two", AccountTag = "Main" },
        new() { ContentId = 3, Name = "B One", AccountTag = "Alt" },
    ];

    [Fact]
    public void ThePrimaryGoalLeadsAndHandsOnWhenFinished()
    {
        var small = HousingGoals.Create(PlotSize.Small, BuyerType.FreeCompany);
        var large = HousingGoals.Create(PlotSize.Large, BuyerType.FreeCompany);
        var apartment = HousingGoals.Create(null, BuyerType.Personal);
        List<Budget> goals = [apartment, small, large];

        // Without a choice, the first active goal is primary.
        Assert.Same(apartment, HousingGoals.PrimaryOf(goals));

        HousingGoals.SetPrimary(goals, small);
        Assert.Same(small, HousingGoals.PrimaryOf(goals));
        Assert.Single(goals, g => g.Primary);
        Assert.Same(small, HousingGoals.Active(goals)[0]);

        // Completing the primary goal passes primary to the goal it leads to.
        small.NextGoalId = large.Id;
        HousingGoals.SetStatus(goals, small, GoalStatus.Completed, Now);
        Assert.Equal(GoalStatus.Completed, small.Status);
        Assert.Equal(Now, small.StatusChangedAt);
        Assert.Same(large, HousingGoals.PrimaryOf(goals));
        Assert.DoesNotContain(small, HousingGoals.Active(goals));

        // Paused goals are not active and not primary.
        HousingGoals.SetStatus(goals, large, GoalStatus.Paused, Now);
        Assert.Same(apartment, HousingGoals.PrimaryOf(goals));
    }

    [Fact]
    public void GoalsFormAPathWithoutLoops()
    {
        var small = HousingGoals.Create(PlotSize.Small, BuyerType.FreeCompany);
        var medium = HousingGoals.Create(PlotSize.Medium, BuyerType.FreeCompany);
        var large = HousingGoals.Create(PlotSize.Large, BuyerType.FreeCompany);
        List<Budget> goals = [large, small, medium];
        small.NextGoalId = medium.Id;
        medium.NextGoalId = large.Id;

        Assert.Equal([small, medium, large], HousingGoals.Path(goals, large));
        Assert.Equal([small, medium, large], HousingGoals.Path(goals, small));

        // Linking back would make a loop.
        Assert.False(HousingGoals.CanLeadTo(goals, large, small));
        Assert.False(HousingGoals.CanLeadTo(goals, large, large));
        Assert.True(HousingGoals.CanLeadTo(goals, small, large));

        // Removing a middle step keeps the path joined.
        HousingGoals.Remove(goals, medium, Now);
        Assert.Equal([small, large], HousingGoals.Path(goals, small));

        // A broken loop in saved data still ends.
        large.NextGoalId = small.Id;
        Assert.Equal(2, HousingGoals.Path(goals, small).Count);
    }

    [Fact]
    public void GoalsCountingTheSameGilCompete()
    {
        var characters = Characters();
        var everyone = HousingGoals.Create(PlotSize.Medium, BuyerType.Personal);
        var main = HousingGoals.Create(PlotSize.Small, BuyerType.Personal);
        main.Scope = BudgetScope.Account;
        main.AccountTag = "Main";
        var alt = HousingGoals.Create(PlotSize.Small, BuyerType.FreeCompany);
        alt.Scope = BudgetScope.Character;
        alt.CharacterId = 3;
        var paused = HousingGoals.Create(PlotSize.Large, BuyerType.Personal);
        paused.Status = GoalStatus.Paused;
        List<Budget> goals = [everyone, main, alt, paused];

        Assert.Equal([main, alt], HousingGoals.Competing(goals, everyone, characters));
        Assert.Equal([everyone], HousingGoals.Competing(goals, main, characters));
        Assert.Equal([everyone], HousingGoals.Competing(goals, alt, characters));
    }

    [Fact]
    public void GoalsDescribeThemselvesInPlainWords()
    {
        var goal = HousingGoals.Create(PlotSize.Large, BuyerType.FreeCompany);
        goal.World = "Adamantoise";
        Assert.Equal("Large · Adamantoise · Free Company", HousingGoals.Summary(goal));
        Assert.Equal("New purchase", HousingGoals.PurchaseType(goal));

        goal.ReplacesEstateId = Guid.NewGuid();
        Assert.Equal("Large · Adamantoise · Relocation", HousingGoals.Summary(goal));
        Assert.Equal("Relocation", HousingGoals.PurchaseType(goal));
        Assert.Equal("Apartment · Home world · Personal", HousingGoals.Summary(HousingGoals.Create(null, BuyerType.Personal)));
    }
}
