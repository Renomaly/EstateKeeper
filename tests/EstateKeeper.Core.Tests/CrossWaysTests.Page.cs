using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What Create growing plan says about one plan (mock-ups approved by Renomaly, 2026-12-26).</summary>
public partial class CrossWaysTests
{
    [Fact]
    public void OnePlanSaysWhenHowMuchAndWhy()
    {
        var ways = Ways(TenOnions);
        var best = ways.Best!;
        Assert.Equal(("Recommended", "Balances cost, time and visits"), GrowPage.Stands(ways, best));
        var figures = GrowPage.Figures(ways, best, TenOnions, Clock);
        Assert.Equal(["Estimated completion", "Estimated cost", "Saved against buying ten"], figures.Select(f => f.Label));
        Assert.Equal([Tone.Estimate, Tone.Plain, Tone.Good], figures.Select(f => f.Tone));
        Assert.Equal([CrossPage.Range(best.Dates!, Clock), CrossPage.Near(best.Spend), CrossPage.Nearly(1_270_000 - best.Spend)], figures.Select(f => f.Words));
        var unknown = best with { Spend = 0, Needs = [.. best.Needs.Select(n => n with { Offer = new(Findable: true, CanGather: true) })] };
        Assert.Equal(new("Estimated cost", "No price known"), GrowPage.Figures(ways, unknown, TenOnions, Clock)[1]);
        var gathered = unknown with { Needs = [.. unknown.Needs.Select(n => n with { Offer = n.Offer.For(gathers: true) })] };
        Assert.Equal(new("Estimated cost", "0", Gil: true), GrowPage.Figures(ways, gathered, TenOnions, Clock)[1]);

        Assert.Matches("^(Amberdome and Frostlantern|Frostlantern and Amberdome)$", GrowPage.GardensOf(best));
        Assert.Matches("^[A-Z][a-z]+, then the Thavnairian Onions grow for ten days$", GrowPage.StagesOf(best, TenOnions, Names));
        Assert.Equal("A visit to each garden about once a day. The Thavnairian Onions wilt after 24 hours without water.", GrowPage.PartOf(best, TenOnions, Names));
        Assert.Equal(["Cheapest, fastest and buying, with their dates and costs", "Cheapest, fastest and buying", "Dates and costs"], GrowPage.Others(ways, best));

        // Nothing on it names a seed or a soil. Those are for the ones who open the details.
        var says = string.Join(" ", figures.Select(f => f.Label).Concat([GrowPage.EachDay(best, automatic: false), GrowPage.StagesOf(best, TenOnions, Names), GrowPage.PartOf(best, TenOnions, Names), GrowPage.Why(ways, best, TenOnions), GrowPage.Gathering(ways, best, gathers: false).About]));
        Assert.All(new[] { "Krakka", "Mimett", "Crop ", "Seeds", "Soil", "soil" }, word => Assert.DoesNotContain(word, says, StringComparison.Ordinal));
    }

    [Fact]
    public void AnotherWaySaysHowItComparesWithTheRecommendedOne()
    {
        var ways = Ways(TenOnions);
        var (fastest, buy) = (ways[CrossWayKind.Fastest], ways[CrossWayKind.Buy]);
        Assert.Equal("Fastest to grow", GrowPage.Stands(ways, fastest).Title);
        Assert.Matches("^[A-Z][a-z0-9 ]+ sooner than the recommended plan, for about 1,\\d\\d0,000 gil more\\.$", GrowPage.Why(ways, fastest, TenOnions));
        Assert.Equal("One: the Thavnairian Onions grow for ten days", GrowPage.StagesOf(fastest, TenOnions, Names));
        Assert.Equal("Recommended, cheapest and buying", GrowPage.Others(ways, fastest)[1]);

        Assert.Equal([new GrowFigure("Ready", "Today"), new("Estimated cost", "1,270,000", Gil: true)], GrowPage.Figures(ways, buy, TenOnions, Clock));
        Assert.Equal(string.Empty, GrowPage.PartOf(buy, TenOnions, Names));
        Assert.Equal("Six", GrowPage.StagesOf(ways.Best! with { Steps = 6 }, new(Onion, 10), Names));
    }

    [Fact]
    public void WaysThatComeToTheSamePlanAreShownOnce()
    {
        var ways = Ways(TenOnions);
        var balanced = ways[CrossWayKind.Balanced];
        CrossChoice same = new([balanced, balanced with { Kind = CrossWayKind.Cheapest }, ways[CrossWayKind.Fastest], ways[CrossWayKind.Buy]], balanced);
        Assert.Equal([CrossWayKind.Balanced, CrossWayKind.Fastest, CrossWayKind.Buy], same.Shown.Select(s => s.Way.Kind));
        Assert.Equal("Balanced and cheapest", GrowPage.NameOf(same.Shown[0].Way, same.Shown[0].Also));
        Assert.Equal("Fastest and buying", GrowPage.Others(same, balanced)[1]);
        Assert.True(CrossChoice.Same(same[CrossWayKind.Cheapest], balanced));
        Assert.Equal("Growing costs far less than buying them.", GrowPage.Why(same, same[CrossWayKind.Cheapest], TenOnions));

        // Only one way to grow them, and it isn't worth it.
        var buy = ways[CrossWayKind.Buy] with { Spend = balanced.Spend + 1_000 };
        CrossChoice one = new([balanced, balanced with { Kind = CrossWayKind.Cheapest }, balanced with { Kind = CrossWayKind.Fastest }, buy], buy);
        Assert.Equal("Growing, with its dates and costs", GrowPage.Others(one, buy)[0]);
        Assert.Equal("Costs hardly more than growing them", GrowPage.Stands(one, buy).About);
        Assert.Matches("^About 1,000 gil less than buying them, and it takes ", GrowPage.Why(one, balanced, TenOnions));
    }

    [Fact]
    public void WhatThePlayerGathersCostsNothing()
    {
        var bought = Ways(TenOnions);
        var kinds = bought.Best!.CanGather;
        Assert.NotEmpty(kinds);
        Assert.All(kinds, n => Assert.Equal(n.Offer.Price, n.Offer.Costs));
        var (title, about) = GrowPage.Gathering(bought, bought.Best, gathers: false);
        Assert.Matches("^(One kind|Two kinds|Three kinds) can be gathered$", title);
        Assert.Matches("^(It counts at the price to buy it\\. Gathering it|They count at the price to buy them\\. Gathering them) saves about [\\d,]+ gil, and may change what the plan crosses\\.$", about);

        foreach (var (item, offer) in offers.ToList())
        {
            offers[item] = offer.For(gathers: true);
        }

        var gathered = Ways(TenOnions);
        Assert.True(gathered.Best!.Spend < bought.Best.Spend);
        Assert.Equal(1_190, offers[Soils.Best.Item].Costs);
        Assert.Equal((900, 0), (offers[Seed(Cabbage)].Price, offers[Seed(Cabbage)].Costs));
        Assert.Matches("^They're worth about [\\d,]+ gil\\. The plan says what, where and how many\\.$", GrowPage.Gathering(gathered, gathered.Best, gathers: true).About);

        // Another plugin does it, and only the spots that aren't always there are worth a word.
        Assert.Matches("^Saves about [\\d,]+ gil\\. Gather & Chill gathers for one stage at a time\\.$", GrowPage.Gathering(gathered, gathered.Best, gathers: true, forMe: []).About);
        Assert.EndsWith("one stage at a time. The topsoil appears for 9 minutes every 70.", GrowPage.Gathering(gathered, gathered.Best, gathers: true, forMe: [(7760, "Grade 3 Shroud Topsoil", [new(19, 3)])]).About, StringComparison.Ordinal);

        // Who has all of it already can still choose: it holds for their next plan too.
        var full = bought.Best with { Needs = [.. bought.Best.Needs.Select(n => n.Offer.CanGather ? n with { Offer = n.Offer with { Owned = n.Need } } : n)] };
        Assert.Empty(full.CanGather);
        Assert.Equal(("Some supplies can be gathered", "You have all that this plan needs of them. Gathering may make another plan better."), GrowPage.Gathering(new([full], full), full, gathers: false));

        // Without anything to gather there's nothing to choose.
        var none = bought.Best with { Needs = [.. bought.Best.Needs.Except(kinds)] };
        Assert.Equal(string.Empty, GrowPage.Gathering(new([none], none), none, gathers: false).Title);
        Assert.Equal("This plan needs none of them.", GrowPage.Gathering(new([none], none), none, gathers: true).About);
        Assert.StartsWith("This plan needs none of them. Gathering", GrowPage.Gathering(new([none, bought.Best], none), none, gathers: false).About, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLimitLeavesRoomForBadLuck()
    {
        Assert.Equal([295_000, 110_000, 81_500, 1_350, 4, 0], new long[] { 219_867, 80_417, 61_045, 1_000, 3, 0 }.Select(CrossLimits.Room));
        CrossAsked plan = new() { Gil = 80_417, Dearest = 100, DoneBy = Now };
        Assert.Equal(110_000, CrossLimits.For(plan).Gil);
        Assert.Equal(90_000, CrossLimits.For(plan, 90_000).Gil);
        Assert.True(CrossLimits.For(plan, 90_000).Known);
        Assert.False(new CrossLimits { Gil = 90_000, DoneBy = DateTimeOffset.MaxValue }.Known);
    }

    [Fact]
    public void AWayOverTheLimitIsNeverRecommended()
    {
        Cheaply();
        var free = Ways(TenOnions);
        var limit = (free.Best!.Spend + free[CrossWayKind.Cheapest].Spend) / 2;
        var less = CrossWays.Of(Asking(TenOnions, 10_000_000) with { Limit = limit });
        Assert.True(less.Best!.Spend <= limit);

        // Below the least it takes none is, and it says what would help. Nothing this way buys can be gathered.
        var none = CrossWays.Of(Asking(TenOnions, 10_000_000) with { Limit = 1_000 });
        Assert.Null(none.Best);
        Assert.Matches("and your limit is 1,000\\. It helps to raise the limit, ask for fewer or ask only for the seeds\\.$", GrowPage.Why(none, none[CrossWayKind.Cheapest], TenOnions));
        Assert.Equal("Shown: the least it takes", GrowPage.Stands(none, none[CrossWayKind.Cheapest]).About);
    }

    [Fact]
    public void SaysWhatTheFirstStageTakes()
    {
        const string List = "Each stage has its own shopping list, with places and prices.";
        PlanStage stage = new(Now, [new(Seed(Krakka), 4, 0), new(Seed(Cabbage), 5, 1, 1, Now.AddDays(5)), new(Soils.Potting, 2, 2), new(Seed(Mimett), 4, 0, 4, Now.AddDays(5))]);
        Assert.Equal(List, GrowPage.Supplies(null, Offer));
        Assert.Equal($"{List} The first is 7 pieces for about 17,000 gil.", GrowPage.Supplies(stage, Offer));
        Assert.Equal($"{List} The first is 4 pieces for about 14,000 gil.", GrowPage.Supplies(stage, i => Offer(i).For(gathers: true)));
        Assert.Equal($"{List} The first is 7 pieces.", GrowPage.Supplies(stage, _ => new()));

        // What could be gathered as well is no gift: without a price nothing is said about gil (DalamudQA on PR 161).
        Assert.Equal($"{List} The first is 7 pieces.", GrowPage.Supplies(stage, _ => new(Findable: true, CanGather: true)));

        // What only comes for seals isn't bought either.
        Assert.Equal($"{List} Nothing has to be bought for the first.", GrowPage.Supplies(stage, _ => new() { Trade = "15 Allied Seals" }));
        Assert.Equal($"{List} You have everything for the first.", GrowPage.Supplies(new(Now, [new(1, 2, 2)]), Offer));
        Assert.Equal($"{List} Nothing has to be bought for the first.", GrowPage.Supplies(new(Now, [new(Seed(Cabbage), 4, 1)]), i => Offer(i).For(gathers: true)));
    }

    [Fact]
    public void SaysWhatsNeededBeforeTheFirstPatch()
    {
        Estate room = new() { Kind = EstateKind.Apartment, Nickname = "Kai's apartment" }, small = new() { Nickname = "Violet Rest" }, medium = new() { Nickname = "Amberdome" };
        PlotSize? Size(Estate home) => home == small ? PlotSize.Small : home == medium ? PlotSize.Medium : null;

        // A room has no yard, and the house with room for the most patches counts.
        Assert.Equal([false, false, false], GrowPage.First([room], Size, null, 51_000, 0).Select(s => s.Done));
        var steps = GrowPage.First([room, small, medium], Size, null, 51_234, 0);
        Assert.Equal([true, false, false], steps.Select(s => s.Done));
        Assert.Equal("Amberdome, a medium house. It has room for two patches.", steps[0].About);
        Assert.Equal("Eight beds, about 51,000 gil on the market board.", steps[1].About);

        // The Housing Merchant always has it, so the market board only counts when it's cheaper there.
        Assert.Equal("Eight beds, 48,000 gil at the Housing Merchant in any residential district.", GrowPage.First([small], Size, 48_000, 51_234, 0)[1].About);
        Assert.Equal("Eight beds, 48,000 gil at the Housing Merchant in any residential district.", GrowPage.First([small], Size, 48_000, null, 0)[1].About);
        Assert.Equal("Eight beds, about 31,000 gil on the market board.", GrowPage.First([small], Size, 48_000, 31_234, 0)[1].About);
        Assert.Equal("Violet Rest, a small house. It has room for one patch.", GrowPage.First([small], Size, null, null, 0)[0].About);
        Assert.Equal(("You have one.", true), (GrowPage.First([small], Size, 1, 1, 1)[1].About, GrowPage.First([small], Size, 1, 1, 1)[1].Done));
        Assert.Equal("Eight beds. None on the market board right now.", GrowPage.First([small], Size, null, null, 0)[1].About);

        var ways = CrossWays.Of(new CrossCourse([], [], Held, null, Now).Asking(Table, TenOnions, [new(null, PlanterKind.Deluxe)], Offer));
        Assert.Equal("A garden patch you still have to place", GrowPage.GardensOf(ways.Best!));
        Assert.StartsWith("A visit about ", GrowPage.PartOf(ways.Best!, TenOnions, Names), StringComparison.Ordinal);
    }
}
