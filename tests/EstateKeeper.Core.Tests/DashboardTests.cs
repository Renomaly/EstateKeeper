using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Live;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class DashboardTests
{
    private static readonly DashboardSituation Owner = new(OwnsHouse: true, HasHouseGoal: false, HasEntries: false);
    private static readonly DashboardSituation Hunter = new(OwnsHouse: false, HasHouseGoal: true, HasEntries: true);

    [Fact]
    public void AdaptsToThePlayersSituation()
    {
        var owner = DashboardLayout.Suggested(Owner);
        var hunter = DashboardLayout.Suggested(Hunter);

        Assert.Equal(DashboardSection.Attention, owner[0]);
        Assert.Equal(DashboardSection.Attention, hunter[0]);
        Assert.Equal(DashboardSection.Estates, owner[1]);
        Assert.Equal(DashboardSection.Goals, hunter[1]);
        Assert.Equal(DashboardSection.Opportunity, hunter[2]);
        Assert.True(hunter.ToList().IndexOf(DashboardSection.Plots) < hunter.ToList().IndexOf(DashboardSection.Estates));

        // Every layout shows every section exactly once.
        foreach (var layout in new[] { owner, hunter, DashboardLayout.Suggested(new(true, true, true)) })
        {
            Assert.Equal(Enum.GetValues<DashboardSection>().Order(), layout.Order());
        }
    }

    [Fact]
    public void PlayersCanHideAndReorderSections()
    {
        var order = DashboardLayout.Full(Hunter, null);
        var moved = DashboardLayout.Move(order, DashboardSection.Goals, -10);
        Assert.Equal(DashboardSection.Goals, moved[0]);

        var choices = new Dictionary<DashboardSection, bool> { [DashboardSection.Watchlist] = false, [DashboardSection.Entries] = true };
        var shown = DashboardLayout.Resolve(Owner, moved, choices);
        Assert.Equal(DashboardSection.Goals, shown[0]);
        Assert.DoesNotContain(DashboardSection.Watchlist, shown);
        Assert.Contains(DashboardSection.Entries, shown);

        // A custom order stays put when the situation changes.
        Assert.Equal(moved, DashboardLayout.Full(Owner, moved));
    }

    [Fact]
    public void SectionsAddedLaterStillAppearInACustomOrder()
    {
        // An order saved before the Plots section existed.
        List<DashboardSection> old = [DashboardSection.Entries, DashboardSection.Attention, DashboardSection.Watchlist, DashboardSection.Goals, DashboardSection.Estates, DashboardSection.Characters];
        var full = DashboardLayout.Full(Hunter, old);
        Assert.Equal(Enum.GetValues<DashboardSection>().Length, full.Count);
        Assert.Equal(full.IndexOf(DashboardSection.Entries) + 1, full.IndexOf(DashboardSection.Plots));
        Assert.Equal(full.IndexOf(DashboardSection.Goals) + 1, full.IndexOf(DashboardSection.Opportunity));
    }

    [Fact]
    public void ByDefaultTheOverviewAnswersThreeQuestions()
    {
        // Is there anything I need to do? Am I making progress? Is anything worth a look?
        var hunterShows = DashboardLayout.Resolve(Hunter, null, null);
        Assert.Equal([DashboardSection.Attention, DashboardSection.Goals, DashboardSection.Opportunity], hunterShows);

        // Owners also see their estates; owners who aren't house hunting get no opportunity by default.
        var ownerShows = DashboardLayout.Resolve(Owner, null, null);
        Assert.Equal([DashboardSection.Attention, DashboardSection.Estates, DashboardSection.Goals], ownerShows);
        var huntingOwner = DashboardLayout.Resolve(new(OwnsHouse: true, HasHouseGoal: true, HasEntries: false), null, null);
        Assert.Equal([DashboardSection.Attention, DashboardSection.Goals, DashboardSection.Opportunity, DashboardSection.Estates], huntingOwner);

        // Everything else stays one tick away in Customize.
        foreach (var section in new[] { DashboardSection.Entries, DashboardSection.Plots, DashboardSection.Watchlist, DashboardSection.Characters })
        {
            Assert.False(DashboardLayout.ShownByDefault(Hunter, section));
            Assert.True(DashboardLayout.IsShown(Hunter, section, new Dictionary<DashboardSection, bool> { [section] = true }));
        }
    }

    [Fact]
    public void SectionsHiddenWithAnOlderVersionStayHidden()
    {
        var choices = DashboardLayout.ChoicesFromHidden([DashboardSection.Goals, DashboardSection.Goals]);
        Assert.Single(choices);
        Assert.False(DashboardLayout.IsShown(Hunter, DashboardSection.Goals, choices));
        Assert.True(DashboardLayout.IsShown(Hunter, DashboardSection.Attention, choices));
        Assert.Empty(DashboardLayout.ChoicesFromHidden(null));
    }

    [Fact]
    public void SmallOddsKeepTheirDetail()
    {
        Assert.Equal("0.9%", EstateKeeper.Core.Planning.OddsFormat.Percent(0.0094));
        Assert.Equal("25%", EstateKeeper.Core.Planning.OddsFormat.Percent(0.25));
        Assert.Equal("<0.1%", EstateKeeper.Core.Planning.OddsFormat.Percent(0.00001));
    }
}
