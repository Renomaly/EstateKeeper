using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LiveDataTests
{
    // Shape from the PaissaDB README's WorldDetail / DistrictDetail / OpenPlotDetail schemas.
    private const string WorldJson = """
    {
      "id": 73, "name": "Adamantoise", "num_open_plots": 2, "oldest_plot_time": 1765000000.5,
      "districts": [
        { "id": 340, "name": "The Lavender Beds", "num_open_plots": 1, "oldest_plot_time": 1765000000.5,
          "open_plots": [
            { "world_id": 73, "district_id": 340, "ward_number": 13, "plot_number": 26, "size": 2, "price": 44800000,
              "last_updated_time": 1765250000.25, "first_seen_time": 1765000000.5,
              "est_time_open_min": 0, "est_time_open_max": 0,
              "purchase_system": 7, "lotto_entries": 11, "lotto_phase": 1, "lotto_phase_until": 1765551540 } ] },
        { "id": 339, "name": "Mist", "num_open_plots": 1, "oldest_plot_time": 1765000000.5,
          "open_plots": [
            { "world_id": 73, "district_id": 339, "ward_number": 0, "plot_number": 0, "size": 0, "price": 3000000,
              "last_updated_time": 1765250000, "first_seen_time": 1765200000,
              "est_time_open_min": 0, "est_time_open_max": 0,
              "purchase_system": 2, "lotto_entries": null, "lotto_phase": null, "lotto_phase_until": null } ] },
        { "id": 999, "name": "Somewhere New", "num_open_plots": 0, "oldest_plot_time": 0, "open_plots": [] }
      ]
    }
    """;

    private static readonly DateTimeOffset Fetched = new(2026, 12, 9, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void MapsPaissaWorldToOneBasedPlots()
    {
        var live = PaissaMapping.ToLive(PaissaJson.ParseWorld(WorldJson), Fetched);

        Assert.Equal("Adamantoise", live.World);
        Assert.Equal(2, live.Plots.Count);

        var beds = live.Plots.Single(p => p.District == ResidentialDistrict.LavenderBeds);
        Assert.Equal(14, beds.Ward);
        Assert.Equal(27, beds.Plot);
        Assert.Equal(PlotSize.Large, beds.Size);
        Assert.True(beds.IsLottery);
        Assert.True(beds.AllowsFreeCompany);
        Assert.True(beds.AllowsPersonal);
        Assert.Equal(11, beds.Entries);
        Assert.Equal(LottoPhase.Entry, beds.Phase);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1765551540), beds.PhaseUntil);

        var mist = live.Plots.Single(p => p.District == ResidentialDistrict.Mist);
        Assert.Equal((1, 1), (mist.Ward, mist.Plot));
        Assert.False(mist.IsLottery);
        Assert.False(mist.AllowsPersonal);
        Assert.Null(mist.Entries);
        Assert.Equal(LottoPhase.Unknown, mist.Phase);
    }

    [Theory]
    [InlineData(0, false, 1.0)]
    [InlineData(9, false, 0.1)]
    [InlineData(10, true, 0.1)]
    [InlineData(0, true, 1.0)]
    public void NowOdds(int entries, bool includesYou, double expected)
    {
        Assert.Equal(expected, EstateKeeper.Core.Planning.LotteryOdds.Chance(includesYou ? entries - 1 : entries, 1), 6);
    }

    [Fact]
    public void AtLeastOneCombinesIndependentPlots()
    {
        Assert.Equal(0.75, EstateKeeper.Core.Planning.LotteryOdds.AtLeastOne([0.5, 0.5]), 6);
        Assert.Equal(0, EstateKeeper.Core.Planning.LotteryOdds.AtLeastOne([]), 6);
    }

    [Theory]
    [InlineData(0, false, "Currently uncontested")]
    [InlineData(1, true, "Currently uncontested")]
    [InlineData(11, false, "1 in 12 (8.3%)")]
    [InlineData(12, true, "1 in 12 (8.3%)")]
    [InlineData(400, false, "1 in 401 (0.2%)")]
    [InlineData(5000, false, "1 in 5001 (<0.1%)")]
    public void DescribesOdds(int entries, bool includesYou, string expected)
    {
        Assert.Equal(expected, EstateKeeper.Core.Planning.OddsFormat.OneIn(entries, includesYou));
    }

    [Fact]
    public void FilterMatchesDistrictSizePriceBuyerAndPhase()
    {
        var live = PaissaMapping.ToLive(PaissaJson.ParseWorld(WorldJson), Fetched);
        var beds = live.Plots.Single(p => p.District == ResidentialDistrict.LavenderBeds);
        var mist = live.Plots.Single(p => p.District == ResidentialDistrict.Mist);

        Assert.True(new PlotFilter().Matches(beds));
        Assert.True(new PlotFilter().Matches(mist));
        Assert.False(new PlotFilter { Buyer = BuyerFilter.Personal }.Matches(mist));
        Assert.False(new PlotFilter { MaxPrice = 40_000_000 }.Matches(beds));
        Assert.False(new PlotFilter { Sizes = [PlotSize.Small] }.Matches(beds));
        Assert.True(new PlotFilter { Districts = [ResidentialDistrict.Mist] }.Matches(mist));

        beds.Phase = LottoPhase.Results;
        Assert.False(new PlotFilter().Matches(beds));
        Assert.True(new PlotFilter { EnterableOnly = false }.Matches(beds));
    }
}
