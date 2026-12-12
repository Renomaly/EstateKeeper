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
        var id = Guid.NewGuid();

        Assert.Equal(ViewingMark.Yes, plot.Cycle(id));
        Assert.Equal(ViewingMark.No, plot.Cycle(id));
        Assert.Equal(ViewingMark.None, plot.Cycle(id));
        Assert.False(plot.HasMarks);
    }

    [Fact]
    public void MarksFollowChecklistOrder()
    {
        var checklist = ViewingChecklist.Defaults();
        var plot = new WatchedPlot();
        plot.Cycle(checklist[5].Id);
        plot.Cycle(checklist[5].Id);
        plot.Cycle(checklist[0].Id);

        var marks = plot.Marks(checklist).Select(m => (m.Criterion.Name, m.Yes)).ToList();
        Assert.Equal([("Preferred district", true), ("Upgrade potential", false)], marks);
    }

    [Fact]
    public void OldFixedTicksCarryOver()
    {
        var plot = new WatchedPlot { Ticked = [ViewingItem.NiceView], Crossed = [ViewingItem.NearFriends] };
        var data = new EstateKeeper.Core.Storage.EstateData { Watchlist = [plot] };

        Assert.True(ViewingChecklist.Ensure(data));

        Assert.Equal(6, data.ViewingChecklist!.Count);
        Assert.Equal(["Nice view"], plot.Marks(data.ViewingChecklist).Where(m => m.Yes).Select(m => m.Criterion.Name));
        Assert.Equal(["Near friends / FC"], plot.Marks(data.ViewingChecklist).Where(m => !m.Yes).Select(m => m.Criterion.Name));
        Assert.Empty(plot.Ticked);
        Assert.False(ViewingChecklist.Ensure(data));
    }

    [Fact]
    public void RenamingAndMovingKeepTicks()
    {
        var plot = new WatchedPlot();
        var data = new EstateKeeper.Core.Storage.EstateData { Watchlist = [plot] };
        ViewingChecklist.Ensure(data);
        var view = data.ViewingChecklist![2];
        plot.Cycle(view.Id);

        view.Name = "Sea view";
        ViewingChecklist.Move(data, 2, 0);

        Assert.Equal(view.Id, data.ViewingChecklist[0].Id);
        Assert.Equal(ViewingMark.Yes, plot.MarkOf(view.Id));
    }

    [Fact]
    public void RemovingAndReplacingClearTicks()
    {
        var plot = new WatchedPlot();
        var data = new EstateKeeper.Core.Storage.EstateData { Watchlist = [plot] };
        ViewingChecklist.Ensure(data);
        var first = data.ViewingChecklist![0].Id;
        var second = data.ViewingChecklist[1].Id;
        plot.Cycle(first);
        plot.Cycle(second);
        Assert.Equal(1, ViewingChecklist.PlotsMarked(data, first));

        ViewingChecklist.Remove(data, first);
        Assert.Equal(ViewingMark.None, plot.MarkOf(first));
        Assert.Equal(5, data.ViewingChecklist.Count);

        ViewingChecklist.Apply(data, ViewingChecklist.Sets.First(s => s.Name == "Venue"));
        Assert.False(plot.HasMarks);
        Assert.Equal("Easy to find", data.ViewingChecklist![0].Name);
    }

    [Fact]
    public void MustHavesCountOnlyWhatWasChecked()
    {
        var checklist = ViewingChecklist.Defaults();
        checklist[0].MustHave = true;
        checklist[1].MustHave = true;
        var plot = new WatchedPlot { Want = PlotWant.Backup };

        var none = ViewingChecklist.MustHaves(plot, checklist);
        Assert.False(none.IsMissing);
        Assert.False(none.AnyChecked);
        Assert.Equal(2, none.Unchecked.Count);

        plot.Cycle(checklist[0].Id);
        plot.Cycle(checklist[1].Id);
        var met = ViewingChecklist.MustHaves(plot, checklist);
        Assert.True(met.AllMet);

        plot.Cycle(checklist[1].Id);
        var missing = ViewingChecklist.MustHaves(plot, checklist);
        Assert.True(missing.IsMissing);
        Assert.Equal("Near friends / FC", missing.Missing[0].Name);
        Assert.True(ViewingChecklist.RuledOut(plot, checklist));

        // The player's own rating wins: a favourite is never ruled out by the checklist.
        plot.Want = PlotWant.Favourite;
        Assert.False(ViewingChecklist.RuledOut(plot, checklist));
    }

    [Fact]
    public void NoMustHavesMeansNoStatus()
    {
        var status = ViewingChecklist.MustHaves(new WatchedPlot(), ViewingChecklist.Defaults());

        Assert.Equal(0, status.Total);
        Assert.False(status.AllMet);
    }

    [Fact]
    public void ChecklistStopsAtTwelve()
    {
        var data = new EstateKeeper.Core.Storage.EstateData();
        ViewingChecklist.Ensure(data);
        for (var i = 0; i < 6; i++)
        {
            Assert.NotNull(ViewingChecklist.Add(data, $"Extra {i}"));
        }

        Assert.Null(ViewingChecklist.Add(data, "One too many"));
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
