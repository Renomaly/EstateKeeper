using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The column headings over the plots, which sort the list.</summary>
public class PlotHeadingTests
{
    [Fact]
    public void ThePlotHeadingSortsByFewestEntries()
    {
        Assert.Equal("Fewest entries", Opportunities.SortBrief(PlotHeading.Plot.List));
        Assert.Equal(PlotHeading.Entries.List, PlotHeading.Plot.List);
        Assert.Equal(PlotHeading.Entries.Watched, PlotHeading.Plot.Watched);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheSortedColumnHasTheArrow(bool watching)
    {
        PlotHeading[] all = [PlotHeading.Plot, PlotHeading.Price, PlotHeading.Entries, PlotHeading.Chance];
        foreach (var clicked in all)
        {
            var marked = Assert.Single(all, h => h.IsMarked(watching, clicked.List, clicked.Watched));
            Assert.Same(clicked == PlotHeading.Plot ? PlotHeading.Entries : clicked, marked);
        }
    }

    [Fact]
    public void ASortWithoutAColumnHasNoArrow() =>
        Assert.False(PlotHeading.Entries.IsMarked(false, PlotSort.Relocation, WatchlistSort.Competition));
}
