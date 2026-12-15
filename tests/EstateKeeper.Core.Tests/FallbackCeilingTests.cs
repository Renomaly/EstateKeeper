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
}
