using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class DemandModelTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(400));
    private static readonly DateTimeOffset Now = Cycle.EndsAt;

    private static DateTimeOffset Ago(int cycles) => Clock.CycleAt(Cycle.EntryStartsAt.AddDays(-9 * cycles)).EntryStartsAt;

    private static CycleOutcome Outcome(int final, int plot = 1, int ward = 1, int cyclesAgo = 1, string world = "Alpha", string dc = "North",
        ResidentialDistrict district = ResidentialDistrict.Mist, PlotSize size = PlotSize.Large, bool personal = true, bool fc = false, long price = 40_000_000) => new()
    {
        World = world,
        DataCenter = dc,
        District = district,
        Ward = ward,
        Plot = plot,
        Size = size,
        Personal = personal,
        FreeCompany = fc,
        Price = price,
        CycleStart = Ago(cyclesAgo),
        Status = OutcomeStatus.Confirmed,
        ConfirmedEntries = final,
    };

    private static DemandModel Model(IEnumerable<CycleOutcome> outcomes, PredictionSettings? settings = null) =>
        new(new LotteryHistoryData { Outcomes = outcomes.ToList() }, Clock, Now, settings);

    private static PlotTraits Target(int plot = 1, int ward = 1, string world = "Alpha", ResidentialDistrict district = ResidentialDistrict.Mist,
        PlotSize size = PlotSize.Large, bool personal = true, bool fc = false) => new(world, district, ward, plot, size, personal, fc, 40_000_000);

    // Ten other large personal plots in the same district that usually end around 10.
    private static IEnumerable<CycleOutcome> Neighbourhood(int final = 10) =>
        Enumerable.Range(1, 10).Select(i => Outcome(final, plot: 10 + i, ward: 2));

    [Fact]
    public void NewlyInstalledUsersGetNoInventedHistory()
    {
        var model = Model([]);
        Assert.False(model.HasHistory);
        Assert.Null(model.Estimate(Target()));
        Assert.Equal(Popularity.Unknown, model.PopularityOf(Target()));

        // The projection falls back to the built-in growth guess, without claiming it learned anything.
        var projection = new EntryProjection(new LotteryHistoryData(), Clock, Now);
        var projected = projection.Project(10, 0.05, Target())!;
        Assert.False(projected.Learned);
        Assert.Equal(string.Empty, projected.Basis);
    }

    [Fact]
    public void OnePastLotteryNudgesButNeverDecides()
    {
        var one = Model([.. Neighbourhood(), Outcome(60, plot: 1, ward: 5)]).Estimate(Target(ward: 5))!;
        Assert.InRange(one.Typical, 15, 45);
        Assert.Contains("this plot", one.Basis, StringComparison.Ordinal);

        // More of the plot's own history moves the estimate further its way.
        var five = Model([.. Neighbourhood(), .. Enumerable.Range(1, 5).Select(c => Outcome(60, plot: 1, ward: 5, cyclesAgo: c))]).Estimate(Target(ward: 5))!;
        Assert.True(five.Typical > one.Typical, $"{five.Typical} vs {one.Typical}");
        Assert.True(five.Typical > 40, five.Typical.ToString());
        Assert.True(Influence(five, DemandLayer.Plot) > Influence(one, DemandLayer.Plot));
    }

    [Fact]
    public void LearnsTheSameSpotFromOtherWards()
    {
        // Plot 7 draws crowds in every ward; its neighbours don't.
        var outcomes = Neighbourhood().Concat(Enumerable.Range(1, 6).Select(w => Outcome(50, plot: 7, ward: w))).ToList();
        var estimate = Model(outcomes).Estimate(Target(plot: 7, ward: 20))!;
        Assert.True(estimate.Typical > 30, estimate.Typical.ToString());
        Assert.Equal(6, Lotteries(estimate, DemandLayer.EquivalentPlots));
        Assert.Contains("same spot", estimate.Basis, StringComparison.Ordinal);

        // The matching plot in the subdivision (37) learns from it too, once both sizes agree.
        var model = Model(outcomes.Append(Outcome(10, plot: 37, ward: 9)));
        Assert.True(model.DivisionsMatch(ResidentialDistrict.Mist, 37));
        Assert.Equal(7, Lotteries(model.Estimate(Target(plot: 37, ward: 20))!, DemandLayer.EquivalentPlots));
    }

    [Fact]
    public void UnverifiedPlotMappingsAreNotUsed()
    {
        // Plot 7 has been seen as two different sizes, so "plot 7 in another ward" can't be trusted to be the same spot.
        var outcomes = Neighbourhood().Concat(Enumerable.Range(1, 6).Select(w => Outcome(50, plot: 7, ward: w))).Append(Outcome(3, plot: 7, ward: 8, size: PlotSize.Small)).ToList();
        var model = Model(outcomes);
        Assert.False(model.DivisionsMatch(ResidentialDistrict.Mist, 7));
        var estimate = model.Estimate(Target(plot: 7, ward: 20))!;
        Assert.Equal(0, Lotteries(estimate, DemandLayer.EquivalentPlots));
        Assert.Equal(16, Lotteries(estimate, DemandLayer.Comparable));
    }

    [Fact]
    public void UsesTheDataCentreWhenTheWorldHasNoHistory()
    {
        var outcomes = Enumerable.Range(1, 8).Select(i => Outcome(30, plot: i, world: "Beta", dc: "North"))
            .Concat(Enumerable.Range(1, 8).Select(i => Outcome(3, plot: i, world: "Gamma", dc: "South")))
            .Append(Outcome(1, plot: 1, world: "Alpha", dc: "North", district: ResidentialDistrict.Goblet, size: PlotSize.Small))
            .ToList();
        var estimate = Model(outcomes).Estimate(Target(plot: 9, ward: 9, world: "Alpha"))!;

        Assert.Equal(8, Lotteries(estimate, DemandLayer.DataCentre));
        Assert.Equal(9, Lotteries(estimate, DemandLayer.Global));
        Assert.True(Influence(estimate, DemandLayer.DataCentre) > Influence(estimate, DemandLayer.Global));
        Assert.True(estimate.Typical > 12, estimate.Typical.ToString());
        Assert.Contains("data centre", estimate.Basis, StringComparison.Ordinal);
    }

    [Fact]
    public void WorldLevelDemandIsKeptApartFromOtherWorlds()
    {
        // Same data centre, but this world's own large personal plots (in another district) are quiet.
        var outcomes = Enumerable.Range(1, 8).Select(i => Outcome(40, plot: i, world: "Beta"))
            .Concat(Enumerable.Range(1, 8).Select(i => Outcome(4, plot: i, district: ResidentialDistrict.Goblet)))
            .ToList();
        var estimate = Model(outcomes).Estimate(Target(plot: 9))!;
        Assert.Equal(8, Lotteries(estimate, DemandLayer.World));
        Assert.True(estimate.Typical < 15, estimate.Typical.ToString());
    }

    [Fact]
    public void BuyerCategoriesAndSizesAreComparedOnlyWithTheirOwnKind()
    {
        // Large personal plots range from quiet to very busy; small FC plots are all quiet.
        var outcomes = Enumerable.Range(1, 10).Select(i => Outcome(i * 5, plot: i))
            .Concat(Enumerable.Range(1, 10).Select(i => Outcome(2, plot: 30 + i, ward: 3, size: PlotSize.Small, personal: false, fc: true)))
            .ToList();
        var model = Model(outcomes);

        var busiest = model.Estimate(Target(plot: 10))!;
        Assert.Equal(0, busiest.Layers.Where(l => l.Layer != DemandLayer.Global).Sum(l => l.Lotteries) - 10);
        Assert.True(model.PopularityOf(Target(plot: 10)) >= Popularity.Popular);
        Assert.True(model.PopularityOf(Target(plot: 1)) <= Popularity.Quiet);

        // A small FC plot with 2 entries is ordinary for its kind, even though 2 is far below every large plot.
        Assert.Equal(Popularity.Average, model.PopularityOf(Target(plot: 31, ward: 3, size: PlotSize.Small, personal: false, fc: true)));
    }

    [Fact]
    public void ConflictingHistoryWidensTheRange()
    {
        var steady = Model([.. Neighbourhood(20), Outcome(20, cyclesAgo: 1), Outcome(20, cyclesAgo: 2), Outcome(20, cyclesAgo: 3)]).Estimate(Target())!;
        var mixed = Model([.. Neighbourhood(20), Outcome(3, cyclesAgo: 1), Outcome(60, cyclesAgo: 2), Outcome(5, cyclesAgo: 3)]).Estimate(Target())!;
        Assert.True(mixed.High / Math.Max(1, mixed.Low) > steady.High / Math.Max(1, steady.Low));
    }

    [Fact]
    public void OneUnusuallyCompetitiveLotteryIsDownWeighted()
    {
        var outcomes = Neighbourhood().Concat(Enumerable.Range(1, 5).Select(c => Outcome(c == 3 ? 400 : 10, cyclesAgo: c)));
        var estimate = Model(outcomes).Estimate(Target())!;
        Assert.InRange(estimate.Typical, 8, 20);
    }

    [Fact]
    public void RecentLotteriesCountForMore()
    {
        // Busy two years ago, quiet lately.
        var outcomes = Neighbourhood(20).Concat([Outcome(60, cyclesAgo: 80), Outcome(60, cyclesAgo: 81), Outcome(5, cyclesAgo: 1), Outcome(5, cyclesAgo: 2)]).ToList();
        var withDecay = Model(outcomes).Estimate(Target())!;
        var noDecay = Model(outcomes, new PredictionSettings { HalfLifeDays = 1e9 }).Estimate(Target())!;
        Assert.True(withDecay.Typical < noDecay.Typical, $"{withDecay.Typical} vs {noDecay.Typical}");

        // Old history is kept, not dropped: a plot only seen long ago still has an estimate.
        Assert.NotNull(Model([Outcome(60, cyclesAgo: 80)]).Estimate(Target()));

        // A housing system change makes older lotteries matter less again.
        var changed = Model(outcomes, new PredictionSettings { SystemChanges = [Ago(40)] }).Estimate(Target())!;
        Assert.True(changed.Typical < withDecay.Typical, $"{changed.Typical} vs {withDecay.Typical}");
    }

    [Fact]
    public void SparseOrMissingLayersGiveLowConfidence()
    {
        // Only a different kind of plot, elsewhere: an estimate exists but carries little weight.
        var sparse = Model([Outcome(3, plot: 1, world: "Gamma", dc: "South", size: PlotSize.Small)]).Estimate(Target())!;
        Assert.True(sparse.Confidence < 0.2, sparse.Confidence.ToString());
        Assert.Equal("all plots seen", sparse.Basis);

        var rich = Model([.. Neighbourhood(), .. Enumerable.Range(1, 4).Select(c => Outcome(10, cyclesAgo: c))]).Estimate(Target())!;
        Assert.True(rich.Confidence > 0.8, rich.Confidence.ToString());

        // With so little to go on, the projection stays close to the growth guess.
        var projection = new EntryProjection(new LotteryHistoryData { Outcomes = [Outcome(3, plot: 1, world: "Gamma", dc: "South", size: PlotSize.Small)] }, Clock, Now);
        var guessOnly = new EntryProjection(new LotteryHistoryData(), Clock, Now).Project(10, 0.5)!.Likely;
        Assert.InRange(projection.Project(10, 0.5, Target())!.Likely, guessOnly - 2, guessOnly + 1);
        Assert.Null(projection.Project(0, 0.3, Target()));
    }

    [Fact]
    public void EachLotteryCountsInExactlyOneLayer()
    {
        var outcomes = Neighbourhood()
            .Concat(Enumerable.Range(1, 4).Select(w => Outcome(30, plot: 7, ward: w)))
            .Concat([Outcome(12, plot: 7, ward: 20), Outcome(8, world: "Beta"), Outcome(2, world: "Gamma", dc: "South", size: PlotSize.Small)])
            .ToList();

        // The same lottery stored twice is still one lottery.
        outcomes.Add(Outcome(12, plot: 7, ward: 20));
        var estimate = Model(outcomes).Estimate(Target(plot: 7, ward: 20))!;
        Assert.Equal(17, estimate.Layers.Sum(l => l.Lotteries));
        Assert.Equal(1, Lotteries(estimate, DemandLayer.Plot));
        Assert.Equal(4, Lotteries(estimate, DemandLayer.EquivalentPlots));
        Assert.Equal(10, Lotteries(estimate, DemandLayer.Comparable));
        Assert.Equal(1, Lotteries(estimate, DemandLayer.DataCentre));
        Assert.Equal(1, Lotteries(estimate, DemandLayer.Global));
        Assert.InRange(estimate.Layers.Sum(l => l.Influence), 0.99, 1.01);
    }

    [Fact]
    public void RecordsUnsuccessfulAndUnclaimedLotteries()
    {
        // Entered 3 cycles ago but back up next period (unclaimed), then nobody entered twice in a row.
        var outcomes = new[] { Outcome(6, cyclesAgo: 4), Outcome(9, cyclesAgo: 3), Outcome(0, cyclesAgo: 2), Outcome(0, cyclesAgo: 1) };
        var estimate = Model([.. Neighbourhood(), .. outcomes]).Estimate(Target())!;
        Assert.Equal(new PlotRecord(4, 2, 2, 4), estimate.History);

        // A run of unsold periods pulls the estimate down, but doesn't count as many independent signals.
        Assert.True(estimate.Typical < 10, estimate.Typical.ToString());
        Assert.True(estimate.Typical > 2, estimate.Typical.ToString());
    }

    private static int Lotteries(DemandEstimate estimate, DemandLayer layer) => estimate.Layers.FirstOrDefault(l => l.Layer == layer)?.Lotteries ?? 0;

    private static double Influence(DemandEstimate estimate, DemandLayer layer) => estimate.Layers.FirstOrDefault(l => l.Layer == layer)?.Influence ?? 0;
}
