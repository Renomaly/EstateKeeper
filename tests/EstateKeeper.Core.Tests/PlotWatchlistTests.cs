using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PlotWatchlistTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 4, 0, 0, TimeSpan.Zero);
    private static readonly PlacardInfo Plot33 = new(ResidentialDistrict.LavenderBeds, 14, 27, PlotSize.Large, 44_800_000, true, true);

    [Fact]
    public void AddsAPlotOnce()
    {
        var list = new PlotWatchlist([]);

        var first = list.Add("Adamantoise", Plot33, Now);
        var again = list.Add("adamantoise", Plot33 with { Price = 45_000_000 }, Now.AddHours(1));

        Assert.Same(first, again);
        Assert.Single(list.All);
        Assert.Equal(45_000_000, first.LastPrice);
        Assert.Equal(Now, first.AddedAt);
        Assert.Equal(Now.AddHours(1), first.LastSeenAt);
    }

    [Fact]
    public void SameAddressOnAnotherWorldIsADifferentPlot()
    {
        var list = new PlotWatchlist([]);
        list.Add("Adamantoise", Plot33, Now);

        Assert.False(list.Contains("Gilgamesh", Plot33));
        Assert.True(list.Contains("Adamantoise", Plot33));
    }

    [Fact]
    public void SeenRefreshesOnlyWatchedPlots()
    {
        var list = new PlotWatchlist([]);
        Assert.False(list.Seen("Adamantoise", Plot33, Now));

        list.Add("Adamantoise", Plot33, Now);
        Assert.True(list.Seen("Adamantoise", Plot33 with { Price = 40_000_000 }, Now.AddDays(1)));
        Assert.Equal(40_000_000, list.All[0].LastPrice);
    }

    [Fact]
    public void RemovesAndSorts()
    {
        var list = new PlotWatchlist([]);
        var b = list.Add("Adamantoise", Plot33, Now);
        list.Add("Adamantoise", Plot33 with { District = ResidentialDistrict.Mist, Ward = 2, Plot = 5 }, Now);

        Assert.Equal(ResidentialDistrict.Mist, list.All[0].District);
        Assert.True(list.Remove(b.Id));
        Assert.Single(list.All);
        Assert.Equal("Mist, Ward 2, Plot 5", list.All[0].Label);
    }

    [Fact]
    public void UnwatchingKeepsNotesForTheAddress()
    {
        var kept = new List<WatchedPlot>();
        var list = new PlotWatchlist([], kept);
        var plot = list.Add("Adamantoise", Plot33, Now, visited: true);
        var criterion = Guid.NewGuid();
        plot.Note = "Corner plot";
        plot.Yes.Add(criterion);
        plot.Photos.Add(new PlotPhoto { Extension = ".png" });

        Assert.True(list.Remove(plot.Id));
        Assert.Empty(list.All);
        Assert.Single(kept);
        Assert.Equal("Corner plot", list.FindKept("Adamantoise", Plot33)!.Note);

        var again = list.Add("Adamantoise", Plot33, Now.AddDays(5));
        Assert.Equal("Corner plot", again.Note);
        Assert.Equal(Now, again.VisitedAt);
        Assert.Contains(criterion, again.Yes);
        Assert.Single(again.Photos);
        Assert.Empty(kept);
    }

    [Fact]
    public void CompareOpensWithSomethingToCompare()
    {
        Guid[] ids = [.. Enumerable.Range(0, 5).Select(_ => Guid.NewGuid())];
        var gone = Guid.NewGuid();

        // Nothing picked yet: the first ones on the watchlist, or both when there are only two.
        Assert.Equal(ids[..3], ComparePicks.Open(null, ids));
        Assert.Equal(ids[..2], ComparePicks.Open(null, ids[..2]));

        // The picks stay as they were, without those that lost their star.
        Assert.Equal([ids[4], ids[1]], ComparePicks.Open([ids[4], ids[1]], ids));
        Assert.Equal([ids[4], ids[1]], ComparePicks.Open([ids[4], gone, ids[1]], ids));

        // Fewer than two left compare with nothing, so others join them.
        Assert.Equal(ids[..2], ComparePicks.Open([gone, Guid.NewGuid()], ids[..2]));
        Assert.Equal([ids[1], ids[0]], ComparePicks.Open([gone, ids[1]], ids[..2]));

        // The plot the player asked for is always one of them.
        Assert.Equal([ids[4], ids[0], ids[1]], ComparePicks.Open([ids[0], ids[1], ids[2]], ids, ids[4]));
        Assert.Equal([ids[0], ids[1]], ComparePicks.Open([ids[0], ids[1]], ids, ids[1]));
        Assert.Equal([ids[3], ids[0], ids[1]], ComparePicks.Open([gone], ids, ids[3]));
    }

    [Fact]
    public void UnwatchingAnEmptyPlotKeepsNothing()
    {
        var kept = new List<WatchedPlot>();
        var list = new PlotWatchlist([], kept);
        var plot = list.Add("Adamantoise", Plot33, Now);
        list.Remove(plot.Id);
        Assert.Empty(kept);
    }
}
