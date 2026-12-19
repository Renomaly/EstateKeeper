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
    public void BrowseCyclesCountLikeXivHousing()
    {
        var now = new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);
        LivePlot Lottery(int number, LottoPhase phase, DateTimeOffset? until)
        {
            var plot = At(ResidentialDistrict.Mist, 1, number);
            plot.IsLottery = true;
            plot.Phase = phase;
            plot.PhaseUntil = until;
            return plot;
        }

        var drawn = Lottery(1, LottoPhase.Results, now.AddDays(2));
        var staleEntry = Lottery(2, LottoPhase.Entry, now.AddDays(-2));
        var unavailable = Lottery(3, LottoPhase.Unavailable, now.AddDays(2));
        var unknown = Lottery(4, LottoPhase.Unknown, null);
        var plots = new[] { drawn, staleEntry, unavailable, unknown };
        var filter = new PlotFilter();

        // Results period: only the draw is this cycle; everything else relists.
        Assert.Equal([drawn], plots.Where(p => filter.MatchesBrowse(p, now, resultsPeriod: true)));
        filter.Cycle = PlotCycle.Next;
        Assert.Equal([staleEntry, unavailable, unknown], plots.Where(p => filter.MatchesBrowse(p, now, resultsPeriod: true)));
        filter.Cycle = PlotCycle.All;
        Assert.Equal(4, plots.Count(p => filter.MatchesBrowse(p, now, resultsPeriod: true)));

        // A plot last scanned during the entry period that just closed is in this draw too.
        var closed = now.AddDays(-1);
        var justClosed = Lottery(7, LottoPhase.Entry, closed.AddMinutes(-3));
        filter.Cycle = PlotCycle.This;
        Assert.True(filter.MatchesBrowse(justClosed, now, resultsPeriod: true, entriesClosedAt: closed));
        Assert.False(filter.MatchesBrowse(staleEntry, now, resultsPeriod: true, entriesClosedAt: now.AddDays(-9)));
        filter.Cycle = PlotCycle.Next;
        Assert.False(filter.MatchesBrowse(justClosed, now, resultsPeriod: true, entriesClosedAt: closed));

        // Entry period: plots whose recorded phase ended are open again; unavailable ones wait.
        var open = Lottery(5, LottoPhase.Entry, now.AddDays(2));
        var oldResult = Lottery(6, LottoPhase.Results, now.AddDays(-1));
        filter.Cycle = PlotCycle.This;
        Assert.True(filter.MatchesBrowse(open, now, resultsPeriod: false));
        Assert.True(filter.MatchesBrowse(oldResult, now, resultsPeriod: false));
        Assert.False(filter.MatchesBrowse(unavailable, now, resultsPeriod: false));
        filter.Sizes = [PlotSize.Large];
        Assert.False(filter.MatchesBrowse(open, now, resultsPeriod: false));
    }

    [Fact]
    public void PlotsWonInAnEarlierDrawShowOnlyUnderAll()
    {
        var now = new DateTimeOffset(2026, 12, 19, 4, 0, 0, TimeSpan.Zero);
        LivePlot Lottery(int number, LottoPhase phase, DateTimeOffset until, int? entries)
        {
            var plot = At(ResidentialDistrict.Mist, 1, number);
            plot.IsLottery = true;
            plot.Phase = phase;
            plot.PhaseUntil = until;
            plot.Entries = entries;
            return plot;
        }

        // Entry period: last seen in the draw that ended on 16 Dec, not scanned since.
        var wonResult = Lottery(1, LottoPhase.Results, now.AddDays(-3), 12);
        var wonEntry = Lottery(2, LottoPhase.Entry, now.AddDays(-7), 4);
        var emptyResult = Lottery(3, LottoPhase.Results, now.AddDays(-3), 0);
        var relisted = Lottery(4, LottoPhase.Unavailable, now.AddDays(-3), null);
        var open = Lottery(5, LottoPhase.Entry, now.AddDays(2), 30);
        var plots = new[] { wonResult, wonEntry, emptyResult, relisted, open };
        var filter = new PlotFilter();

        Assert.Equal([emptyResult, relisted, open], plots.Where(p => filter.MatchesBrowse(p, now, resultsPeriod: false)));
        filter.Cycle = PlotCycle.Next;
        Assert.DoesNotContain(plots, p => filter.MatchesBrowse(p, now, resultsPeriod: false));
        filter.Cycle = PlotCycle.All;
        Assert.Equal(5, plots.Count(p => filter.MatchesBrowse(p, now, resultsPeriod: true)));

        // Results period: the current draw stays in This cycle; an older winner is in neither.
        var closed = now.AddDays(-1);
        var drawing = Lottery(6, LottoPhase.Entry, closed, 9);
        var olderWinner = Lottery(7, LottoPhase.Results, now.AddDays(-5), 9);
        filter.Cycle = PlotCycle.This;
        Assert.True(filter.MatchesBrowse(drawing, now, resultsPeriod: true, entriesClosedAt: closed));
        Assert.False(filter.MatchesBrowse(olderWinner, now, resultsPeriod: true, entriesClosedAt: closed));
        filter.Cycle = PlotCycle.Next;
        Assert.False(filter.MatchesBrowse(olderWinner, now, resultsPeriod: true, entriesClosedAt: closed));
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
