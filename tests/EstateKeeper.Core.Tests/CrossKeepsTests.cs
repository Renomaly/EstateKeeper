using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Plans that keep growing a crop until the player stops them (mock-ups approved by Renomaly, 2026-12-26).</summary>
public class CrossKeepsTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Apricot = 37, Onion = 50, Leek = 7;

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));
    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru), (Apricot, Mimett, Kukuru)]);
    private static readonly CrossAim Onions = new(Onion, 0, Crops: true) { Keeps = true };

    private readonly CrossPatch deluxe = new(new Estate { Id = Guid.NewGuid(), Nickname = "Amberdome" }, PlanterKind.Deluxe), oblong = new(new Estate { Id = Guid.NewGuid(), Nickname = "Frostlantern" }, PlanterKind.Oblong);

    private readonly Dictionary<uint, SeedOffer> offers = new()
    {
        [Seed(Krakka)] = new(0, 3_480, true),
        [Seed(Cabbage)] = new(0, 900, true, CanGather: true),
        [Seed(Apple)] = new(0, 700, true, CanGather: true),
        [Seed(Fig)] = new(0, 1_500, true, CanGather: true),
        [Seed(Onion)] = new(0, 122_000),
        [Seed(Leek)] = new(0, 10, true),
        [Soils.Best.Item] = new(0, 1_190),
        [Soils.Potting] = new(0, 120, true),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
        [Crops.Find(Leek)!.Item] = new(0, 90),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private SeedOffer Offer(uint item) => offers.GetValueOrDefault(item) ?? new();

    private CrossPatch[] Pots(int count) => [.. Enumerable.Range(1, count).Select(n => new CrossPatch(deluxe.Home, PlanterKind.Flowerpot, n))];

    private CrossAsking Asking(CrossAim aim, IReadOnlyList<CrossPatch> patches, long? limit = null) =>
        new(Table, aim, patches, new(Now, c => Offer(Seed(c)).Owned, []), Offer, CrossOutlook.Even) { Limit = limit };

    private static CrossFlow Flow(CrossWay way) => way.Dates!.Flow!;

    [Fact]
    public void KeepsOnionsComing()
    {
        var ways = CrossWays.Of(Asking(Onions, [deluxe, oblong]));

        // Buying is no way to keep growing.
        Assert.Equal([CrossWayKind.Balanced, CrossWayKind.Cheapest, CrossWayKind.Fastest], ways.All.Select(w => w.Kind));
        Assert.Equal(ways[CrossWayKind.Balanced], ways.Best);
        var (best, cheapest, fastest) = (Flow(ways.Best!), Flow(ways[CrossWayKind.Cheapest]), Flow(ways[CrossWayKind.Fastest]));
        Assert.InRange(best.Weekly, 1, 3);
        Assert.InRange(best.Each, 3_000, 40_000);
        Assert.InRange(best.Monthly, best.Weekly * best.Each * 4.3, best.Weekly * best.Each * 4.4);
        Assert.True(cheapest.Each <= best.Each * 1.05);
        Assert.True(fastest.Weekly >= best.Weekly * 0.95);

        // The first ones come soon, and it never needs more on the way than it has beds.
        Assert.InRange(ways.Best!.Dates!.Middle, Now.AddDays(15), Now.AddDays(60));
        Assert.True(ways.Best.Dates.Early <= ways.Best.Dates.Middle && ways.Best.Dates.Middle <= ways.Best.Dates.Late);
        Assert.InRange(ways.Best.Strategy.Ahead, 1, 14);
        Assert.Equal(0, ways.Best.Strategy.BuysLast);
    }

    [Fact]
    public void FlowerpotsGrowTheCropAndNeverCross()
    {
        var without = CrossWays.Of(Asking(Onions, [deluxe, oblong])).Best!;
        var with = CrossWays.Of(Asking(Onions, [deluxe, oblong, .. Pots(4)])).Best!;
        Assert.True(Flow(with).Weekly > Flow(without).Weekly * 1.1, $"{Flow(with).Weekly} and {Flow(without).Weekly}");
        var potted = with.Dates!.Growths.Where(g => g.Patch.Kind == PlanterKind.Flowerpot).ToList();
        Assert.NotEmpty(potted);
        Assert.All(potted, g => Assert.Equal((true, Onion, 1), (g.Grows, g.Crop, g.Beds.Count)));

        // A plan with an end leaves them alone.
        CrossAim ten = new(Onion, 10, Crops: true);
        Assert.DoesNotContain(CrossWays.Of(Asking(ten, [deluxe, .. Pots(4)])).Best!.Dates!.Growths, g => g.Patch.Kind == PlanterKind.Flowerpot);
    }

    [Fact]
    public void StaysWithinTheMonthsLimit()
    {
        var free = CrossWays.Of(Asking(Onions, [deluxe, oblong]));
        var least = Flow(free[CrossWayKind.Cheapest]).Monthly;
        var limit = (long)(Flow(free.Best!).Monthly * 0.75);
        var held = CrossWays.Of(Asking(Onions, [deluxe, oblong], limit));
        if (held.Best is { } best)
        {
            Assert.True(Flow(best).Monthly <= limit * 1.1, $"{Flow(best).Monthly} of {limit}");
        }

        // With next to nothing to spend there's no way to go for, but it still shows what it would take.
        var poor = CrossWays.Of(Asking(Onions, [deluxe, oblong], 100));
        Assert.Null(poor.Best);
        Assert.Equal(3, poor.All.Count);
        Assert.True(least > 100);
    }

    [Fact]
    public void WhatThePlayerHasMakesItNoCheaper()
    {
        CrossSearch without = new(Asking(Onions, [deluxe]));
        var strategy = CrossWays.Of(without).Best!.Strategy;
        offers[Soils.Best.Item] = offers[Soils.Best.Item] with { Owned = 500 };
        Assert.Equal(without.Tried(strategy, 40)!.Spend, new CrossSearch(Asking(Onions, [deluxe])).Tried(strategy, 40)!.Spend, 3);
    }

    [Fact]
    public void ACropThatNeedsNoCrossGrowsInEveryBed()
    {
        var ways = CrossWays.Of(Asking(new(Leek, 0, Crops: true) { Keeps = true }, [oblong, .. Pots(2)]));
        var best = ways.Best!;
        Assert.Empty(best.Strategy.Crosses);
        Assert.All(best.Dates!.Growths, g => Assert.True(g.Grows));
        Assert.Contains(best.Dates.Growths, g => g.Patch.Kind == PlanterKind.Oblong);

        // Each patch is planted again as soon as it's harvested.
        var there = best.Dates.Growths.Where(g => g.Patch.Kind == PlanterKind.Oblong).OrderBy(g => g.From).ToList();
        Assert.All(there.Zip(there.Skip(1)), n => Assert.True(n.Second.From - n.First.To < TimeSpan.FromHours(1)));
    }

    [Fact]
    public void ALargeHarvestOnTheLastDayCountsForLittle()
    {
        // The same crops, sooner and later: what comes sooner is worth more.
        Assert.True(CrossWays.Gain(300_000, 50_000, 30) < CrossWays.Gain(300_000, 50_000, 40));
        Assert.True(CrossWays.Gain(300_000, 40_000, 30) < CrossWays.Gain(300_000, 50_000, 30));

        // Where nothing is gained, the cheapest counts, and one that gains something always goes first.
        Assert.True(CrossWays.Gain(0, 1_000, 30) < CrossWays.Gain(0, 2_000, 20));
        Assert.True(CrossWays.Gain(1_500, 1_000, 90) < CrossWays.Gain(1_500, 1_600, 1));
    }

    [Fact]
    public void ItsKeySaysHowManyAreOnTheWay()
    {
        CrossStrategy one = new() { Ahead = 8, Fields = 1 }, other = one.Copy();
        Assert.Equal(one.Key, other.Key);
        other.Fields = 0;
        Assert.NotEqual(one.Key, other.Key);
        Assert.DoesNotContain("|8", new CrossStrategy().Key, StringComparison.Ordinal);
    }
}
