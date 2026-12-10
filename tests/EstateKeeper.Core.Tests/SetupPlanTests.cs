using EstateKeeper.Core.Dashboard;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class SetupPlanTests
{
    [Fact]
    public void HouseHuntersGetLotteryToolsAndNoDemolitionWarnings()
    {
        var plan = SetupPlan.For(new SetupAnswers(LookingForHouse: true, OwnsHouse: false, ManagesFcHouse: false, Relocating: false));

        Assert.Equal([DashboardSection.Attention, DashboardSection.Goals, DashboardSection.Opportunity], plan.Order.Take(3));
        Assert.True(plan.Shown[DashboardSection.Entries]);
        Assert.True(plan.Shown[DashboardSection.Watchlist]);
        Assert.False(plan.Shown[DashboardSection.Estates]);
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.WatchedPlotOpens);
        Assert.False(plan.Alerts.DemolitionWarnings);
        Assert.True(plan.SuggestGoal);
    }

    [Fact]
    public void SettledOwnersSeeTheirHouseFirstAndNoLotteryNoise()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, OwnsHouse: true, false, false));

        Assert.Equal(DashboardSection.Estates, plan.Order[1]);
        Assert.True(plan.Shown[DashboardSection.Estates]);
        Assert.False(plan.Shown[DashboardSection.Opportunity]);
        Assert.False(plan.Shown[DashboardSection.Entries]);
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
        Assert.True(plan.Shown[DashboardSection.Estates]);
        Assert.True(plan.Shown[DashboardSection.Opportunity]);
        Assert.False(plan.Shown[DashboardSection.Watchlist]);
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.DemolitionWarnings);
        Assert.False(plan.SuggestGoal);
    }

    [Fact]
    public void NoAnswerSetsUpForHouseHunting()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, false, false, false));
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.Equal(Enum.GetValues<DashboardSection>().Length, plan.Order.Distinct().Count());
        Assert.Equal(plan.Order.Count, plan.Shown.Count);
    }
}
