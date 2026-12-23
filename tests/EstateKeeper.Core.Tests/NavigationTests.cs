using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class NavigationTests
{
    [Fact]
    public void PagesKeepTheirNames()
    {
        // The settings remember the pages last open by these names, and DalamudQA reads them from its state snapshot.
        Assert.Equal(["Overview", "Lottery", "Plots", "Estates", "Planner", "Decorate", "Schedule", "Shopping", "AddressBook"], Enum.GetNames<MainTab>());

        // The Planner's sections are drawn in this order.
        Assert.Equal(["Summary", "Finances", "Furnishings", "Strategy"], Enum.GetNames<GoalSection>());
    }

    [Fact]
    public void ActionsAndRemindersOpenTheirEntry()
    {
        var entry = new LotteryEntry { World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 5, Plot = 12 };
        var now = DateTimeOffset.UtcNow;

        foreach (var kind in Enum.GetValues<ActionKind>())
        {
            var target = NavTarget.For(new ActionItem(kind, entry, now));
            Assert.Equal(MainTab.Overview, target.Tab);
            Assert.True(target.Matches(NavTarget.EntryKey(entry.Id)));
        }

        foreach (var kind in Enum.GetValues<EntryReminderKind>())
        {
            var target = NavTarget.For(new EntryReminder(kind, entry, now, now));
            Assert.Equal(NavTarget.Entry(entry.Id), target);
        }
    }

    [Fact]
    public void GoalsOpenTheirFinancesByDefault()
    {
        var id = Guid.NewGuid();
        var target = NavTarget.Goal(id);
        Assert.Equal(MainTab.Planner, target.Tab);
        Assert.Equal(id, target.GoalId);
        Assert.Equal(GoalSection.Finances, target.Section);
        Assert.Equal(GoalSection.Furnishings, NavTarget.Goal(id, GoalSection.Furnishings).Section);
    }

    [Fact]
    public void EstatesAndPlotsOpenOnTheirTabs()
    {
        var estate = Guid.NewGuid();
        Assert.Equal(MainTab.Estates, NavTarget.Estate(estate).Tab);
        Assert.True(NavTarget.Estate(estate).Matches(NavTarget.EstateKey(estate)));
        Assert.False(NavTarget.Estate(estate).Matches(NavTarget.EstateKey(Guid.NewGuid())));

        var plot = NavTarget.Plot("Adamantoise", ResidentialDistrict.LavenderBeds, 9, 33);
        Assert.Equal(MainTab.Plots, plot.Tab);
        Assert.Equal(("Adamantoise", ResidentialDistrict.LavenderBeds, 9, 33), plot.PlotAt);
        Assert.Null(NavTarget.Open(MainTab.Plots).PlotAt);
        Assert.Null(NavTarget.Estate(estate).PlotAt);

        // World names can differ in case between PaissaDB and the game.
        Assert.True(plot.Matches(NavTarget.PlotKey("adamantoise", ResidentialDistrict.LavenderBeds, 9, 33)));
        Assert.False(plot.Matches(NavTarget.PlotKey("Adamantoise", ResidentialDistrict.LavenderBeds, 9, 34)));
    }

    [Fact]
    public void LotteryAlertsOpenWhereThePlayerActs()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(MainTab.Plots, NavTarget.For(new DeadlineAlert(DeadlineKind.EntryOpens, now, TimeSpan.Zero)).Tab);
        Assert.Equal(MainTab.Overview, NavTarget.For(new DeadlineAlert(DeadlineKind.EntryCloses, now, TimeSpan.Zero)).Tab);
        Assert.Equal(MainTab.Overview, NavTarget.For(new DeadlineAlert(DeadlineKind.ResultsOpen, now, TimeSpan.Zero)).Tab);
        Assert.Equal(MainTab.Overview, NavTarget.For(new DeadlineAlert(DeadlineKind.ResultsClose, now, TimeSpan.Zero)).Tab);
        Assert.Null(NavTarget.Open(MainTab.Schedule).Focus);
    }
}
