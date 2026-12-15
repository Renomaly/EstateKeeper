using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class FallbackCeilingTests
{
    private static string Centre(string world) => world[..1];

    [Fact]
    public void TheCeilingIsCountedFromThePriceFirstPlanned()
    {
        // Planned at 10,000 with 10% tolerance and 25% for another world (Renomaly's example, 2026-12-15).
        Assert.Equal(11_000, FallbackCeiling.Of(10_000, 10, FallbackRule.KeepCeiling, 25));
        Assert.Equal(12_500, FallbackCeiling.Of(10_000, 10, FallbackRule.Limited, 25));
        Assert.Null(FallbackCeiling.Of(10_000, 10, FallbackRule.AnyWithinLimit, 25));

        // A limited increase is never tighter than the tolerance a planned listing gets.
        Assert.Equal(11_000, FallbackCeiling.Of(10_000, 10, FallbackRule.Limited, 5));
    }

    [Fact]
    public void AWorldAboveTheCeilingIsNotChosenEvenWhenTheRunCouldPayForIt()
    {
        var options = new[] { ("A2", 13_000L), ("A3", 20_000L) };
        var held = Replanner.Decide(options, ["A1"], 1, 1_000_000, "A1", ["A2"], Centre, _ => true, 12_500);
        Assert.Equal(ReplanKind.None, held.Kind);
        Assert.Contains("A2", held.Note);

        var free = Replanner.Decide(options, ["A1"], 1, 1_000_000, "A1", ["A2"], Centre, _ => true, null);
        Assert.Equal("A2", free.World);

        var within = Replanner.Decide([("A2", 12_500L)], ["A1"], 1, 1_000_000, "A1", ["A2"], Centre, _ => true, 12_500);
        Assert.Equal("A2", within.World);
    }

    [Fact]
    public void ASecondFallbackKeepsTheFirstPlannedPrice()
    {
        var prefs = new ShoppingPreferences { TolerancePercent = 10, Fallback = FallbackRule.Limited, FallbackPercent = 25 };
        var planned = new MarketNeed(1, "Table", 1, 10_000, "A1");
        var first = new MarketNeed(1, "Table", 1, 12_000, "A2") { Planned = planned.FirstPlanned, Ceiling = prefs.FallbackCeilingFor(planned.FirstPlanned) ?? 0 };
        Assert.Equal(10_000, first.FirstPlanned);
        Assert.Equal(12_500, prefs.FallbackCeilingFor(first.FirstPlanned));

        // On the fallback board the tolerance over 12,000 would be 13,200: the ceiling holds it at 12,500.
        Assert.Equal(12_500, first.CapFor(10));
        Assert.Equal(11_000, planned.CapFor(10));
    }

    [Fact]
    public void TheBoardOfAFallbackWorldIsHeldToTheCeiling()
    {
        // Planned 10,000; the fallback world listed 12,000; by arrival the cheapest is 13,000.
        var listings = new[] { (1, 13_000L, MarketRun.WithTax(13_000)) };
        var held = MarketDecision.Decide(listings, 1, 12_000, 10, 0, 1_000_000, 1_000_000, 0, 0, 12_500);
        Assert.Equal(MarketAction.SkipItem, held.Action);

        var noCeiling = MarketDecision.Decide(listings, 1, 12_000, 10, 0, 1_000_000, 1_000_000, 0);
        Assert.Equal(MarketAction.Buy, noCeiling.Action);

        var cheaper = MarketDecision.Decide([(1, 12_400L, MarketRun.WithTax(12_400))], 1, 12_000, 10, 0, 1_000_000, 1_000_000, 0, 0, 12_500);
        Assert.Equal(MarketAction.Buy, cheaper.Action);
    }

    [Fact]
    public void AListsOwnRuleWinsOverTheDefault()
    {
        var prefs = new ShoppingPreferences().With(new RunOverrides { Fallback = FallbackRule.KeepCeiling });
        Assert.Equal(FallbackRule.KeepCeiling, prefs.Fallback);
        Assert.Equal(25, prefs.FallbackPercent);
        Assert.False(new RunOverrides { FallbackPercent = 40 }.IsEmpty);
    }

    [Fact]
    public void AnotherSellerOnTheSameBoardIsAFallbackToo()
    {
        // Planned at 10,000: the listing is gone and the board's cheapest is 12,000 (20% over).
        var listings = new[] { (1, 12_000L, MarketRun.WithTax(12_000)) };
        var strict = MarketDecision.Decide(listings, 1, 10_000, 10, 0, 1_000_000, 1_000_000, 0);
        Assert.Equal(MarketAction.SkipItem, strict.Action);

        // Within the 25% fallback ceiling it is bought, and marked as a fallback.
        var reach = MarketDecision.Decide(listings, 1, 10_000, 10, 0, 1_000_000, 1_000_000, 0, 0, 0, 12_500);
        Assert.Equal(MarketAction.Buy, reach.Action);
        Assert.True(reach.Fallback);

        // Above the ceiling it is not, and neither when the next world would be cheaper (reach = that world's price).
        Assert.Equal(MarketAction.SkipItem, MarketDecision.Decide([(1, 12_600L, MarketRun.WithTax(12_600))], 1, 10_000, 10, 0, 1_000_000, 1_000_000, 0, 0, 0, 12_500).Action);
        Assert.Equal(MarketAction.SkipItem, MarketDecision.Decide(listings, 1, 10_000, 10, 0, 1_000_000, 1_000_000, 0, 0, 0, 11_500).Action);

        // A listing within the tolerance is an ordinary purchase, and the run's limit still refuses a fallback.
        Assert.False(MarketDecision.Decide([(1, 10_500L, MarketRun.WithTax(10_500))], 1, 10_000, 10, 0, 1_000_000, 1_000_000, 0, 0, 0, 12_500).Fallback);
        Assert.NotEqual(MarketAction.Buy, MarketDecision.Decide(listings, 1, 10_000, 10, 0, 11_000, 1_000_000, 0, 0, 0, 12_500).Action);
    }

    [Fact]
    public void ContinuingAgainAndAgainNeverMovesTheFirstLimitOrTheFirstPrices()
    {
        var at = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
        var prefs = new ShoppingPreferences { TolerancePercent = 10, Fallback = FallbackRule.Limited, FallbackPercent = 25 };

        // Run 1: limit 30,000, two pieces planned at 10,000 each, one bought for 10,500, then interrupted.
        var one = new RunLedger { Limit = 30_000, Started = at };
        one.PlannedLines = [new LedgerPlanLine { ItemId = 1, Name = "Table", Quantity = 2, Where = "A1", Price = 10_000 }];
        var entry = one.Plan(1, "Table", "A1", true, 1, 10_500, at)!;
        one.Send(entry, 0, 100_000, at);
        one.Observe(entry, 1, 89_500, false, at);
        var first = ShoppingHistory.CutOff(one);
        Assert.Equal(19_500, first.LimitLeft);
        Assert.Equal(30_000, first.FirstLimit);
        Assert.Equal(10_000, first.Lines.Single(l => l.Bought == 0).Planned);

        // Run 2 continues on what was left; today's price is 12,000 but its ledger keeps the first price and limit.
        var two = new RunLedger { Limit = first.LimitLeft, OriginalLimit = first.FirstLimit, Started = at };
        var need = new MarketNeed(1, "Table", 1, 12_000, "A2") { Planned = 10_000, Ceiling = prefs.FallbackCeilingFor(10_000) ?? 0 };
        two.PlannedLines = [new LedgerPlanLine { ItemId = 1, Name = "Table", Quantity = 1, Where = "A2", Price = need.FirstPlanned }];
        var second = ShoppingHistory.CutOff(two);
        Assert.Equal(19_500, second.LimitLeft);
        Assert.Equal(30_000, second.FirstLimit);
        Assert.Equal(10_000, second.Lines.Single().Planned);

        // Run 3, at 13,000 today: still held to 12,500, the ceiling from the very first price.
        Assert.Equal(12_500, need.CapFor(10));
        var over = FallbackCeiling.Over([(1u, 13_000L, true)], new Dictionary<uint, long> { [1] = second.Lines.Single().Planned }, prefs.FallbackCeilingFor);
        Assert.Equal((1u, MarketRun.WithTax(13_000), MarketRun.WithTax(12_500)), Assert.Single(over));
        Assert.Empty(FallbackCeiling.Over([(1u, 12_500L, true)], new Dictionary<uint, long> { [1] = 10_000 }, prefs.FallbackCeilingFor));

        // A merchant's price counts as it is paid; "any price within the limit" has no ceiling to be over.
        Assert.Single(FallbackCeiling.Over([(1u, 14_000L, false)], new Dictionary<uint, long> { [1] = 10_000 }, prefs.FallbackCeilingFor));
        Assert.Empty(FallbackCeiling.Over([(1u, 99_000L, true)], new Dictionary<uint, long> { [1] = 10_000 }, (prefs with { Fallback = FallbackRule.AnyWithinLimit }).FallbackCeilingFor));
    }

    [Fact]
    public void ALimitIsOnlyRaisedWhenThePlayerSaysSo()
    {
        var left = new RunAuthorisation(600, 10, 0) { Carried = 429 };
        Assert.Equal(429, left.Limit);
        Assert.True(left.CarriedTooLittle);

        var raised = left with { Raised = true };
        Assert.Equal(660, raised.Limit);
        Assert.True(raised.IsRaised);
        Assert.False(raised.CarriedTooLittle);

        // The tick never lowers or lifts a limit that was enough.
        var enough = new RunAuthorisation(318, 10, 0) { Carried = 429, Raised = true };
        Assert.Equal(429, enough.Limit);
        Assert.False(enough.IsRaised);
    }
}
