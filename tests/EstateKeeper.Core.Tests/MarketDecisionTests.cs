using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class MarketDecisionTests
{
    private static (int, long, long) L(int quantity, long unit) => (quantity, unit, MarketRun.WithTax(unit) * quantity);

    private static MarketDecision Decide((int, long, long)[] listings, int left = 1, long planned = 100, int tolerance = 10, long spent = 0, long limit = 10_000, long gil = 1_000_000, long keep = 0) =>
        MarketDecision.Decide(listings, left, planned, tolerance, spent, limit, gil, keep);

    [Fact]
    public void PicksTheStacksThePlannerWouldNotTheSingleCheapestListing()
    {
        // Two needed: one at 100 and then one at 110 (210) costs more than the pair at 102 each (204).
        var decision = MarketDecision.Decide([L(1, 100), L(2, 102), L(1, 110)], 2, 100, 10, 0, 10_000, 1_000_000, 0);
        Assert.Equal((MarketAction.Buy, 1), (decision.Action, decision.Index));
    }

    [Fact]
    public void ABiggerStackIsBoughtOnlyWithinTheExtraPiecesAllowed()
    {
        var listings = new[] { L(3, 100) };
        Assert.Equal(MarketAction.SkipItem, MarketDecision.Decide(listings, 2, 100, 10, 0, 10_000, 1_000_000, 0).Action);
        Assert.Equal(MarketAction.SkipItem, MarketDecision.Decide(listings, 1, 100, 10, 0, 10_000, 1_000_000, 0, maxExcess: 1).Action);
        var allowed = MarketDecision.Decide(listings, 2, 100, 10, 0, 10_000, 1_000_000, 0, maxExcess: 1);
        Assert.Equal((MarketAction.Buy, 0), (allowed.Action, allowed.Index));
    }

    [Fact]
    public void ACoverNeverUsesAListingAboveTheTolerance()
    {
        // The pair would cover both pieces, but it's over the cap: buy the one that is within it.
        var decision = MarketDecision.Decide([L(1, 100), L(2, 200)], 2, 100, 10, 0, 10_000, 1_000_000, 0);
        Assert.Equal((MarketAction.Buy, 0), (decision.Action, decision.Index));
    }

    [Fact]
    public void BuysTheCheapestListingWithinTheTolerance()
    {
        var decision = Decide([L(1, 110), L(1, 105), L(1, 111)]);
        Assert.Equal(MarketAction.Buy, decision.Action);
        Assert.Equal(1, decision.Index);
        Assert.Equal(MarketRun.WithTax(105), decision.Price);
    }

    [Fact]
    public void AListingAboveTheToleranceIsNeverBought()
    {
        var decision = Decide([L(1, 111), L(1, 500)]);
        Assert.Equal(MarketAction.SkipItem, decision.Action);
        Assert.Contains("every listing was above", decision.Reason);
    }

    [Fact]
    public void NeverBuysMoreThanNeeded()
    {
        var decision = Decide([L(5, 90), L(0, long.MaxValue)], left: 2);
        Assert.Equal(MarketAction.SkipItem, decision.Action);
        Assert.Contains("only stacks bigger", decision.Reason);
        Assert.Equal(MarketAction.Buy, Decide([L(5, 90), L(2, 100)], left: 2).Action);
    }

    [Fact]
    public void OverTheRunLimitSkipsTheItemButCarriesOn()
    {
        var decision = Decide([L(1, 100)], spent: 9_950, limit: 10_000);
        Assert.Equal(MarketAction.SkipItem, decision.Action);
        Assert.Contains("over its limit of 10,000", decision.Reason);
    }

    [Fact]
    public void GoingBelowTheGilToKeepStopsTheRun()
    {
        var decision = Decide([L(1, 100)], gil: 150, keep: 100);
        Assert.Equal(MarketAction.StopRun, decision.Action);
        Assert.Contains("leave you under", decision.Reason);
    }

    [Fact]
    public void TheLimitIsNeverExceededWhateverTheListings()
    {
        var random = new Random(7);
        for (var round = 0; round < 500; round++)
        {
            var listings = Enumerable.Range(0, 8).Select(_ => L(random.Next(0, 4), random.Next(50, 400))).ToArray();
            var spent = random.Next(0, 2_000);
            var limit = random.Next(500, 2_500);
            var gil = random.Next(0, 3_000);
            var keep = random.Next(0, 1_000);
            var left = random.Next(1, 4);
            var decision = Decide(listings, left, planned: 150, tolerance: 10, spent, limit, gil, keep);
            if (decision.Action != MarketAction.Buy)
            {
                continue;
            }

            var (quantity, unit, paid) = listings[decision.Index];
            Assert.InRange(quantity, 1, left);
            Assert.True(unit <= MarketRun.Cap(150, 10));
            Assert.True(spent + paid <= limit);
            Assert.True(gil - paid >= keep);
        }
    }
}
