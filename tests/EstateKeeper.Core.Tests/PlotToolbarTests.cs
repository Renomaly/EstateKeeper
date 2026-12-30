using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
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
    public void BrowseCyclesFollowResolvedAvailability()
    {
        var clock = new LotteryClock();
        var entry = new DateTimeOffset(2026, 12, 19, 4, 0, 0, TimeSpan.Zero);
        var results = new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
        var cycleEnd = new DateTimeOffset(2026, 12, 25, 15, 0, 0, TimeSpan.Zero);
        var lastCycleEnd = new DateTimeOffset(2026, 12, 16, 15, 0, 0, TimeSpan.Zero);
        var entriesClose = new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);
        LivePlot Lottery(int number, LottoPhase phase, DateTimeOffset until, int? entries, DateTimeOffset seen)
        {
            var plot = At(ResidentialDistrict.Mist, 1, number);
            plot.IsLottery = true;
            plot.Phase = phase;
            plot.PhaseUntil = until;
            plot.Entries = entries;
            plot.FirstSeen = seen;
            plot.LastUpdated = seen;
            return plot;
        }

        var open = Lottery(1, LottoPhase.Entry, entriesClose, 30, entry.AddHours(-5));
        var won = Lottery(2, LottoPhase.Results, lastCycleEnd, 12, lastCycleEnd.AddDays(-2));
        var relisted = Lottery(3, LottoPhase.Unavailable, lastCycleEnd, null, lastCycleEnd.AddDays(-3));
        var upcoming = Lottery(4, LottoPhase.Unavailable, cycleEnd, null, entry.AddHours(-2));
        var plots = new[] { open, won, relisted, upcoming };
        var filter = new PlotFilter();

        // Unconfirmed plots show in the cycle they'd belong to by default, so nobody misses a plot taking entries
        // (Renomaly, 2026-12-19). That isn't a filter.
        Assert.False(filter.HasFilters);
        Assert.Equal([open, won, relisted], plots.Where(p => filter.MatchesBrowse(p, clock, entry)));
        filter.Cycle = PlotCycle.Next;
        Assert.Equal([upcoming], plots.Where(p => filter.MatchesBrowse(p, clock, entry)));
        filter.Cycle = PlotCycle.All;
        Assert.Equal(4, plots.Count(p => filter.MatchesBrowse(p, clock, entry)));

        // Hiding them is the optional filter, with a chip; All still lists them.
        filter.HideUnconfirmed = true;
        Assert.Equal(4, plots.Count(p => filter.MatchesBrowse(p, clock, entry)));
        filter.Cycle = PlotCycle.This;
        Assert.True(filter.HasFilters);
        Assert.Equal(1, filter.ExtraFilterCount);
        Assert.Equal([open, relisted], plots.Where(p => filter.MatchesBrowse(p, clock, entry)));
        Assert.Contains(PlotFilterText.Chips(filter, null), c => c.Kind == FilterChipKind.Unconfirmed);
        PlotFilterText.Remove(filter, FilterChipKind.Unconfirmed);
        Assert.False(filter.HideUnconfirmed);
        Assert.Contains(won, plots.Where(p => filter.MatchesBrowse(p, clock, entry)));

        // Results period: the plot scanned while entries were open is in the draw; the rest wait for the next one.
        Assert.Equal([open], plots.Where(p => filter.MatchesBrowse(p, clock, results)));
        filter.Cycle = PlotCycle.Next;
        Assert.Contains(upcoming, plots.Where(p => filter.MatchesBrowse(p, clock, results)));
        Assert.Contains(won, plots.Where(p => filter.MatchesBrowse(p, clock, results)));
        filter.HideUnconfirmed = true;
        Assert.DoesNotContain(won, plots.Where(p => filter.MatchesBrowse(p, clock, results)));
        filter.HideUnconfirmed = false;

        filter.Cycle = PlotCycle.This;
        filter.Sizes = [PlotSize.Large];
        Assert.False(filter.MatchesBrowse(open, clock, entry));
    }

    /// <summary>"Show me plots with less than 3 bids" (Renomaly, 2026-12-27).</summary>
    [Fact]
    public void PlotsCanBeListedByTheirEntries()
    {
        var plots = new int?[] { 0, 2, 3, null }.Select((n, i) => new LivePlot { World = "Adamantoise", Ward = 1, Plot = i + 1, Entries = n }).ToList();
        var filter = new PlotFilter { FewerThan = 3, EnterableOnly = false };
        Assert.True(filter.HasFilters);
        Assert.Equal(1, filter.ExtraFilterCount);
        Assert.Equal([1, 2], plots.Where(filter.Matches).Select(p => p.Plot));
        Assert.Equal("Fewer than 3 entries", Assert.Single(PlotFilterText.Chips(filter, null)).Value);

        var copy = filter.Clone();
        Assert.True(copy.SameAs(filter));
        copy.FewerThan = 1;
        Assert.False(copy.SameAs(filter));
        Assert.Equal([1], plots.Where(copy.Matches).Select(p => p.Plot));
        Assert.Equal("No entries", Assert.Single(PlotFilterText.Chips(copy, null)).Value);
        filter.CopyFrom(copy);
        Assert.Equal(1, filter.FewerThan);

        PlotFilterText.Remove(filter, FilterChipKind.FewerThan);
        Assert.Equal(0, filter.FewerThan);
        Assert.Equal(4, plots.Count(filter.Matches));
        copy.Reset();
        Assert.False(copy.HasFilters);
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
