using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The ways to ten Thavnairian Onions: what each costs, when it's done, and which one to go for (mock-up approved by Renomaly, 2026-12-25).</summary>
public class CrossWaysTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Apricot = 37, Onion = 50;

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));
    private static readonly GardenClock Clock = new(Now, TimeZoneInfo.CreateCustomTimeZone("Sydney", TimeSpan.FromHours(11), "Sydney", "Sydney"));
    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru), (Apricot, Mimett, Kukuru)]);
    private static readonly CropNames Names = new(Name, c => $"{Name(c)}s", c => $"{Name(c)} Seeds");
    private static readonly CrossAim TenOnions = new(Onion, 10, Crops: true);

    private readonly CrossPatch deluxe = new(new Estate { Id = Guid.NewGuid(), Nickname = "Amberdome" }, PlanterKind.Deluxe), oblong = new(new Estate { Id = Guid.NewGuid(), Nickname = "Frostlantern" }, PlanterKind.Oblong);

    // As in the mock-up: Krakka Roots at the merchant, three seeds to gather, and the onions' own seeds are dear.
    private readonly Dictionary<uint, SeedOffer> offers = new()
    {
        [Seed(Krakka)] = new(0, 3_480, true),
        [Seed(Cabbage)] = new(0, 900, true, Gathered: true),
        [Seed(Apple)] = new(0, 700, true, Gathered: true),
        [Seed(Fig)] = new(0, 1_500, true, Gathered: true),
        [Seed(Onion)] = new(0, 122_000),
        [Soils.Best.Item] = new(0, 1_190),
        [Soils.Potting] = new(14, 200, true),
    };

    private long? onions = 127_000;

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static string Name(Crop crop) => crop.Id switch { Krakka => "Krakka Root", Mimett => "Mimett Gourd", Onion => "Thavnairian Onion", Apricot => "Apricot", _ => $"Crop {crop.Id}" };

    private SeedOffer Offer(uint item) => offers.GetValueOrDefault(item) ?? new();

    private int Held(uint item) => Offer(item).Owned;

    private CrossChoice Ways(CrossAim aim, params CrossUse[] others)
    {
        CrossCourse course = new(others, [deluxe.Home!, oblong.Home!], Held, null, Now);
        return CrossWays.Of(Table, aim, [deluxe, oblong], course.Knowing(Table.Crossed, Held), Offer, onions, new HarvestLog().Chance(Soils.Best), Now);
    }

    [Fact]
    public void ThereAreFourWaysAndOneToGoFor()
    {
        var ways = Ways(TenOnions);
        Assert.Equal([CrossWayKind.Cheapest, CrossWayKind.Supplies, CrossWayKind.Fastest, CrossWayKind.Buy], ways.All.Select(w => w.Kind));
        Assert.Equal(["Cheapest overall", "Use my supplies", "Fastest to grow", "Buy instead"], ways.All.Select(w => CrossPage.NameOf(w.Kind)));

        var (cheapest, fastest, buy) = (ways[CrossWayKind.Cheapest], ways[CrossWayKind.Fastest], ways[CrossWayKind.Buy]);
        Assert.Equal(cheapest, ways.Best);
        Assert.InRange(cheapest.Spend, 100_000, 300_000);

        // Gathered seeds cost nothing. The soil in the bags does, but it's no spending.
        Assert.Equal(3, cheapest.Gathers);
        Assert.Equal(cheapest.Needs.Where(n => n.Item == Seed(Krakka) || n.Item == Soils.Best.Item).Sum(n => n.ToGet * n.Offer.Price!.Value) + (cheapest.Needs.Single(n => n.Item == Soils.Potting).ToGet * 200), cheapest.Spend);
        Assert.Equal(cheapest.Needs.Single(n => n.Item == Soils.Potting).Have * 200, cheapest.Supplies);
        Assert.Equal(cheapest.Spend + cheapest.Supplies, cheapest.Full);
        Assert.EndsWith("steps, three kinds to gather", CrossPage.About(cheapest, TenOnions), StringComparison.Ordinal);

        // Bought onion seeds grow at once, and take ten days.
        Assert.Empty(fastest.Route);
        Assert.Equal((1_220_000, 2_000), (fastest.Spend, fastest.Supplies));
        Assert.Equal("No crossing, grown from bought seeds", CrossPage.About(fastest, TenOnions));
        Assert.Equal("Tue 12 Jan", CrossPage.Range(fastest.Dates!, Clock));
        Assert.Equal((1_270_000, "Market board, 127,000 each"), (buy.Full, CrossPage.About(buy, TenOnions)));

        var (why, hurry) = CrossPage.Advice(ways, TenOnions);
        Assert.Matches("^it costs about 1,[01]\\d0,000 gil less than buying ten\\.$", why);
        Assert.Equal("Buying is fastest: Fastest to grow saves only 48,000 gil and takes ten days.", hurry);
        Assert.Equal("Starts now in Amberdome.", CrossPage.Starts(cheapest.Dates!, Clock));
    }

    [Fact]
    public void WhatThePlayerHasMakesItsOwnWay()
    {
        // Gourd and Kukuru seeds in the bags shorten it. They're worth a lot, so using them isn't the cheapest.
        offers[Seed(Mimett)] = new(9, 40_000);
        offers[Seed(Kukuru)] = new(9, 40_000);
        offers[Seed(Onion)] = new(7, 122_000);
        var ways = Ways(TenOnions);
        var (cheapest, supplies) = (ways[CrossWayKind.Cheapest], ways[CrossWayKind.Supplies]);
        Assert.True(supplies.Supplies > 7 * 122_000);
        Assert.True(supplies.Spend <= cheapest.Spend);
        Assert.True(cheapest.Full <= supplies.Full);
        Assert.Equal(ways[CrossWayKind.Buy], ways.Best);
    }

    [Fact]
    public void BuyingIsTheWayWhenGrowingSavesNothing()
    {
        onions = 9_000;
        var ways = Ways(TenOnions);
        Assert.Equal(ways[CrossWayKind.Buy], ways.Best);
        Assert.Matches("^growing them yourself (saves only|costs) [\\d,]+ gil( more)? and takes ", CrossPage.Advice(ways, TenOnions).Why);

        // Nobody sells them, and then there's nothing to compare with.
        onions = null;
        ways = Ways(TenOnions);
        Assert.False(ways[CrossWayKind.Buy].Works);
        Assert.Equal(CrossWayKind.Cheapest, ways.Best!.Kind);
        Assert.Equal("None on the market board", CrossPage.About(ways[CrossWayKind.Buy], TenOnions));
        Assert.StartsWith("it costs the least", CrossPage.Advice(ways, TenOnions).Why, StringComparison.Ordinal);
    }

    [Fact]
    public void SeedsNobodySellsAreSaidAndCostAWayItsPlace()
    {
        offers[Seed(Fig)] = new();
        var ways = Ways(new(Onion, 10));
        Assert.Equal(1, ways[CrossWayKind.Cheapest].Unpriced);
        Assert.EndsWith("one kind not for sale", CrossPage.About(ways[CrossWayKind.Cheapest], new(Onion, 10)), StringComparison.Ordinal);

        // For the onions themselves their own seeds are for sale, so that comes first.
        Assert.Empty(Ways(TenOnions)[CrossWayKind.Cheapest].Route);
    }

    [Fact]
    public void WithoutAWayOnlyBuyingIsLeft()
    {
        var krakka = Ways(new(Krakka, 5));
        Assert.Equal([CrossWayKind.Buy], krakka.All.Select(w => w.Kind));
        Assert.Equal("they can't be grown from available seeds.", CrossPage.Advice(krakka, new(Krakka, 5)).Why);
        onions = null;
        Assert.Null(Ways(new(Krakka, 5)).Best);
    }

    [Fact]
    public void AnotherPlansPatchesComeLater()
    {
        CrossUse first = new() { Target = Mimett, Wanted = 5, StartedAt = Now, Route = new() { [Mimett] = Table.For(Mimett)[0] } };
        deluxe.Home!.Garden = new();
        deluxe.Home.Garden.Planter(PlanterKind.Deluxe, 1).Beds.ForEach(b => b.Clear(Now));
        var after = Ways(new(Onion, 10), first)[CrossWayKind.Cheapest].Dates!;
        Assert.Equal("Frostlantern", after.Growths[0].Patch.Home!.Nickname);
        Assert.True(after.Middle > Ways(new(Onion, 10))[CrossWayKind.Cheapest].Dates!.Middle);
    }

    [Fact]
    public void SaysWhatAPatchCanGive()
    {
        HarvestLog log = new() { Crosses = [new() { One = Kukuru, Other = Mimett, Soil = Soils.Best.Item, Tried = 19, Gave = new() { [Onion] = 9, [Apricot] = 6 } }] };
        var pair = Table.For(Onion)[0];
        Assert.Equal(
            [("Any crossbred seed", "89%"), ("Thavnairian Onion Seeds", "45%"), ("Your own success rate", "47%, 9 of 19"), ("Otherwise it gives", "Apricot"), ("Likely from 5 beds", "about 2 seeds")],
            CrossPage.CanGive(pair, Crops.Find(Onion)!, 5, Soils.Best, log, Names));
        var sure = CrossPage.CanGive(Table.For(Kukuru)[0], Crops.Find(Kukuru)!, 7, Soils.Best, null, Names);
        Assert.Equal(["89%", "89%", "nothing harvested yet", "nothing else", "about 6 seeds"], sure.Select(s => s.Words));

        // Two kinds of crops of which only one has a seed for them.
        var half = CrossPage.CanGive(new(Mimett, Fig, [Kukuru]), Crops.Find(Kukuru)!, 7, Soils.Best, null, Names);
        Assert.Equal(["89%", "45%", "nothing harvested yet", "no seed", "about 3 seeds"], half.Select(s => s.Words));
    }

    [Fact]
    public void SaysTimesInFewWords()
    {
        Assert.Equal(["a day", "four days", "a week", "ten days", "two weeks", "17 days", "three weeks"], new[] { 1, 4, 7, 10, 14, 17, 21 }.Select(d => CrossPage.Days(TimeSpan.FromDays(d))));
        Assert.Equal(["13 to 24 Feb", "28 Mar to 12 Apr", "Tue 12 Jan"], new[] { (42, 53), (85, 100), (10, 10) }.Select(d => Clock.Between(Now.AddDays(d.Item1), Now.AddDays(d.Item2))));
        Assert.Equal(["One Thavnairian Onion", "Seven Thavnairian Onion seeds", "One Thavnairian Onion seed"], new CrossAim[] { new(Onion, 1, true), new(Onion, 7), new(Onion, 1) }.Select(a => CrossPage.TitleOf(a, Names)));
    }

    [Fact]
    public void SaysWhichPlanGoesFirst()
    {
        CrossKept roots = new(1, 6, [(6, 9), (0, 4)]), enough = new(1, 9, [(9, 9), (0, 0), (0, 4)]), soil = new(2, 0, [(0, 9), (0, 4)]);
        Assert.Equal(("Two plans need Krakka Root Seeds", "New ones go to plan 1 until it has all it needs, then to plan 2."), CrossPage.Contest([roots], Name));
        Assert.Equal(("Two plans need Krakka Root Seeds", "Plan 1 has all it needs. New ones go to plan 3."), CrossPage.Contest([enough], Name));
        Assert.Equal(("Two plans need the same materials", "Krakka Root Seeds and Grade 3 Thanalan Topsoil go to plan 1 first, then to plan 2."), CrossPage.Contest([roots, soil], Name));

        static string Name(uint item) => item == 1 ? "Krakka Root Seeds" : "Grade 3 Thanalan Topsoil";
    }

    /// <summary>The game writes more of an item in small letters, for the middle of a sentence.</summary>
    [Fact]
    public void MoreOfACropAreWrittenLikeOneOfIt()
    {
        Assert.Equal("Krakka Roots", CropNames.Titled("krakka roots", "Krakka Root"));
        Assert.Equal("Thavnairian Onions", CropNames.Titled("Thavnairian onions", "Thavnairian Onion"));
        Assert.Equal("Bunches of Lowland Grapes", CropNames.Titled("bunches of lowland grapes", "Bunch of Lowland Grapes"));
        Assert.Equal("Almonds", CropNames.Titled(string.Empty, "Almonds"));
    }

    [Fact]
    public void TheHeaderCountsThePlans()
    {
        CrossUse going = new() { Target = Onion, Wanted = 10, Crops = true }, paused = new() { Target = Mimett, Wanted = 5, Paused = true }, done = new() { Target = Mimett, Wanted = 5, DoneAt = Now };
        Assert.Equal(("One plan: ten Thavnairian Onions", "1 plan"), Words(going));
        Assert.Equal(("One plan, paused: five Mimett Gourd seeds", "1 plan, paused"), Words(paused));
        Assert.Equal(("Two plans under way, one paused", "2 plans, 1 paused"), Words(going, going, paused));
        Assert.Equal(("One plan under way, one done", "1 plan, 1 done"), Words(going, done));
        Assert.Equal(("Nothing planned yet", "No plans yet"), Words());

        static (string, string) Words(params CrossUse[] uses) => CrossPage.Heading(uses, Names) is var words ? (words.Line, words.Short) : default;
    }
}
