using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PlotFilterTextTests
{
    [Fact]
    public void NothingTickedReadsAll()
    {
        var filter = new PlotFilter();
        Assert.Equal("All districts", PlotFilterText.Districts(filter));
        Assert.Equal("All sizes", PlotFilterText.Sizes(filter));
        Assert.Equal("Any buyer", PlotFilterText.Buyer(filter.Buyer));
        Assert.Empty(PlotFilterText.Chips(filter, "  "));
    }

    [Fact]
    public void EverythingTickedAlsoReadsAll()
    {
        var filter = new PlotFilter { Districts = [.. Enum.GetValues<ResidentialDistrict>()], Sizes = [.. Enum.GetValues<PlotSize>()] };
        Assert.Equal("All districts", PlotFilterText.Districts(filter));
        Assert.Equal("All sizes", PlotFilterText.Sizes(filter));
        Assert.Empty(PlotFilterText.Chips(filter, null));
    }

    [Fact]
    public void NamesOneOrTwoThenCounts()
    {
        var filter = new PlotFilter { Districts = [ResidentialDistrict.LavenderBeds] };
        Assert.Equal("Lavender Beds", PlotFilterText.Districts(filter));

        filter.Districts = [ResidentialDistrict.Shirogane, ResidentialDistrict.Mist];
        Assert.Equal("Mist & Shirogane", PlotFilterText.Districts(filter));
        Assert.Equal("2 districts", PlotFilterText.Districts(filter, names: false));

        filter.Districts.Add(ResidentialDistrict.Goblet);
        Assert.Equal("3 districts", PlotFilterText.Districts(filter));
    }

    [Fact]
    public void SizesInSizeOrder()
    {
        var filter = new PlotFilter { Sizes = [PlotSize.Large, PlotSize.Medium] };
        Assert.Equal("Medium & Large", PlotFilterText.Sizes(filter));
    }

    [Fact]
    public void ChipsFollowTheFilterAndRemoveClearsIt()
    {
        var filter = new PlotFilter
        {
            Districts = [ResidentialDistrict.Mist],
            Sizes = [PlotSize.Medium, PlotSize.Large],
            Buyer = BuyerFilter.Personal,
            MaxPrice = 50_000_000,
        };

        var chips = PlotFilterText.Chips(filter, "11");
        Assert.Equal(
            ["Search 11", " Mist", " Medium & Large", " Personal", "Max price 50M"],
            chips.Select(c => $"{c.Label} {c.Value}"));

        PlotFilterText.Remove(filter, FilterChipKind.Sizes);
        PlotFilterText.Remove(filter, FilterChipKind.MaxPrice);
        Assert.Empty(filter.Sizes);
        Assert.Equal(0, filter.MaxPrice);
        Assert.Equal(2, PlotFilterText.Chips(filter, null).Count);
    }

    [Fact]
    public void ClearAllKeepsCycleAndSort()
    {
        var filter = new PlotFilter { Districts = [ResidentialDistrict.Mist], Buyer = BuyerFilter.FreeCompany, Sort = PlotSort.Cheapest, Cycle = PlotCycle.Next };
        PlotFilterText.ClearAll(filter);
        Assert.Empty(filter.Districts);
        Assert.Equal(BuyerFilter.Any, filter.Buyer);
        Assert.Equal(PlotSort.Cheapest, filter.Sort);
        Assert.Equal(PlotCycle.Next, filter.Cycle);
    }
}
