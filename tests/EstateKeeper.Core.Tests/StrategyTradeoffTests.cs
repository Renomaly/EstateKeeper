using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class StrategyTradeoffTests
{
    private static StrategyResult Result(RouteStrategy strategy, int worlds, int transfers, long cost, int leftOut = 0)
    {
        var stops = Enumerable.Range(0, worlds)
            .Select(i => new RouteStop($"World{i}", "Aether", i == 0 ? [new RouteLine(1, "Bed", 1, cost, [])] : []))
            .ToList();
        return new StrategyResult(new RoutePlan(strategy, stops, [], transfers, false, 10), null, 0, leftOut);
    }

    [Fact]
    public void FewerWorldsForMoreGil()
    {
        var text = StrategyTradeoff.Describe(Result(RouteStrategy.Balanced, 11, 2, 6_942_126), Result(RouteStrategy.MaximumSavings, 27, 2, 6_773_960));
        Assert.Equal("Balanced visits 16 fewer worlds than Maximum Savings for 168,166 gil more.", text);
    }

    [Fact]
    public void WorldsAndTransfersBothCount()
    {
        var text = StrategyTradeoff.Describe(Result(RouteStrategy.Fastest, 9, 1, 6_993_939), Result(RouteStrategy.Balanced, 11, 2, 6_942_126));
        Assert.Equal("Fastest visits 2 fewer worlds and makes 1 fewer data centre transfer than Balanced for 51,813 gil more.", text);
    }

    [Fact]
    public void OnlyTransfersDiffer()
    {
        var text = StrategyTradeoff.Describe(Result(RouteStrategy.Fastest, 5, 0, 1_000), Result(RouteStrategy.Balanced, 5, 1, 900));
        Assert.Equal("Fastest makes 1 fewer data centre transfer than Balanced for 100 gil more.", text);
    }

    [Fact]
    public void SameRoute()
    {
        var text = StrategyTradeoff.Describe(Result(RouteStrategy.Fastest, 3, 0, 500), Result(RouteStrategy.Balanced, 3, 0, 500));
        Assert.Equal("Fastest and Balanced plan the same route.", text);
    }

    [Fact]
    public void DifferentCoverageIsNotComparedOnPrice()
    {
        var text = StrategyTradeoff.Describe(Result(RouteStrategy.Fastest, 3, 0, 500, leftOut: 3), Result(RouteStrategy.Balanced, 6, 1, 900));
        Assert.Equal("Fastest leaves 3 more pieces unplanned that Balanced buys, so their prices aren't compared.", text);
        Assert.DoesNotContain("gil", text);
    }
}
