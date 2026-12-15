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

    [Fact]
    public void AFallbackFollowsTheStrategysTravelRules()
    {
        // A2 is on the route at 1,000; A4 would be a new world at 990; B1 a new data centre at 900. One piece.
        var options = new[] { ("B1", 900L), ("A4", 990L), ("A2", 1_000L) };
        ReplanChoice Pick(long world, long transfer) =>
            Replanner.Decide(options, ["A1"], 1, 1_000_000, "A1", ["A2"], Centre, _ => true, null, world, transfer);

        // Maximum Savings takes the cheapest. Balanced doesn't travel for 105 gil. Fastest never adds a stop.
        Assert.Equal("B1", Pick(0, 0).World);
        Assert.Equal("A2", Pick(20_000, 100_000).World);
        Assert.Equal("A2", Pick(long.MaxValue, long.MaxValue).World);

        // Balanced still travels when the saving is worth it: 100 pieces save 10,500 on a new world, threshold 5,000.
        var many = Replanner.Decide([("A4", 900L), ("A2", 1_000L)], ["A1"], 100, 10_000_000, "A1", ["A2"], Centre, _ => true, null, 5_000, 100_000);
        Assert.Equal("A4", many.World);

        // With nothing on the route, the piece still has to come from somewhere.
        Assert.Equal("A4", Replanner.Decide([("A4", 990L)], ["A1"], 1, 1_000_000, "A1", [], Centre, _ => true, null, long.MaxValue, long.MaxValue).World);
    }

    [Fact]
    public void AnotherSellerHereBeatsAStopThatSavesTooLittle()
    {
        var newWorld = new ReplanChoice(ReplanKind.NewWorld, "A4", 10_000, 10_500, null);
        var onRoute = newWorld with { Kind = ReplanKind.CarryOn };

        // Maximum Savings: only when this board isn't dearer. A world on the route is the same for every strategy.
        Assert.Equal(10_000, Replanner.Reach(12_500, newWorld, 1, 0, 0));
        Assert.Equal(10_000, Replanner.Reach(12_500, onRoute, 1, 20_000, 100_000));

        // Balanced: staying is fine while the new world would save under 20,000, but never above the ceiling.
        Assert.Equal(12_500, Replanner.Reach(12_500, newWorld, 1, 20_000, 100_000));
        Assert.True(Replanner.Reach(null, newWorld, 10, 20_000, 100_000) is > 11_800 and < 12_000);

        // Fastest stays up to the ceiling; with nowhere else to go the ceiling is all there is.
        Assert.Equal(12_500, Replanner.Reach(12_500, newWorld, 1, long.MaxValue, long.MaxValue));
        Assert.Equal(12_500, Replanner.Reach(12_500, new ReplanChoice(ReplanKind.None, string.Empty, 0, 0, null), 1, 0, 0));
        Assert.Equal((20_000, 100_000), new ShoppingPreferences().DetourMustSave);
        Assert.Equal((0, 0), new ShoppingPreferences { Strategy = RouteStrategy.MaximumSavings }.DetourMustSave);
    }

    [Fact]
    public void ARaisedLimitAndADeclinedPriceAreKeptForTheReport()
    {
        var at = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
        var book = new RunLedger { Limit = 660, OriginalLimit = 1_397, SpentBefore = 968, LimitRaised = true, Started = at };
        book.PlannedLines =
        [
            new LedgerPlanLine { ItemId = 1, Name = "Table", Quantity = 1, Where = "A2", Price = 300 },
            new LedgerPlanLine { ItemId = 2, Name = "Stool", Quantity = 1, Where = "A3", Price = 10_000, LeftOut = "left out: today's price wasn't accepted" },
        ];
        var entry = book.Plan(1, "Table", "A2", true, 1, 315, at)!;
        book.Send(entry, 0, 50_000, at);
        book.Observe(entry, 1, 49_685, false, at);

        var record = ShoppingHistory.CutOff(book);
        Assert.Equal(1_397, record.FirstLimit);
        Assert.Equal(660, record.Limit);
        Assert.True(record.LimitRaised);
        Assert.Equal(968 + 315, record.SpentInAll);

        // The declined piece is still listed, with why, and still carries its first price, not today's.
        var declined = Assert.Single(record.Unresolved());
        Assert.Equal(2u, declined.ItemId);
        var line = record.Lines.Single(l => l.ItemId == 2);
        Assert.Equal(10_000, line.Planned);
        Assert.Contains("wasn't accepted", line.Reason);
    }

    [Fact]
    public void BalancedStillAddsAWorldWhenThePieceCanOnlyComeFromThere()
    {
        var (world, transfer) = new ShoppingPreferences { Strategy = RouteStrategy.Balanced }.DetourMustSave;

        // Nothing on the route sells it: the thresholds weigh savings between worlds, they never forbid the only one.
        var onlyNewWorld = Replanner.Decide([("A4", 5_000L)], ["A1"], 1, 1_000_000, "A1", ["A2"], Centre, _ => true, 6_250, world, transfer);
        Assert.Equal(ReplanKind.NewWorld, onlyNewWorld.Kind);
        var onlyTransfer = Replanner.Decide([("B1", 5_000L)], ["A1"], 1, 1_000_000, "A1", ["A2"], Centre, _ => true, 6_250, world, transfer);
        Assert.Equal(ReplanKind.NewTransfer, onlyTransfer.Kind);

        // The route's world has it but above the fallback ceiling: that isn't a usable source, so the new world is taken.
        var routeTooDear = Replanner.Decide([("A4", 5_000L), ("A2", 9_000L)], ["A1"], 1, 1_000_000, "A1", ["A2"], Centre, _ => true, 6_250, world, transfer);
        Assert.Equal("A4", routeTooDear.World);

        // The route's world is over what the run may still spend: again the new world.
        var routeOverBudget = Replanner.Decide([("A4", 5_000L), ("A2", 6_000L)], ["A1"], 1, 5_500, "A1", ["A2"], Centre, _ => true, 6_250, world, transfer);
        Assert.Equal("A4", routeOverBudget.World);

        // And when this board has nothing within reach, the board's decision is to move on, not to give up.
        var board = MarketDecision.Decide([(1, 9_000L, MarketRun.WithTax(9_000))], 1, 5_000, 10, 0, 1_000_000, 1_000_000, 0, 0, 0, Replanner.Reach(6_250, onlyNewWorld, 1, world, transfer));
        Assert.Equal(MarketAction.SkipItem, board.Action);
    }
}
