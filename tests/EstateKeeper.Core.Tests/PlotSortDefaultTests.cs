using System.Text.Json;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The Plots list starts with the fewest entries, and a sort the player picked stays.</summary>
public class PlotSortDefaultTests
{
    private static EstateData Saved(PlotSort sort) => new() { PlotFilter = new PlotFilter { Sort = sort } };

    [Fact]
    public void ANewPlayerStartsWithTheFewestEntries()
    {
        var data = new EstateData();
        Assert.Equal(PlotSort.LowestCurrent, data.PlotFilter.Sort);
        Assert.False(PlotSortDefault.Settle(data, presetPicked: false));
        Assert.Equal(PlotSort.LowestCurrent, data.PlotFilter.Sort);
    }

    [Fact]
    public void TheOldDefaultMovesOnceAndBestChanceCanBePickedAgain()
    {
        var data = Saved(PlotSort.BestOdds);
        Assert.True(PlotSortDefault.Settle(data, presetPicked: false));
        Assert.Equal(PlotSort.LowestCurrent, data.PlotFilter.Sort);

        data.PlotFilter.Sort = PlotSort.BestOdds;
        var again = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(data))!;
        Assert.False(PlotSortDefault.Settle(again, presetPicked: false));
        Assert.Equal(PlotSort.BestOdds, again.PlotFilter.Sort);
    }

    [Fact]
    public void ASortThePlayerPickedStays()
    {
        foreach (var sort in Enum.GetValues<PlotSort>().Where(s => s != PlotSort.BestOdds))
        {
            var data = Saved(sort);
            Assert.False(PlotSortDefault.Settle(data, presetPicked: false));
            Assert.Equal(sort, data.PlotFilter.Sort);
        }

        var preset = Saved(PlotSort.BestOdds);
        Assert.False(PlotSortDefault.Settle(preset, presetPicked: true));
        Assert.Equal(PlotSort.BestOdds, preset.PlotFilter.Sort);
    }

    // Newest, Location, Best chance within budget and Least competition vs comparable plots, as stable 0.1.0.864 saved them.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(9)]
    public void ASortThatIsGoneBecomesFewestEntriesWhereverItWasSaved(int gone)
    {
        var json = $$"""
            {
              "PlotFilter": { "Sizes": [1], "Sort": {{gone}} },
              "PlanFilter": { "Sort": {{gone}} },
              "PlotPresets": [{ "Name": "Mine", "Alert": true, "Filter": { "MaxPrice": 5, "Sort": {{gone}} } }, { "Name": "Cheap", "Filter": { "Sort": 1 } }]
            }
            """;
        var data = JsonSerializer.Deserialize<EstateData>(json)!;

        // Also after an older version saved it again, and with a preset picked.
        foreach (var presetPicked in new[] { false, true })
        {
            (data.PlotFilter.Sort, data.PlanFilter.Sort, data.PlotPresets[0].Filter.Sort) = ((PlotSort)gone, (PlotSort)gone, (PlotSort)gone);
            Assert.True(PlotSortDefault.Settle(data, presetPicked));
            Assert.Equal(PlotSort.LowestCurrent, data.PlotFilter.Sort);
            Assert.Equal(PlotSort.LowestCurrent, data.PlanFilter.Sort);
            Assert.Equal(PlotSort.LowestCurrent, data.PlotPresets[0].Filter.Sort);
        }

        // Nothing else about them changes.
        Assert.Single(data.PlotFilter.Sizes);
        Assert.Equal(5, data.PlotPresets[0].Filter.MaxPrice);
        Assert.True(data.PlotPresets[0].Alert);
        Assert.Equal(PlotSort.Cheapest, data.PlotPresets[1].Filter.Sort);
    }

    // The size filter does what this preset did, so Renomaly took it out (2026-12-30). "Small houses" was its name in testing.
    [Theory]
    [InlineData((PlotSort)8)]
    [InlineData(PlotSort.LowestCurrent)]
    public void AListWithThePresetForSmallHousesKeepsItsFilters(PlotSort saved)
    {
        var data = new EstateData { PlotFilter = new PlotFilter { Sizes = [Housing.PlotSize.Small], Buyer = BuyerFilter.Personal, Sort = saved } };
        PlotSortDefault.Settle(data, presetPicked: true);

        Assert.Equal([Housing.PlotSize.Small], data.PlotFilter.Sizes);
        Assert.Equal(BuyerFilter.Personal, data.PlotFilter.Buyer);
        Assert.Equal(PlotSort.LowestCurrent, data.PlotFilter.Sort);
        Assert.Null(PlotPresets.Matching(data.PlotFilter, PlotPresets.All([], data.PlotPresets)));
    }

    [Fact]
    public void APresetThePlayerSavedForSmallHousesStaysTheirs()
    {
        var data = new EstateData();
        var small = new PlotFilter { Sizes = [Housing.PlotSize.Small], Buyer = BuyerFilter.Personal, Sort = (PlotSort)8 };
        Assert.True(PlotPresets.Save(data.PlotPresets, "Affordable small houses", small, DateTimeOffset.UnixEpoch));
        PlotSortDefault.Settle(data, presetPicked: true);

        var mine = Assert.Single(PlotPresets.All([], data.PlotPresets), p => p.Kind == PresetKind.Saved);
        Assert.Equal("Affordable small houses", mine.Name);
        Assert.True(mine.Alert);
        Assert.Equal([Housing.PlotSize.Small], mine.Filter.Sizes);
    }

    [Fact]
    public void TheSortsKeepTheirSavedNumbers()
    {
        Assert.Equal(
            [(PlotSort.BestOdds, 0), (PlotSort.Cheapest, 1), (PlotSort.LowestProjected, 4), (PlotSort.LowestCurrent, 5), (PlotSort.LowestHistorical, 6), (PlotSort.HighestConfidence, 7), (PlotSort.Relocation, 10)],
            Enum.GetValues<PlotSort>().Select(s => (s, (int)s)));
    }
}
