using System.Diagnostics;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Phase 8: speed-ups must not change results, and large histories must stay workable.</summary>
public partial class OutlookTests
{
    // Several worlds on two data centres, every size and buyer mix, 13 periods: a realistic few months of data.
    private static Builder LargeHistory(int worlds, int plotsPerWorld, int periods, int seed = 1)
    {
        var b = new Builder();
        var rnd = new Random(seed);
        for (var w = 0; w < worlds; w++)
        {
            for (var i = 0; i < plotsPerWorld; i++)
            {
                var p = new PlotTraits($"World{w}", (ResidentialDistrict)(i % 5), 1 + (i / 60), 1 + (i % 60), (PlotSize)(i % 3), i % 4 != 2, i % 4 != 1, 3_000_000L * (1 + (i % 3)));
                b.Periods(p, 3 + rnd.Next(60), rnd.Next(2) == 0 ? Normal : LateRush, periods: periods);
                b.Now(p, (60, 2 + rnd.Next(20)));
            }
        }

        foreach (var o in b.Data.Observations.Concat<object>(b.Data.Outcomes))
        {
            switch (o)
            {
                case LotteryObservation obs:
                    obs.DataCenter = obs.World.EndsWith('0') || obs.World.EndsWith('1') ? "North" : "South";
                    break;
                case CycleOutcome outcome:
                    outcome.DataCenter = outcome.World.EndsWith('0') || outcome.World.EndsWith('1') ? "North" : "South";
                    break;
            }
        }

        return b;
    }

    [Fact]
    public void SharedLayersGiveTheSameEstimatesAsAFullScan()
    {
        var b = LargeHistory(worlds: 4, plotsPerWorld: 40, periods: 4);
        var now = Left(30);
        var fast = new DemandModel(b.Data, Clock, now);
        var full = new DemandModel(b.Data, Clock, now, new PredictionSettings { ShareBroadLayers = false });
        var plots = b.Data.Outcomes.GroupBy(o => o.Key with { CycleStart = default }).Select(g => g.First()).ToList();
        Assert.True(plots.Count >= 150);
        foreach (var o in plots)
        {
            foreach (var price in new long?[] { o.Price, null, 9_000_000 })
            {
                var traits = new PlotTraits(o.World, o.District, o.Ward, o.Plot, o.Size, o.Personal ?? false, o.FreeCompany ?? false, price);
                var a = fast.Estimate(traits)!;
                var c = full.Estimate(traits)!;
                Assert.Equal(c.Typical, a.Typical, 6);
                Assert.Equal(c.Low, a.Low, 6);
                Assert.Equal(c.High, a.High, 6);
                Assert.Equal(c.Confidence, a.Confidence, 9);
                Assert.Equal(c.Basis, a.Basis);
                Assert.Equal(c.Newest, a.Newest);
                Assert.Equal(c.Layers.Select(l => (l.Layer, l.Lotteries, l.EffectiveSamples)), a.Layers.Select(l => (l.Layer, l.Lotteries, l.EffectiveSamples)));
                Assert.Equal(full.PopularityOf(traits), fast.PopularityOf(traits));
            }
        }

        // A plot never seen, on a world never seen, and one with no size, take the same path either way.
        var unseen = new PlotTraits("Nowhere", ResidentialDistrict.Goblet, 3, 7, PlotSize.Medium, true, false, 16_000_000);
        Assert.Equal(full.Estimate(unseen)!.Typical, fast.Estimate(unseen)!.Typical, 6);
        var sizeless = unseen with { World = "World0", Size = null };
        Assert.Equal(full.Estimate(sizeless)!.Typical, fast.Estimate(sizeless)!.Typical, 6);
    }

    [Fact]
    public void ALargeHistoryBuildsInReasonableTime()
    {
        // About 60,000 counts and 10,000 finished lotteries. Before Phase 8 this took tens of seconds; the
        // generous limit only catches a return to that, not machine-to-machine noise.
        var b = LargeHistory(worlds: 6, plotsPerWorld: 150, periods: 11, seed: 2);
        var watch = Stopwatch.StartNew();
        var model = b.Model(30);
        foreach (var plot in Enumerable.Range(1, 60).Select(i => new PlotTraits("World0", (ResidentialDistrict)(i % 5), 1 + (i / 60), 1 + (i % 60), (PlotSize)(i % 3), i % 4 != 2, i % 4 != 1, 3_000_000L * (1 + (i % 3)))))
        {
            PlotOutlook.Build(model, plot, new CountReport(10, Left(30.1), true), Current, Left(30));
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"took {watch.Elapsed.TotalSeconds:F1}s");
    }

    [Fact]
    public void SnapshotsAreIndependentOfLaterChanges()
    {
        var b = LargeHistory(worlds: 1, plotsPerWorld: 5, periods: 2);
        var snapshot = b.Data.Snapshot();
        var outcome = b.Data.Outcomes[0];
        var before = outcome.ConfirmedEntries;
        outcome.ConfirmedEntries = 999;
        b.Data.Observations.Clear();

        Assert.Equal(before, snapshot.Outcomes[0].ConfirmedEntries);
        Assert.NotEmpty(snapshot.Observations);
        Assert.Equal(LotteryHistoryData.CurrentFormat, snapshot.Format);
    }
}
