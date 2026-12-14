using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The Browse toolbar: search box, reset and presets.</summary>
public class PlotToolbarTests
{
    private static LivePlot At(ResidentialDistrict district, int ward, int plot) =>
        new() { World = "Adamantoise", District = district, Ward = ward, Plot = plot, Size = PlotSize.Small, AllowsPersonal = true };

    [Theory]
    [InlineData("", true)]
    [InlineData("11", true)]
    [InlineData("26", true)]
    [InlineData("11 26", true)]
    [InlineData("W11 P26", true)]
    [InlineData("w11p26", true)]
    [InlineData("ward 11, plot 26", true)]
    [InlineData("goblet 11", true)]
    [InlineData("gob", true)]
    [InlineData("mist", false)]
    [InlineData("12", false)]
    [InlineData("26 11", false)]
    [InlineData("p11", false)]
    [InlineData("zzz", false)]
    public void SearchFindsWardAndPlot(string text, bool matches)
    {
        Assert.Equal(matches, PlotSearch.Parse(text).Matches(At(ResidentialDistrict.Goblet, 11, 26)));
    }

    [Fact]
    public void SearchNamesTwoWordDistricts()
    {
        var search = PlotSearch.Parse("lavender beds 5");
        Assert.True(search.Matches(At(ResidentialDistrict.LavenderBeds, 5, 1)));
        Assert.True(search.Matches(At(ResidentialDistrict.LavenderBeds, 2, 5)));
        Assert.False(search.Matches(At(ResidentialDistrict.Mist, 5, 1)));
        Assert.True(PlotSearch.Parse("  ").IsEmpty);
    }

    [Fact]
    public void ResetKeepsTheSort()
    {
        var filter = new PlotFilter { Sizes = [PlotSize.Large], Buyer = BuyerFilter.FreeCompany, MaxPrice = 5, EnterableOnly = false, Sort = PlotSort.Cheapest };
        Assert.True(filter.HasFilters);
        Assert.Equal(1, filter.ExtraFilterCount);
        filter.Reset();
        Assert.False(filter.HasFilters);
        Assert.Equal(PlotCycle.This, filter.Cycle);
        Assert.Equal(PlotSort.Cheapest, filter.Sort);
    }

    [Fact]
    public void CycleChipsSplitPlotsByLotteryPeriod()
    {
        var open = At(ResidentialDistrict.Mist, 1, 1);
        open.IsLottery = true;
        open.Phase = LottoPhase.Entry;
        var later = At(ResidentialDistrict.Mist, 1, 2);
        later.IsLottery = true;
        later.Phase = LottoPhase.Unavailable;
        var filter = new PlotFilter();
        Assert.Equal(PlotCycle.This, filter.Cycle);
        Assert.True(filter.Matches(open));
        Assert.False(filter.Matches(later));
        filter.Cycle = PlotCycle.Next;
        Assert.True(filter.HasFilters);
        Assert.False(filter.Matches(open));
        Assert.True(filter.Matches(later));
        filter.Cycle = PlotCycle.All;
        Assert.True(filter.Matches(open) && filter.Matches(later));
    }

    [Fact]
    public void ThisCycleInBrowseHoldsPlotsBeingDrawnDuringResults()
    {
        var drawn = At(ResidentialDistrict.Mist, 1, 3);
        drawn.IsLottery = true;
        drawn.Phase = LottoPhase.Results;
        var filter = new PlotFilter();
        Assert.True(filter.MatchesBrowse(drawn));
        Assert.False(filter.Matches(drawn));
        filter.Sizes = [PlotSize.Large];
        Assert.False(filter.MatchesBrowse(drawn));
        filter.Sizes = [];
        filter.Cycle = PlotCycle.Next;
        Assert.False(filter.MatchesBrowse(drawn));
        Assert.Equal(PlotCycle.Next, filter.Cycle);
    }

    [Fact]
    public void PresetsApplyAndAreRecognised()
    {
        var goal = new Budget { Name = "Dream FC house", Size = PlotSize.Large, Buyer = BuyerType.FreeCompany, GoalGil = 50_000_000 };
        var saved = new List<PlotPreset>();
        Assert.False(PlotPresets.Save(saved, "  ", new PlotFilter()));

        var mine = new PlotFilter { Districts = [ResidentialDistrict.Goblet, ResidentialDistrict.Shirogane], Sort = PlotSort.Cheapest };
        Assert.True(PlotPresets.Save(saved, "Desert and sakura", mine));
        mine.Districts.Clear();
        Assert.Equal(2, saved[0].Filter.Districts.Count);

        var all = PlotPresets.All([goal], saved);
        Assert.Equal(["Affordable small houses", "Large FC houses", "Best winning odds", "Dream FC house", "Desert and sakura"], all.Select(p => p.Name));
        Assert.Equal(PresetKind.Goal, all[3].Kind);
        Assert.Equal(50_000_000, all[3].Filter.MaxPrice);

        var current = new PlotFilter();
        current.CopyFrom(all[1].Filter);
        Assert.Same(all[1], PlotPresets.Matching(current, all));
        current.Districts = [ResidentialDistrict.Shirogane, ResidentialDistrict.Goblet];
        current.CopyFrom(all[4].Filter);
        current.Districts.Reverse();
        Assert.Same(all[4], PlotPresets.Matching(current, all));
        current.MaxPrice = 1;
        Assert.Null(PlotPresets.Matching(current, all));

        // Saving under an existing name replaces it.
        PlotPresets.Save(saved, "desert and sakura", new PlotFilter());
        Assert.Single(saved);
    }
}
