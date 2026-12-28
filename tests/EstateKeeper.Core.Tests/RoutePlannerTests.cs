using System.Diagnostics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;
using Xunit.Abstractions;

namespace EstateKeeper.Core.Tests;

public class RoutePlannerTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    // Worlds are named <data centre letter><number>: A1 and A2 share data centre A.
    private static string Centre(string world) => world.Length > 0 ? world[..1] : string.Empty;

    private static MarketListing L(string world, int quantity, long unit) => new(world, quantity, unit, false, 0, Now);

    private static RouteOptions Options(string current = "A1", long world = 20_000, long transfer = 100_000) => new()
    {
        CurrentWorld = current,
        HomeWorld = "A1",
        DataCentreOf = Centre,
        WorldThreshold = world,
        TransferThreshold = transfer,
    };

    private static RouteNeed Need(uint id, int quantity, params MarketListing[] listings) => new(id, $"Item {id}", quantity, listings, true);

    [Fact]
    public void BalancedStaysHomeWhenTravelSavesLessThanTheThreshold()
    {
        var needs = new[] { Need(1, 1, L("A1", 1, 50_000), L("A2", 1, 40_000)) };
        var plan = RoutePlanner.Plan(needs, RouteStrategy.Balanced, Options());
        Assert.Equal(["A1"], plan.Stops.Select(s => s.World));

        var savings = RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, Options());
        Assert.Equal(["A2"], savings.Stops.Select(s => s.World));
    }

    [Fact]
    public void AnOlderPriceAtHomeSavesATripThatIsNotWorthIt()
    {
        RouteNeed Cloves(long atHome, long away) => Need(1, 1, L("B1", 1, away)) with { OlderListings = [L("A1", 1, atHome)] };
        string[] Worlds(RouteStrategy strategy, params RouteNeed[] needs) => [.. StrategyComparison.Compare(needs, Options()).Of(strategy).Plan.Stops.Select(s => s.World)];

        // DalamudQA's trip: 16 gil after a data centre transfer, or 40 at home as seen over a day ago.
        Assert.Equal(["A1"], Worlds(RouteStrategy.Balanced, Cloves(40, 16)));
        Assert.Equal(["A1"], Worlds(RouteStrategy.Fastest, Cloves(40, 16)));
        Assert.Equal(["B1"], Worlds(RouteStrategy.MaximumSavings, Cloves(40, 16)));

        // A transfer that saves more than it has to, with the tax, is still worth it.
        Assert.Equal(["A1"], Worlds(RouteStrategy.Balanced, Cloves(140_000, 50_000)));
        Assert.Equal(["B1"], Worlds(RouteStrategy.Balanced, Cloves(150_000, 50_000)));

        // A world on the same data centre, by its own amount.
        RouteNeed Near(long atHome) => Need(1, 1, L("A2", 1, 10_000)) with { OlderListings = [L("A1", 1, atHome)] };
        Assert.Equal(["A1"], Worlds(RouteStrategy.Balanced, Near(29_000)));
        Assert.Equal(["A2"], Worlds(RouteStrategy.Balanced, Near(30_000)));
    }

    [Fact]
    public void AnOlderPriceNeverMakesATotalLowerThanFreshPricesDo()
    {
        // DalamudQA's Armoires: 86,422 now after a trip, or 23,622 at home as seen days ago.
        var armoires = Need(1, 13, L("A2", 6, 80_000), L("A2", 7, 86_422)) with { OlderListings = [L("A1", 2, 23_622), L("A1", 11, 23_622)] };
        var fresh = StrategyComparison.Compare([armoires with { OlderListings = [] }], Options());
        var compared = StrategyComparison.Compare([armoires], Options(world: 100_000));

        foreach (var strategy in new[] { RouteStrategy.Balanced, RouteStrategy.Fastest })
        {
            // It still saves the trip, at the price of the trip's dearest piece, and says what was seen.
            var plan = compared.Of(strategy).Plan;
            Assert.Equal(["A1"], plan.Stops.Select(s => s.World));
            Assert.Equal((86_422 * 13) + (86_422 * 2 * 5 / 100) + (86_422 * 11 * 5 / 100), plan.Cost);
            Assert.All(plan.Stops[0].Lines[0].Listings, l => Assert.Equal((86_422L, 23_622L), (l.Unit, l.SeenAt)));
            Assert.True(plan.Cost >= fresh.Of(strategy).Plan.Cost);
        }

        Assert.Equal(["A2"], compared.Of(RouteStrategy.MaximumSavings).Plan.Stops.Select(s => s.World));
        Assert.True(compared.Of(RouteStrategy.MaximumSavings).Plan.Cost <= compared.Of(RouteStrategy.Balanced).Plan.Cost);
    }

    [Fact]
    public void OlderPricesNeverUndercutMaximumSavingsOnRandomLists()
    {
        var random = new Random(178);
        string[] worlds = ["A1", "A2", "A3", "B1", "B2", "C1"];
        for (var round = 0; round < 300; round++)
        {
            MarketListing Any() => L(worlds[random.Next(worlds.Length)], random.Next(1, 4), random.Next(10, 90_000));
            var needs = Enumerable.Range(1, 3).Select(i => Need((uint)i, random.Next(1, 5), [.. Enumerable.Range(0, 6).Select(_ => Any())]) with
            {
                OlderListings = [.. Enumerable.Range(0, 4).Select(_ => Any())],
            }).ToList();

            var compared = StrategyComparison.Compare(needs, Options());
            var least = compared.Of(RouteStrategy.MaximumSavings).Plan;
            foreach (var plan in compared.Results.Select(r => r.Plan).Where(p => p.Covered == least.Covered))
            {
                // The tax is rounded down for each stack, so as many gil can be missing.
                Assert.True(plan.Cost + plan.Stops.Sum(s => s.Lines.Sum(l => l.Listings.Count)) >= least.Cost, $"round {round}: {plan.Strategy} {plan.Cost} under {least.Cost}");
            }
        }
    }

    [Fact]
    public void AnOlderPriceInOtherStacksStillSavesATrip()
    {
        // Three at 99 pay 14 tax as one stack and 12 as three, so the total at home is 2 gil lower.
        var need = Need(1, 3, L("B1", 3, 99)) with { OlderListings = [L("A1", 1, 50), L("A1", 1, 50), L("A1", 1, 50)] };
        Assert.Equal(["A1"], StrategyComparison.Compare([need], Options()).Of(RouteStrategy.Balanced).Plan.Stops.Select(s => s.World));
    }

    [Fact]
    public void AnOlderPriceIsNotUsedWhenItSavesNoTrip()
    {
        // At home already with a price that may be used: a cheaper old one there changes nothing.
        var atHome = Need(1, 1, L("A1", 1, 50)) with { OlderListings = [L("A2", 1, 5), L("A1", 1, 6)] };
        Assert.Equal(52, StrategyComparison.Compare([atHome], Options()).Of(RouteStrategy.Balanced).Plan.Cost);

        // Another piece needs the transfer anyway, so the fresh price there is used too.
        var needs = new[] { Need(1, 1, L("B1", 1, 16)) with { OlderListings = [L("A1", 1, 10)] }, Need(2, 1, L("B1", 1, 100)) };
        var plan = StrategyComparison.Compare(needs, Options()).Of(RouteStrategy.Balanced).Plan;
        Assert.Equal(["B1"], plan.Stops.Select(s => s.World));
        Assert.Equal(16 + 105, plan.Cost);

        // Old listings that hold fewer pieces than needed don't leave any out.
        var three = Need(1, 3, L("B1", 3, 16)) with { OlderListings = [L("A1", 2, 40)] };
        Assert.Equal(3, StrategyComparison.Compare([three], Options()).Of(RouteStrategy.Balanced).Plan.Covered);
    }

    [Fact]
    public void BalancedTravelsWhenTheSavingReachesTheThreshold()
    {
        var needs = new[] { Need(1, 1, L("A1", 1, 100_000), L("A2", 1, 60_000)) };
        var plan = RoutePlanner.Plan(needs, RouteStrategy.Balanced, Options());
        Assert.Equal(["A2"], plan.Stops.Select(s => s.World));
    }

    [Fact]
    public void ATransferNeedsTheBiggerThreshold()
    {
        var needs = new[] { Need(1, 1, L("A1", 1, 200_000), L("B1", 1, 150_000)) };
        Assert.Equal(["A1"], RoutePlanner.Plan(needs, RouteStrategy.Balanced, Options()).Stops.Select(s => s.World));

        needs = [Need(1, 1, L("A1", 1, 300_000), L("B1", 1, 150_000))];
        var plan = RoutePlanner.Plan(needs, RouteStrategy.Balanced, Options());
        Assert.Equal(["B1"], plan.Stops.Select(s => s.World));
        Assert.Equal(1, plan.Transfers);
    }

    [Fact]
    public void ATransferToSaveThreeGilGoesToTheMerchantInstead()
    {
        // DalamudQA on PR 95: a merchant sells it for 4 gil, another data centre lists it for 1.
        var needs = new[] { Need(1, 1, L("B1", 1, 1)) with { MerchantUnit = 4 } };
        foreach (var strategy in new[] { RouteStrategy.Balanced, RouteStrategy.Fastest })
        {
            var plan = RoutePlanner.Plan(needs, strategy, Options());
            Assert.Empty(plan.Stops);
            Assert.Equal((0, 0, 1, 0), (plan.Transfers, plan.Worlds, plan.Covered, plan.Missing));
            Assert.Equal([new RouteMerchantLine(1, "Item 1", 1, 4)], plan.Merchant);
            Assert.Equal((4L, 0L, 4L), (plan.Cost, plan.MarketCost, plan.MerchantCost));
            Assert.Equal(4L, plan.CostOf(1));
        }

        // Maximum Savings means the lowest total, however far it travels.
        var cheapest = RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, Options());
        Assert.Equal(["B1"], cheapest.Stops.Select(s => s.World));
        Assert.Empty(cheapest.Merchant);
    }

    [Fact]
    public void ItemsThatTogetherJustifyATransferLeaveTheMerchant()
    {
        // 60,000 saved on each: neither is worth a transfer alone, both together are.
        var one = Need(1, 1, L("B1", 1, 40_000)) with { MerchantUnit = 102_000 };
        var two = Need(2, 1, L("B1", 1, 40_000)) with { MerchantUnit = 102_000 };
        Assert.Empty(RoutePlanner.Plan([one], RouteStrategy.Balanced, Options()).Stops);
        var both = RoutePlanner.Plan([one, two], RouteStrategy.Balanced, Options());
        Assert.Equal(["B1"], both.Stops.Select(s => s.World));
        Assert.Empty(both.Merchant);
        Assert.Empty(RoutePlanner.Plan([one, two], RouteStrategy.Fastest, Options()).Stops);
    }

    [Fact]
    public void AWorldVisitedAnywayStillBeatsTheMerchant()
    {
        // Item 1 is only sold on another data centre, so item 2 is bought there too when it's cheaper.
        var needs = new[] { Need(1, 1, L("B1", 1, 500)), Need(2, 1, L("B1", 1, 1)) with { MerchantUnit = 4 } };
        foreach (var strategy in Enum.GetValues<RouteStrategy>())
        {
            var plan = RoutePlanner.Plan(needs, strategy, Options());
            Assert.Equal(2, plan.Stops.Single().Lines.Count);
            Assert.Empty(plan.Merchant);
        }
    }

    [Fact]
    public void TheMerchantSellsWhatTheMarketIsShortOf()
    {
        // Two cheap pieces here, the third from the merchant: cheaper than all three from the merchant.
        var plan = RoutePlanner.Plan([Need(1, 3, L("A1", 2, 10)) with { MerchantUnit = 50 }], RouteStrategy.Balanced, Options());
        Assert.Equal(2, plan.Stops.Single().Pieces);
        Assert.Equal(1, plan.Merchant.Single().Quantity);
        Assert.Equal((3, 0, 71L), (plan.Covered, plan.Missing, plan.Cost));

        // At a price below the board's, the merchant sells all of them.
        var all = RoutePlanner.Plan([Need(1, 3, L("A1", 2, 10)) with { MerchantUnit = 5 }], RouteStrategy.MaximumSavings, Options());
        Assert.Empty(all.Stops);
        Assert.Equal(3, all.Merchant.Single().Quantity);
    }

    [Fact]
    public void CoverageComesBeforeThresholds()
    {
        // Only another data centre sells item 2: every strategy still goes, however little it costs.
        var needs = new[] { Need(1, 1, L("A1", 1, 500)), Need(2, 1, L("B1", 1, 100)) };
        foreach (var strategy in Enum.GetValues<RouteStrategy>())
        {
            var plan = RoutePlanner.Plan(needs, strategy, Options());
            Assert.Equal(2, plan.Covered);
            Assert.Equal(0, plan.Missing);
            Assert.Equal(["A1", "B1"], plan.Stops.Select(s => s.World));
        }
    }

    [Fact]
    public void ConsolidationMovesPurchasesOntoStopsAlreadyVisited()
    {
        // A2 is worth the trip for item 1. Item 2 is a little cheaper on A3, but A2 sells it too: one stop.
        var needs = new[]
        {
            Need(1, 1, L("A1", 1, 200_000), L("A2", 1, 100_000)),
            Need(2, 1, L("A2", 1, 5_000), L("A3", 1, 4_000)),
        };
        var plan = RoutePlanner.Plan(needs, RouteStrategy.Balanced, Options());
        Assert.Equal(["A2"], plan.Stops.Select(s => s.World));
        Assert.Equal(2, plan.Covered);
    }

    [Fact]
    public void ConsolidationNeverDropsAPurchase()
    {
        var needs = new[] { Need(1, 1, L("A1", 1, 10)), Need(2, 1, L("A2", 1, 10)), Need(3, 1, L("B1", 1, 10)) };
        foreach (var strategy in Enum.GetValues<RouteStrategy>())
        {
            Assert.Equal(3, RoutePlanner.Plan(needs, strategy, Options()).Covered);
        }
    }

    [Fact]
    public void ItineraryStartsHereThenSameDataCentreThenOthers()
    {
        var needs = new[]
        {
            Need(1, 1, L("C1", 1, 10)), Need(2, 1, L("A2", 1, 10)), Need(3, 1, L("B2", 1, 10)),
            Need(4, 1, L("A1", 1, 10)), Need(5, 1, L("B1", 1, 10)),
        };
        var plan = RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, Options());
        Assert.Equal(["A1", "A2", "B1", "B2", "C1"], plan.Stops.Select(s => s.World));
        Assert.Equal(2, plan.Transfers);
    }

    [Fact]
    public void ScopeAndExclusionsLimitWorlds()
    {
        var needs = new[] { Need(1, 1, L("A1", 1, 900_000), L("A2", 1, 100), L("B1", 1, 50)) };
        var options = Options();
        options.AllowedWorlds = new HashSet<string> { "A1", "A2" };
        Assert.Equal(["A2"], RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, options).Stops.Select(s => s.World));
        options.ExcludedWorlds = new HashSet<string> { "A2" };
        Assert.Equal(["A1"], RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, options).Stops.Select(s => s.World));
    }

    [Fact]
    public void WhatNothingSellsIsAGapNotAZero()
    {
        var needs = new[] { Need(1, 3, L("A1", 2, 100)), Need(2, 1) };
        var plan = RoutePlanner.Plan(needs, RouteStrategy.Balanced, Options());
        Assert.Equal(2, plan.Covered);
        Assert.Equal(2, plan.Missing);
        Assert.Null(plan.CostOf(1));
        Assert.Equal([1u, 2u], plan.Gaps.Select(g => g.ItemId));
    }

    [Fact]
    public void FastestTakesFewerTransfersEvenWhenItCostsMore()
    {
        var needs = new[]
        {
            Need(1, 1, L("A2", 1, 900_000), L("B1", 1, 100)),
            Need(2, 1, L("A2", 1, 900_000), L("C1", 1, 100)),
        };
        var fastest = RoutePlanner.Plan(needs, RouteStrategy.Fastest, Options());
        Assert.Equal(["A2"], fastest.Stops.Select(s => s.World));
        Assert.Equal(0, fastest.Transfers);
        Assert.Equal(2, RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, Options()).Transfers);
    }

    [Fact]
    public void BalancedIsNeverDearerThanFastestForTheSameTravel()
    {
        // DalamudQA, 2026-12-23: Balanced was recommended at 70 gil beside a Fastest of 28, both 2 worlds and 1 transfer.
        // Here Balanced's own search stopped at B1 and B3 (192 gil) and missed A2 and B2 (185 gil).
        var needs = new[]
        {
            Need(1, 2, L("C1", 2, 35), L("C1", 3, 56), L("B3", 1, 53), L("B3", 2, 26), L("C1", 1, 37), L("A2", 2, 18)),
            Need(2, 3, L("B3", 1, 24), L("B1", 2, 54), L("A3", 1, 45), L("B2", 3, 47)),
        };
        var options = Options();
        options.MaxExcess = 1;
        var balanced = RoutePlanner.Plan(needs, RouteStrategy.Balanced, options);
        Assert.Equal(["A2", "B2"], balanced.Stops.Select(s => s.World));
        Assert.Equal(185, balanced.Cost);
        Assert.Equal(balanced.Cost, RoutePlanner.Plan(needs, RouteStrategy.Fastest, options).Cost);
    }

    [Fact]
    public void FastestDoesntLeaveTheCurrentWorldToSaveALittle()
    {
        // A3 and B1 cost 95 gil, A1 and B1 115. Both are 2 stops, but the player is already on A1: one trip instead of two.
        var needs = new[]
        {
            Need(1, 2, L("B3", 3, 28), L("B1", 1, 25)),
            Need(2, 3, L("B2", 1, 53), L("B1", 1, 38), L("A3", 3, 22), L("A2", 3, 30), L("A1", 2, 24), L("A1", 2, 26)),
        };
        var comparison = StrategyComparison.Compare(needs, Options());
        foreach (var strategy in new[] { RouteStrategy.Balanced, RouteStrategy.Fastest })
        {
            var plan = comparison.Of(strategy).Plan;
            Assert.Equal(["A1", "B1"], plan.Stops.Select(s => s.World));
            Assert.Equal((2, 1, 115), (plan.Worlds, plan.Trips, plan.Cost));
        }

        // Maximum Savings still goes for the lowest total, and the comparison says what the difference is.
        Assert.Equal(2, comparison.Of(RouteStrategy.MaximumSavings).Plan.Trips);
        Assert.Equal(
            "Balanced travels to 1 fewer world than Maximum Savings for 20 gil more, because Balanced also buys on the world you're on.",
            StrategyTradeoff.Describe(comparison.Of(RouteStrategy.Balanced), comparison.Of(RouteStrategy.MaximumSavings)));
    }

    [Fact]
    public void SavingsOnlyCountItemsWithReliableHomeData()
    {
        var needs = new[]
        {
            new RouteNeed(1, "Chair", 1, [L("A1", 1, 1_000), L("A2", 1, 400)], HomeReliable: true),
            new RouteNeed(2, "Table", 1, [L("A1", 1, 9_000), L("A2", 1, 100)], HomeReliable: false),
        };
        var comparison = StrategyComparison.Compare(needs, Options());
        var best = comparison.Of(RouteStrategy.MaximumSavings);
        Assert.Equal(1, best.SavingsItems);
        Assert.Equal(1_050 - 420, best.Savings);
        Assert.Equal("630 gil saved on 1 of 2 items", best.SavingsText(comparison.Items));

        var none = StrategyComparison.Compare([needs[1]], Options());
        Assert.Null(none.Of(RouteStrategy.Balanced).Savings);
        Assert.Equal("Not enough price data", none.Of(RouteStrategy.Balanced).SavingsText(none.Items));
    }

    [Fact]
    public void NoSavingWhenHomeDoesntSellIt()
    {
        var needs = new[] { Need(1, 1, L("A2", 1, 400)) };
        var result = StrategyComparison.Compare(needs, Options()).Of(RouteStrategy.Balanced);
        Assert.Null(result.Savings);
        Assert.Null(result.CoverageNote);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheInvariantsHoldOnRandomMarkets(bool merchants)
    {
        // Merchants draw from their own numbers, so both rounds see the same markets.
        var prices = new Random(11);
        var random = new Random(20261214);
        var worstGap = 0.0;
        long gapSum = 0;
        var cases = 0;
        for (var round = 0; round < 300; round++)
        {
            var worlds = new[] { "A1", "A2", "A3", "B1", "B2", "C1" }.Take(random.Next(2, 7)).ToArray();
            var needs = Enumerable.Range(1, random.Next(1, 9)).Select(id =>
            {
                var listings = Enumerable.Range(0, random.Next(0, 7))
                    .Select(_ => L(worlds[random.Next(worlds.Length)], random.Next(1, 4), random.Next(1, 30) * 5_000L))
                    .ToArray();
                var need = Need((uint)id, random.Next(1, 4), listings);
                return merchants && prices.Next(2) == 0 ? need with { MerchantUnit = prices.Next(1, 40) * 5_000L } : need;
            }).ToArray();
            var options = Options(worlds[random.Next(worlds.Length)], random.Next(0, 4) * 10_000, random.Next(0, 4) * 50_000);
            options.MaxExcess = random.Next(0, 2);

            var savings = RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, options);
            var balanced = RoutePlanner.Plan(needs, RouteStrategy.Balanced, options);
            var fastest = RoutePlanner.Plan(needs, RouteStrategy.Fastest, options);

            // Coverage first: all three buy the same number of pieces.
            Assert.Equal(savings.Covered, balanced.Covered);
            Assert.Equal(savings.Covered, fastest.Covered);

            // Maximum Savings never costs more than the other two.
            Assert.True(savings.Cost <= balanced.Cost, $"round {round}: savings {savings.Cost} > balanced {balanced.Cost}");
            Assert.True(savings.Cost <= fastest.Cost, $"round {round}: savings {savings.Cost} > fastest {fastest.Cost}");

            // Fastest never travels more than Balanced: transfers first, then worlds.
            Assert.True(
                (fastest.Transfers, fastest.Worlds).CompareTo((balanced.Transfers, balanced.Worlds)) <= 0,
                $"round {round}: fastest {fastest.Transfers}/{fastest.Worlds} vs balanced {balanced.Transfers}/{balanced.Worlds}");

            // The recommended route is never dearer than Fastest for the same worlds and transfers.
            Assert.False(
                (fastest.Transfers, fastest.Worlds) == (balanced.Transfers, balanced.Worlds) && fastest.Cost < balanced.Cost,
                $"round {round}: balanced {balanced.Cost} > fastest {fastest.Cost} for the same travel");

            // Balanced keeps no stop that saves less than its threshold: dropping any stop loses pieces or costs at least that much.
            foreach (var stop in balanced.Stops.Where(s => s.World != options.CurrentWorld))
            {
                var without = Options(options.CurrentWorld, options.WorldThreshold, options.TransferThreshold);
                without.MaxExcess = options.MaxExcess;
                without.AllowedWorlds = balanced.Stops.Select(s => s.World).Where(w => w != stop.World).ToHashSet();
                var rest = RoutePlanner.Plan(needs, RouteStrategy.MaximumSavings, without);
                var threshold = balanced.Stops.Any(s => s.World != stop.World && s.DataCentre == stop.DataCentre) || stop.DataCentre == Centre(options.CurrentWorld)
                    ? options.WorldThreshold
                    : options.TransferThreshold;
                Assert.True(
                    rest.Covered < balanced.Covered || rest.Cost - balanced.Cost >= threshold,
                    $"round {round}: {stop.World} saves {rest.Cost - balanced.Cost}, under {threshold}");
            }

            // The heuristic against trying every set of worlds: recorded, not required to be zero.
            var exact = RoutePlanner.Exhaustive(needs, RouteStrategy.Balanced, options)!;
            Assert.Equal(exact.Covered, balanced.Covered);
            long Weighted(RoutePlan plan) => plan.Cost
                + (plan.Stops.Count(s => s.World != options.CurrentWorld) - plan.Transfers) * options.WorldThreshold
                + (plan.Transfers * options.TransferThreshold);
            var gap = Weighted(balanced) - Weighted(exact);
            if (Weighted(exact) > 0)
            {
                worstGap = Math.Max(worstGap, (double)gap / Weighted(exact));
            }

            gapSum += Math.Max(0, gap);
            cases++;
        }

        output.WriteLine($"Balanced against exhaustive search on {cases} cases of up to 6 worlds: worst gap {worstGap:P1}, average {gapSum / cases:N0} gil");
    }

    [Fact]
    public void PlansARegionSizedCaseQuickly()
    {
        var random = new Random(7);
        var worlds = "ABCD".SelectMany(dc => Enumerable.Range(1, 8).Select(n => $"{dc}{n}")).ToArray();
        var needs = Enumerable.Range(1, 150).Select(id => Need(
            (uint)id,
            random.Next(1, 9),
            Enumerable.Range(0, 60).Select(_ => L(worlds[random.Next(worlds.Length)], random.Next(1, 5), random.Next(1, 400) * 500L)).ToArray())).ToArray();
        var watch = Stopwatch.StartNew();
        var comparison = StrategyComparison.Compare(needs, Options());
        watch.Stop();
        output.WriteLine($"150 items, 32 worlds, 60 listings each: three strategies planned in {watch.ElapsedMilliseconds} ms");
        Assert.Equal(3, comparison.Results.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void NothingInAPlanIsADuration()
    {
        foreach (var type in new[] { typeof(RoutePlan), typeof(RouteStop), typeof(RouteLine), typeof(StrategyResult), typeof(StrategyComparison) })
        {
            Assert.DoesNotContain(type.GetProperties(), p => p.PropertyType == typeof(TimeSpan) || p.PropertyType == typeof(TimeSpan?)
                || p.Name.Contains("Minute", StringComparison.Ordinal) || p.Name.Contains("Duration", StringComparison.Ordinal));
        }
    }
}

public class ShoppingPreferencesTests
{
    [Fact]
    public void DefaultsAreTheApprovedOnes()
    {
        var defaults = new ShoppingPreferences();
        Assert.Equal(RouteStrategy.Balanced, defaults.Strategy);
        Assert.Equal((20_000, 100_000, 10, 100_000, 0), (defaults.WorldThreshold, defaults.TransferThreshold, defaults.TolerancePercent, defaults.KeepGil, defaults.MaxExcess));
        Assert.True(defaults.CountRetrieval);
        Assert.False(defaults.CountPlacedElsewhere);
    }

    [Fact]
    public void AProjectOnlyChangesWhatItSets()
    {
        var defaults = new ShoppingPreferences { ExcludedWorlds = ["Balmung"] };
        var run = defaults.With(new RunOverrides { TransferThreshold = 50_000, ExcludedWorlds = ["Mateus", "balmung"] });
        Assert.Equal(50_000, run.TransferThreshold);
        Assert.Equal(20_000, run.WorldThreshold);
        Assert.Equal(["Balmung", "Mateus"], run.ExcludedWorlds);
        Assert.Same(defaults, defaults.With(null));
    }

    [Fact]
    public void OverridesSurviveSavingAndLoading()
    {
        var project = new DecorProject { Name = "Hall", Shopping = new RunOverrides { Strategy = RouteStrategy.Fastest, KeepGil = 0, SkippedItems = [7] } };
        var json = System.Text.Json.JsonSerializer.Serialize(project);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<DecorProject>(json)!;
        Assert.Equal(RouteStrategy.Fastest, loaded.Shopping!.Strategy);
        Assert.Equal(0, loaded.Shopping.KeepGil);
        Assert.Equal([7u], loaded.Shopping.SkippedItems);
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<DecorProject>("{\"Name\":\"Old\"}")!.Shopping);
        Assert.True(new RunOverrides().IsEmpty);
    }

    [Theory]
    [InlineData(100_000, 10, 110_000)]
    [InlineData(157, 10, 173)]
    [InlineData(1_000, 0, 1_000)]
    public void TheLimitIsTheEstimatePlusTolerance(long estimate, int percent, long limit) =>
        Assert.Equal(limit, new RunAuthorisation(estimate, percent, 0).Limit);

    [Fact]
    public void EveryLimitHoldsAtItsBoundary()
    {
        var auth = new RunAuthorisation(1_000, 10, 500);

        // Run limit 1,100: a purchase that lands exactly on it is fine, one gil over is not.
        Assert.Null(auth.Refuse(100, 1_000, 10_000));
        Assert.NotNull(auth.Refuse(101, 1_000, 10_000));

        // Keep 500: leaving exactly 500 is fine, 499 is not.
        Assert.Null(auth.Refuse(100, 0, 600));
        Assert.NotNull(auth.Refuse(101, 0, 600));
        Assert.Contains("you have 50 gil", auth.Refuse(100, 0, 50));

        // Starting: estimate 1,000 and keep 500 needs 1,500.
        Assert.Null(auth.RefuseStart(1_500));
        Assert.NotNull(auth.RefuseStart(1_499));
    }

    [Fact]
    public void ATripThatPaysNoGilStartsWithLessThanWhatIsKept() =>
        Assert.Null(new RunAuthorisation(0, 10, 100_000).RefuseStart(50_000));

    [Fact]
    public void CountsBagSlots()
    {
        // 3 chairs that don't stack, 150 dyes in stacks of 99 with room for 10 in the bags, 5 that fit an existing stack.
        Assert.Equal(3 + 2 + 0, InventoryCapacity.SlotsNeeded([(3, 1, 0), (150, 99, 10), (5, 99, 20)]));
        Assert.Null(InventoryCapacity.Shortfall(5, 5));
        Assert.Equal("Needs 6 free inventory slots, you have 5.", InventoryCapacity.Shortfall(6, 5));
    }
}
