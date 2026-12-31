using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The column headings over the plots, which sort the list.</summary>
public class PlotHeadingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheSortedColumnHasTheArrow(bool watching)
    {
        PlotHeading[] all = [PlotHeading.Price, PlotHeading.Entries, PlotHeading.Chance];
        foreach (var clicked in all)
        {
            var marked = Assert.Single(all, h => h.IsMarked(watching, clicked.List, clicked.Watched));
            Assert.Same(clicked, marked);
        }
    }

    [Fact]
    public void ASortWithoutAColumnHasNoArrow() =>
        Assert.False(PlotHeading.Entries.IsMarked(false, PlotSort.Relocation, WatchlistSort.Competition));
}
