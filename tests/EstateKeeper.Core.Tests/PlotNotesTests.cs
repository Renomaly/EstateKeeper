using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PlotNotesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 4, 0, 0, TimeSpan.Zero);
    private static readonly PlacardInfo Plot = new(ResidentialDistrict.Mist, 3, 8, PlotSize.Medium, 8_000_000, true, true);

    [Fact]
    public void ChecklistCyclesTickCrossClear()
    {
        var plot = new WatchedPlot();

        Assert.Equal(ViewingMark.Yes, plot.Cycle(ViewingItem.NiceView));
        Assert.Equal(ViewingMark.No, plot.Cycle(ViewingItem.NiceView));
        Assert.Equal(ViewingMark.None, plot.Cycle(ViewingItem.NiceView));
        Assert.Empty(plot.Ticked);
        Assert.Empty(plot.Crossed);
    }

    [Fact]
    public void MarksFollowChecklistOrder()
    {
        var plot = new WatchedPlot();
        plot.Cycle(ViewingItem.UpgradePotential);
        plot.Cycle(ViewingItem.UpgradePotential);
        plot.Cycle(ViewingItem.PreferredDistrict);

        Assert.Equal([(ViewingItem.PreferredDistrict, true), (ViewingItem.UpgradePotential, false)], plot.Marks.ToList());
    }

    [Fact]
    public void OpeningAWatchedPlacardRecordsAVisit()
    {
        var list = new PlotWatchlist([]);
        var plot = list.Add("Adamantoise", Plot, Now);
        Assert.Null(plot.VisitedAt);

        list.Seen("Adamantoise", Plot, Now.AddHours(2));

        Assert.Equal(Now.AddHours(2), plot.VisitedAt);
    }

    [Fact]
    public void WatchingFromAPlacardCountsAsAVisit()
    {
        var list = new PlotWatchlist([]);

        var plot = list.Add("Adamantoise", Plot, Now, visited: true);

        Assert.Equal(Now, plot.VisitedAt);
    }

    [Fact]
    public void VisitedTextCountsDays()
    {
        Assert.Equal("Visited today", Viewing.VisitedText(Now, Now));
        Assert.Equal("Visited 3 days ago", Viewing.VisitedText(Now.AddDays(-3), Now));
        Assert.Equal("Visited yesterday", Viewing.VisitedText(Now.AddDays(-1), Now));
    }
}
