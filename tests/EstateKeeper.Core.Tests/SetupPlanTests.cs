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
        Assert.StartsWith("House Hunt: your goals", plan.Summary[0], StringComparison.Ordinal);
        Assert.DoesNotContain(plan.Summary, s => s.StartsWith("Homes", StringComparison.Ordinal));
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.WatchedPlotOpens);
        Assert.False(plan.Alerts.DemolitionWarnings);
    }

    [Fact]
    public void SettledOwnersStartAtTheirHomesWithNoLotteryNoise()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, OwnsHouse: true, false, false));

        Assert.Equal(MainTab.Estates, plan.Start);
        Assert.Equal("Homes: your houses and their demolition timers.", plan.Summary[0]);
        Assert.DoesNotContain(plan.Summary, s => s.StartsWith("House Hunt", StringComparison.Ordinal));
        Assert.False(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.DemolitionWarnings);
        Assert.Contains("Lottery alerts are off, since you're not after a plot. Reminders of a result, a claim and a refund come on when you enter for one. A plot search you save can still alert you.", plan.Summary);
    }

    [Theory]
    [InlineData(true, false, "Demolition warnings are off, since you don't have a house yet. They come on when you get one.")]
    [InlineData(false, false, "Lottery alerts and demolition warnings are off, since you're not after a plot and don't have a house yet. What you need comes on when you enter for a plot or get a house. A plot search you save can still alert you.")]
    [InlineData(true, true, null)]
    public void WhatItTurnsOffIsSaid(bool looking, bool owns, string? line)
    {
        // DalamudQA on PR 127, 2026-12-24.
        var plan = SetupPlan.For(new SetupAnswers(looking, owns, false, false, Decorating: true));

        Assert.Equal(line, plan.Summary.SingleOrDefault(s => s.Contains(" off", StringComparison.Ordinal)));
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
        var plan = SetupPlan.For(new SetupAnswers(false, false, false, Relocating: true));
        Assert.Equal("House Hunt: your goals, the best plot for each of your characters, and your lottery entries.", plan.Summary[0]);
        Assert.Contains(plan.Summary, s => s.StartsWith("Homes", StringComparison.Ordinal));
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.True(plan.Alerts.DemolitionWarnings);
    }

    [Fact]
    public void NoAnswerSetsUpForHouseHunting()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, false, false, false));
        Assert.True(plan.Alerts.LotteryReminders);
        Assert.Equal(MainTab.Overview, plan.Start);
    }

    [Fact]
    public void DecoratingNeedsNoHouse()
    {
        // Renomaly, 2026-12-23: "A player who doesn't own a house may still want to browse furnishings, import housing
        // layouts and prepare a decorating project."
        var plan = SetupPlan.For(new SetupAnswers(false, false, false, false, Decorating: true));

        Assert.Equal(MainTab.Estates, plan.Start);
        Assert.StartsWith("Homes: your decorating projects", plan.Summary[0], StringComparison.Ordinal);
        Assert.True(plan.Alerts.PriceDrops);
        Assert.False(plan.Alerts.LotteryReminders);
        Assert.False(plan.Alerts.DemolitionWarnings);
    }

    [Fact]
    public void PriceAlertsAreOnlyForThoseWhoDecorate()
    {
        Assert.False(SetupPlan.For(new SetupAnswers(true, true, false, false)).Alerts.PriceDrops);

        var both = SetupPlan.For(new SetupAnswers(false, OwnsHouse: true, false, false, Decorating: true));
        Assert.True(both.Alerts.PriceDrops);
        Assert.True(both.Alerts.DemolitionWarnings);
        Assert.Contains(both.Summary, s => s.StartsWith("Also in Homes: your decorating projects", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(OpensAt.HouseHunt, MainTab.Overview, "The window opens at House Hunt.")]
    [InlineData(OpensAt.Homes, MainTab.Estates, "The window opens at Homes.")]
    [InlineData(OpensAt.Shopping, MainTab.Shopping, "The window opens at Shopping.")]
    public void ItStartsWhereTheWindowOpensFromNowOn(OpensAt opens, MainTab start, string line)
    {
        // Whatever the player is doing: every place is there for everyone.
        foreach (var looking in new[] { true, false })
        {
            var plan = SetupPlan.For(new SetupAnswers(looking, !looking, false, false, Opens: opens));

            Assert.Equal(start, plan.Start);
            Assert.Equal(line, plan.Summary[^1]);
        }
    }

    [Fact]
    public void WhereILeftOffSaysSoAndStartsWithWhatSuitsTheAnswers()
    {
        var plan = SetupPlan.For(new SetupAnswers(false, OwnsHouse: true, false, false));

        Assert.Equal("The window opens on the page you had open last.", plan.Summary[^1]);
        Assert.Equal(MainTab.Estates, plan.Start);
    }

    [Theory]
    [InlineData(true, false, false, false, false, true)] // Owns a house.
    [InlineData(false, true, false, false, false, true)] // Looks after a Free Company house.
    [InlineData(false, false, true, false, false, true)] // Moving means there's a home already.
    [InlineData(false, false, false, true, false, true)] // EstateKeeper found a house by itself.
    [InlineData(false, false, false, false, true, true)] // Or an apartment.
    [InlineData(false, false, false, false, false, false)]
    public void Visitor_notifications_are_offered_only_with_a_home(bool owns, bool company, bool moving, bool house, bool apartment, bool offered)
    {
        var answers = new SetupAnswers(LookingForHouse: true, owns, company, moving, Decorating: true, KnownHouse: house, KnownApartment: apartment);
        Assert.Equal(offered, answers.OffersVisitors);
    }

    [Theory]
    [InlineData(true, true, false, "Demolition warnings are off, since you didn't say that you own a house. Settings › Notifications can turn them on.")]
    [InlineData(true, true, true, "Demolition warnings are off, since you didn't say that you own a house. Settings › Notifications can turn them on.")]
    [InlineData(true, false, true, "Demolition warnings are off, since apartments are never demolished. They come on when you get a house.")]
    [InlineData(false, true, false, "Lottery alerts and demolition warnings are off, since you're not after a plot and you didn't say that you own a house. Reminders of a result, a claim and a refund come on when you enter for a plot, and Settings › Notifications can turn on the warnings. A plot search you save can still alert you.")]
    [InlineData(false, false, true, "Lottery alerts and demolition warnings are off, since you're not after a plot and apartments are never demolished. What you need comes on when you enter for a plot or get a house. A plot search you save can still alert you.")]
    public void A_home_it_knows_of_is_not_denied(bool looking, bool house, bool apartment, string line)
    {
        var plan = SetupPlan.For(new SetupAnswers(looking, false, false, false, Decorating: true, KnownHouse: house, KnownApartment: apartment));

        Assert.Contains(line, plan.Summary);
        Assert.False(plan.Alerts.DemolitionWarnings);
        Assert.DoesNotContain(plan.Summary, s => s.Contains("have a house yet", StringComparison.Ordinal));
    }
}
