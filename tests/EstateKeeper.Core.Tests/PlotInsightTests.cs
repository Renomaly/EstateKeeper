using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Competition percentile, better alternatives, the entry simulator and the accuracy summary.</summary>
public partial class OutlookTests
{
    [Fact]
    public void CompetitionIsRankedAmongSimilarPlots()
    {
        var profile = Profile();
        var target = Opportunities.Describe(Open(1), Synth(10), null, 0, profile);
        var market = new List<Opportunity>
        {
            target,
            Opportunities.Describe(Open(2), Synth(30), null, 0, profile),
            Opportunities.Describe(Open(3), Synth(40), null, 0, profile),
            Opportunities.Describe(Open(4), Synth(50), null, 0, profile),
            Opportunities.Describe(Open(5), Synth(5), null, 0, profile),

            // Not similar: another size, or entries closed.
            Opportunities.Describe(Open(6, size: PlotSize.Large), Synth(1), null, 0, profile),
            Opportunities.Describe(Open(7), Synth(1, open: false), null, 0, profile),
        };

        var rank = PlotInsights.Competition(target, market);
        Assert.NotNull(rank);
        Assert.Equal(4, rank!.Compared);
        Assert.Equal(25, rank.Percentile);
        Assert.Equal("Quieter than 75% of similar plots", rank.Text);

        // Too few similar plots: no rank rather than a misleading one.
        Assert.Null(PlotInsights.Competition(target, market.Take(3)));
    }

    [Fact]
    public void BetterAlternativesAreSimilarAndClearlyBetter()
    {
        var profile = Profile();
        var target = Opportunities.Describe(Open(1), Synth(20), null, 0, profile);
        var better = Opportunities.Describe(Open(2), Synth(5), null, 0, profile);
        var barely = Opportunities.Describe(Open(3), Synth(19), null, 0, profile);
        var otherSize = Opportunities.Describe(Open(4, size: PlotSize.Small), Synth(1), null, 0, profile);

        Assert.Equal([better], PlotInsights.BetterAlternatives(target, [target, better, barely, otherSize]));
    }

    [Fact]
    public void TheSimulatorComparesStackingAndSpreading()
    {
        Assert.Equal(2.0 / 16, EntrySimulator.Chance(14, 2), 6);
        Assert.Equal(2.0 / 26, EntrySimulator.Chance(24, 2), 6);
        Assert.Equal(0, EntrySimulator.Chance(10, 0));
        var (low, high) = EntrySimulator.FinalRange(1, 4, 1);
        Assert.Equal(0.2, low, 6);
        Assert.Equal(0.5, high, 6);
        Assert.Equal(6_375_000, EntrySimulator.DepositFor(2, 3_187_500));

        // Two entries on one plot with 24 others, or one each on two such plots.
        var stacked = EntrySimulator.Chance(24, 2);
        var spread = EntrySimulator.SpreadChance([24, 24]);
        Assert.True(spread > stacked);
        Assert.Equal(1 - ((24.0 / 25) * (24.0 / 25)), spread, 6);
        Assert.Equal(1, EntrySimulator.SpreadChance([0]));
    }

    [Fact]
    public void AccuracyIsOnlyClaimedFromFinishedLotteries()
    {
        Assert.StartsWith("Not measured yet", PlotInsights.AccuracySummary(null));

        var thin = new PredictionPerformance("test", Moment, 2, 10, []) { Overall = new PerformanceBucket("all", 10, 2, 0.5, 0.2, 1, false) };
        Assert.StartsWith("Not enough finished lotteries yet", PlotInsights.AccuracySummary(thin));

        var measured = new PredictionPerformance("test", Moment, 6, 60, []) { Overall = new PerformanceBucket("all", 60, 6, 0.48, 0.2, 1, true) };
        var text = PlotInsights.AccuracySummary(measured);
        Assert.Contains("From 6 finished lotteries", text);
        Assert.Contains("48% of final counts", text);
        Assert.Contains("within 22%", text);
    }
}
