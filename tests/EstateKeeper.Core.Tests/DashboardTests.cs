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
        Assert.Equal(DashboardSection.Entries, hunter[1]);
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

        var shown = DashboardLayout.Resolve(Owner, moved, [DashboardSection.Watchlist]);
        Assert.Equal(DashboardSection.Goals, shown[0]);
        Assert.DoesNotContain(DashboardSection.Watchlist, shown);

        // A custom order stays put when the situation changes.
        Assert.Equal(moved, DashboardLayout.Full(Owner, moved));
    }

    [Fact]
    public void SectionsAddedLaterStillAppearInACustomOrder()
    {
        // An order saved before the Plots section existed.
        List<DashboardSection> old = [DashboardSection.Entries, DashboardSection.Attention, DashboardSection.Watchlist, DashboardSection.Goals, DashboardSection.Estates, DashboardSection.Characters];
        var full = DashboardLayout.Full(Hunter, old);
        Assert.Equal(7, full.Count);
        Assert.Equal(full.IndexOf(DashboardSection.Entries) + 1, full.IndexOf(DashboardSection.Plots));
    }

    [Fact]
    public void SmallOddsKeepTheirDetail()
    {
        Assert.Equal("0.95%", WinOdds.PercentFine(0.0095));
        Assert.Equal("25%", WinOdds.PercentFine(0.25));
        Assert.Equal("<0.01%", WinOdds.PercentFine(0.00001));
    }
}
