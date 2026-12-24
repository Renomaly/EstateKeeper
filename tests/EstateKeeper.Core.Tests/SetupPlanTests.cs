using EstateKeeper.Core.Dashboard;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class SetupPlanTests
{
    [Fact]
    public void HouseHuntersGetLotteryToolsAndNoDemolitionWarnings()
    {
        var plan = SetupPlan.For(new SetupAnswers(LookingForHouse: true, OwnsHouse: false, ManagesFcHouse: false, Relocating: false));

        Assert.Equal(MainTab.Overview, plan.Start);
        Assert.StartsWith("House hunt: your goals", plan.Summary[0], StringComparison.Ordinal);
        Assert.DoesNotContain(plan.Summary, s => s.StartsWith("Homes", StringComparison.Ordinal));
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.WatchedPlotOpens);
        Assert.False(plan.Alerts.DemolitionWarnings);
        Assert.True(plan.SuggestGoal);
    }

    [Fact]
    public void SettledOwnersStartAtTheirHomesWithNoLotteryNoise()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, OwnsHouse: true, false, false));

        Assert.Equal(MainTab.Estates, plan.Start);
        Assert.Equal("Homes: your houses and their demolition timers.", plan.Summary[0]);
        Assert.DoesNotContain(plan.Summary, s => s.StartsWith("House hunt", StringComparison.Ordinal));
        Assert.False(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.DemolitionWarnings);
        Assert.False(plan.SuggestGoal);
        Assert.Contains(plan.Summary, s => s.Contains("Lottery alerts are off", StringComparison.Ordinal));
    }

    [Fact]
    public void FcManagersAreToldAboutMembership()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, false, ManagesFcHouse: true, false));
        Assert.True(plan.Alerts.DemolitionWarnings);
        Assert.Contains(plan.Summary, s => s.Contains("Free Company house", StringComparison.Ordinal));
        Assert.Contains(plan.Summary, s => s.Contains("member", StringComparison.Ordinal));
    }

    [Fact]
    public void RelocatingNeedsBothTheHouseAndThePlotSide()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, false, false, Relocating: true), hasGoal: true);
        Assert.Equal("House hunt: your goals, the best plot for each of your characters, and your lottery entries.", plan.Summary[0]);
        Assert.Contains(plan.Summary, s => s.StartsWith("Homes", StringComparison.Ordinal));
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.DemolitionWarnings);
        Assert.False(plan.SuggestGoal);
    }

    [Fact]
    public void NoAnswerSetsUpForHouseHunting()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, false, false, false));
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.Equal(MainTab.Overview, plan.Start);
    }
}
