using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The ways to ten Thavnairian Onions: what each costs, when it's done, and which one to go for (mock-up approved by Renomaly, 2026-12-25).</summary>
public partial class CrossWaysTests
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
        [Seed(Cabbage)] = new(0, 900, true, CanGather: true),
        [Seed(Apple)] = new(0, 700, true, CanGather: true),
        [Seed(Fig)] = new(0, 1_500, true, CanGather: true),
        [Seed(Onion)] = new(0, 122_000),
        [Soils.Best.Item] = new(0, 1_190),
        [Soils.Potting] = new(14, 200, true),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static string Name(Crop crop) => crop.Id switch { Krakka => "Krakka Root", Mimett => "Mimett Gourd", Onion => "Thavnairian Onion", Apricot => "Apricot", _ => $"Crop {crop.Id}" };

    private SeedOffer Offer(uint item) => offers.GetValueOrDefault(item) ?? new();

    private int Held(uint item) => Offer(item).Owned;

    private CrossAsking Asking(CrossAim aim, long purse = long.MaxValue, params CrossUse[] others) =>
        new CrossCourse(others, [deluxe.Home!, oblong.Home!], Held, null, Now).Asking(Table, aim, [deluxe, oblong], Offer, purse);

    private CrossChoice Ways(CrossAim aim, long purse = long.MaxValue, params CrossUse[] others) => CrossWays.Of(Asking(aim, purse, others));

    private long? Onions
    {
        set => offers[Crops.Find(Onion)!.Item] = new(0, value);
    }

    [Fact]
    public void ThereAreFourWaysAndOneToGoFor()
    {
        var ways = Ways(TenOnions);
        Assert.Equal([CrossWayKind.Balanced, CrossWayKind.Cheapest, CrossWayKind.Fastest, CrossWayKind.Buy], ways.All.Select(w => w.Kind));
        Assert.Equal(["Balanced", "Cheapest", "Fastest to grow", "Buy instead"], ways.All.Select(w => CrossPage.NameOf(w.Kind)));
        var (best, cheapest, fastest, buy) = (ways[CrossWayKind.Balanced], ways[CrossWayKind.Cheapest], ways[CrossWayKind.Fastest], ways[CrossWayKind.Buy]);
        Assert.Equal(best, ways.Best);
        Assert.InRange(best.Spend, 100_000, 200_000);

        // The cheapest way is no more than that, and takes longer.
        Assert.True(cheapest.Spend <= best.Spend && cheapest.Dates!.Middle >= best.Dates!.Middle);
        Assert.Equal(cheapest.Spend + cheapest.Supplies, cheapest.Full);

        // Bought onion seeds grow at once, and take ten days. The soil in the bags is worth something, but it's no spending.
        Assert.Empty(fastest.Strategy.Crosses);
        Assert.Equal((1_220_000, 2_000), (fastest.Spend, fastest.Supplies));
        Assert.Equal("From bought seeds", CrossPage.About(fastest, TenOnions, ways));
        Assert.Equal("Tue 12 Jan", CrossPage.Range(fastest.Dates!, Clock));
        Assert.Equal((1_270_000, "Market board, 127,000 each"), (buy.Full, CrossPage.About(buy, TenOnions, ways)));
        Assert.Equal("Two gardens, a visit a day", CrossPage.About(best, TenOnions, ways));
        Assert.Matches("^([A-Z].+ later, )?([\\d,]+ less|The same as Balanced)$", CrossPage.About(cheapest, TenOnions, ways).Replace("[\\d,]+ less", "less", StringComparison.Ordinal));

        Assert.Matches("^([A-Z].+ sooner than the cheapest way, for about [\\d,]+ gil more|Growing costs far less than buying them)\\.$", GrowPage.Why(ways, best, TenOnions));
        Assert.Matches("^Ready at once, for about 1,[12]\\d0,000 gil more than the recommended plan\\.$", GrowPage.Why(ways, buy, TenOnions));
        Assert.Matches("^Starts now in (Amberdome|Frostlantern)( and (Amberdome|Frostlantern))?\\.$", CrossPage.Starts(cheapest.Dates!, Clock));
    }

    [Fact]
    public void EveryWayComesFromTheSameCalculation()
    {
        var asking = Asking(TenOnions);
        var ways = CrossWays.Of(asking);
        foreach (var way in ways.All.Where(w => w.Kind != CrossWayKind.Buy))
        {
            // A strategy says all there is to know: who made it is none of it.
            var own = way.Strategy.Copy();
            (own.Name, own.Custom) = ("Mine", true);
            var again = CrossWays.Of(asking, own)!;
            Assert.Equal((way.Spend, way.Supplies, way.Steps, way.Dates!.Middle, way.Visits), (again.Spend, again.Supplies, again.Steps, again.Dates!.Middle, again.Visits));
        }
    }

    [Fact]
    public void NoneOfTheOthersIsBetterThanTheOneToGoFor()
    {
        foreach (var (target, crops) in new[] { (Onion, true), (Onion, false), (Kukuru, false), (Mimett, true) })
        {
            CrossSearch search = new(Asking(new(target, 10, crops)));
            var ways = CrossWays.Of(search);
            var tried = search.Tried(ways[CrossWayKind.Balanced].Strategy, CrossOutlook.Tries)!;
            double Weighed(CrossRated way) => CrossWays.Score(way.Spend, way.Days, way.Visits, ways.Day);

            // All it looked at, with luck, and everything one step from the best that it may have missed.
            var others = search.All.OrderBy(Weighed).Take(60).Select(w => w.Strategy).Concat(search.Beside(tried.Strategy)).DistinctBy(s => s.Key).ToList();
            var best = others.Select(s => search.Rate(s) is null ? null : search.Tried(s, CrossOutlook.Tries)).OfType<CrossRated>().Min(Weighed);
            Assert.True(Weighed(tried) <= best * 1.02, $"{target}: {Weighed(tried):N0} is more than {best:N0}");
            Assert.All(ways.All.Where(w => w.Dates is not null), w => Assert.True(ways[CrossWayKind.Cheapest].Spend <= w.Spend * 1.02, $"{target}: {w.Kind} costs {w.Spend:N0}"));
            Assert.All(ways.All.Where(w => w.Dates is not null), w => Assert.True(ways[CrossWayKind.Fastest].Dates!.Days <= w.Dates!.Days * 1.02, $"{target}: {w.Kind} takes {w.Dates!.Days}"));
        }
    }

    [Fact]
    public void WhatThePlayerHasIsUsedFirst()
    {
        // Gourd and Kukuru seeds in the bags save days and gil, and what they're worth is said apart from that.
        var before = Ways(TenOnions).Best!;
        offers[Seed(Mimett)] = new(9, 40_000);
        offers[Seed(Kukuru)] = new(9, 40_000);
        var ways = Ways(TenOnions);
        Assert.True(ways.Best!.Spend < before.Spend && ways.Best.Dates!.Middle < before.Dates!.Middle);
        Assert.True(ways.Best.Supplies >= 8 * 40_000);

        // With seven onion seeds there are only three to come by.
        offers[Seed(Onion)] = new(7, 122_000);
        Assert.True(Ways(TenOnions).Best!.Spend < ways.Best.Spend);
    }

    [Fact]
    public void BuyingIsTheWayWhenGrowingSavesTooLittle()
    {
        Onions = 9_000;
        var ways = Ways(TenOnions);
        Assert.Equal(ways[CrossWayKind.Buy], ways.Best);
        Assert.Matches("^Growing them yourself (saves only|costs) about [\\d,]+ gil( more)? and takes ", GrowPage.Why(ways, ways.Best!, TenOnions));

        // Nobody sells them, and then there's nothing to compare with.
        Onions = null;
        ways = Ways(TenOnions);
        Assert.False(ways[CrossWayKind.Buy].Works);
        Assert.Equal(CrossWayKind.Balanced, ways.Best!.Kind);
        Assert.Equal("None on the market board", CrossPage.About(ways[CrossWayKind.Buy], TenOnions, ways));
        Assert.Matches("^(It costs the least, and there are none on the market board|.+ sooner than the cheapest way, for about [\\d,]+ gil more)\\.$", GrowPage.Why(ways, ways.Best, TenOnions));
        Assert.Equal(new GrowFigure("On the market board", "None"), GrowPage.Figures(ways, ways.Best, TenOnions, Clock)[2]);
    }

    [Fact]
    public void AWayThePlayerCantPayForIsNeverTheOneToGoFor()
    {
        Cheaply();
        var rich = Ways(TenOnions);
        var (best, cheapest) = (rich.Best!, rich[CrossWayKind.Cheapest]);
        Assert.True(best.Spend > cheapest.Spend);

        // Too little for the balanced one, and enough for the cheapest.
        var purse = (best.Spend + cheapest.Spend) / 2;
        var less = Ways(TenOnions, purse);
        Assert.True(less.Best!.Spend <= purse, $"{less.Best.Spend} is more than {purse}");
        Assert.Equal(CrossWayKind.Balanced, less.Best.Kind);
        Assert.NotEqual(best.Strategy.Key, less.Best.Strategy.Key);

        // Not even that. The ways are still shown, and it says what's missing.
        var poor = Ways(TenOnions, 1_000);
        Assert.Null(poor.Best);
        Assert.Equal(4, poor.All.Count);
        Assert.Equal("None recommended", GrowPage.Stands(poor, poor[CrossWayKind.Cheapest]).Title);
        Assert.Matches("^The least it takes is about [\\d,]+ gil, and you have 1,000\\. It helps to (gather supplies yourself, )?ask for fewer or ask only for the seeds\\.$", GrowPage.Why(poor, poor[CrossWayKind.Cheapest], TenOnions));
        Assert.Null(Ways(new(Krakka, 5), 499).Best);
    }

    // Bought gourd seeds save a round of crossing for a few thousand gil.
    private void Cheaply()
    {
        offers[Seed(Mimett)] = new(0, 900);
        offers[Seed(Kukuru)] = new(0, 900);
        offers[Seed(Krakka)] = new(0, 100, true);
        offers[Seed(Cabbage)] = offers[Seed(Apple)] = offers[Seed(Fig)] = new(0, 50, true);
    }

    [Fact]
    public void AFasterWayWinsOverOneThatsALittleCheaper()
    {
        Cheaply();
        offers[Soils.ForCrossing[1].Item] = new(0, 300, true);
        var ways = Ways(TenOnions);
        var (best, cheapest) = (ways.Best!, ways[CrossWayKind.Cheapest]);
        Assert.Equal(CrossWayKind.Balanced, best.Kind);
        Assert.True(best.Dates!.Middle < cheapest.Dates!.Middle && best.Spend > cheapest.Spend);
        Assert.Matches("^[A-Z][a-z0-9 ]+ sooner than the cheapest way, for about [\\d,]+ gil more\\.$", GrowPage.Why(ways, best, TenOnions));
        Assert.Matches("^[A-Z][a-z0-9 ]+ later than the recommended plan, for about [\\d,]+ gil less\\.$", GrowPage.Why(ways, cheapest, TenOnions));
        Assert.Matches("^[A-Z0-9][a-z0-9 ]+ later, [\\d,]+ less$", CrossPage.About(cheapest, TenOnions, ways));
    }

    [Fact]
    public void SeedsNobodySellsAreCrossedOrDoWithout()
    {
        // No figs, so no Kukurus and no onion seeds: only the onions themselves are left to grow, from bought seeds.
        offers[Seed(Fig)] = new();
        Assert.Equal([CrossWayKind.Buy], Ways(new(Onion, 10)).All.Select(w => w.Kind));
        Assert.All(Ways(TenOnions).All, w => Assert.Empty(w.Strategy.Crosses));

        // The player's own strategy is played all the same, and it's said what's missing.
        var way = CrossWays.Of(Asking(TenOnions), CrossStrategy.Of(new Dictionary<int, CrossPair> { [Onion] = Table.For(Onion)[0], [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[0] }))!;
        Assert.Equal((1, false), (way.Unpriced, way.Works));
        Assert.Equal("One kind not for sale", CrossPage.About(way, TenOnions, new([way], null)));
    }

    [Fact]
    public void WithoutAWayOnlyBuyingIsLeft()
    {
        CrossAim krakkas = new(Krakka, 5);
        var krakka = Ways(krakkas);
        Assert.Equal([CrossWayKind.Buy], krakka.All.Select(w => w.Kind));
        Assert.Equal("They can't be grown from seeds you can get.", GrowPage.Why(krakka, krakka.Best!, krakkas));
        Assert.Empty(GrowPage.Others(krakka, krakka.Best!));
        Assert.Equal(("Recommended", "The only way right now"), GrowPage.Stands(krakka, krakka.Best!));
        Assert.Equal((string.Empty, string.Empty), GrowPage.Gathering(krakka, krakka.Best!, gathers: false));
        offers[Seed(Krakka)] = new();
        Assert.Null(Ways(krakkas).Best);
    }

    [Fact]
    public void AnotherPlansPatchesComeLater()
    {
        CrossUse first = new() { Target = Mimett, Wanted = 5, StartedAt = Now, Strategy = CrossStrategy.Of(new Dictionary<int, CrossPair> { [Mimett] = Table.For(Mimett)[0] }) };
        deluxe.Home!.Garden = new();
        deluxe.Home.Garden.Planter(PlanterKind.Deluxe, 1).Beds.ForEach(b => b.Clear(Now));
        var asking = Asking(new(Onion, 10), long.MaxValue, first);
        Assert.True(asking.Patches.Single(p => p.Kind == PlanterKind.Deluxe).FreeAt > Now.AddDays(5));
        var after = CrossWays.Of(asking)[CrossWayKind.Cheapest].Dates!;
        Assert.Equal("Frostlantern", after.Growths[0].Patch.Home!.Nickname);
        Assert.True(CrossWays.Of(asking)[CrossWayKind.Fastest].Dates!.Middle > Ways(new(Onion, 10))[CrossWayKind.Fastest].Dates!.Middle);
    }

    /// <summary>A strategy can name its layout. Four and four, and five beside three with partners that stay, are played with the same luck.</summary>
    [Fact]
    public void FourAndFourAndFiveBesideThreeAreHeldAgainstEachOther()
    {
        var asking = Asking(new(Kukuru, 20));
        CrossStrategy turns = CrossStrategy.Of(new Dictionary<int, CrossPair> { [Kukuru] = Table.For(Kukuru)[0] }), stays = turns.Copy();
        stays.Crosses[Kukuru].Layout = CrossLayout.OtherStays;
        var (one, other) = (CrossWays.Of(asking, turns)!, CrossWays.Of(asking, stays)!);
        Assert.NotEqual(one.Dates!.Days, other.Dates!.Days);

        // Partners that stay take fewer seeds and less soil for each cross.
        Assert.True(other.Needs.Single(n => n.Crop?.Id == Fig).Need < one.Needs.Single(n => n.Crop?.Id == Fig).Need);
        Assert.Equal(CrossLayout.OtherStays, stays.Copy().Crosses[Kukuru].Layout);
    }

    [Fact]
    public void SaysWhatAPatchCanGive()
    {
        HarvestLog log = new() { Crosses = [new() { One = Kukuru, Other = Mimett, Soil = Soils.Best.Item, Tried = 19, Gave = new() { [Onion] = 9, [Apricot] = 6 } }] };
        var pair = Table.For(Onion)[0];
        Assert.Equal(
            [("Any crossbred seed", "89% per bed"), ("Thavnairian Onion Seeds", "45% per bed"), ("Your own success rate", "47%, 9 of 19"), ("Otherwise it gives", "Apricot"), ("Likely from 5 beds", "about 2 seeds")],
            CrossPage.CanGive(pair, Crops.Find(Onion)!, 5, Soils.Best, log, Names));
        var sure = CrossPage.CanGive(Table.For(Kukuru)[0], Crops.Find(Kukuru)!, 7, Soils.Best, null, Names);
        Assert.Equal(["89% per bed", "89% per bed", "nothing harvested yet", "nothing else", "about 6 seeds"], sure.Select(s => s.Words));

        // Two kinds of crops of which only one has a seed for them.
        var half = CrossPage.CanGive(new(Mimett, Fig, [Kukuru]), Crops.Find(Kukuru)!, 7, Soils.Best, null, Names);
        Assert.Equal(["89% per bed", "45% per bed", "nothing harvested yet", "no seed", "about 3 seeds"], half.Select(s => s.Words));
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

    /// <summary>All strategies of a search are played on the same objects. What one of them left there must never show in the next.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStrategyGoesTheSameWhateverWasPlayedBefore(bool keeps)
    {
        var asking = Asking(TenOnions with { Keeps = keeps });
        CrossSearch search = new(asking);
        var some = search.Beside(CrossWays.Of(search).Best!.Strategy).DistinctBy(s => s.Key).Take(40).ToList();
        foreach (var strategy in some)
        {
            CrossSearch alone = new(asking);
            Assert.Equal(alone.Rate(strategy) is { } average ? Figures(average) : null, search.Rate(strategy) is { } known ? Figures(known) : null);
            Assert.Equal(alone.Tried(strategy, 24) is { } lucky ? Figures(lucky) : null, search.Tried(strategy, 24) is { } tried ? Figures(tried) : null);
        }

        Assert.Contains(some, s => search.Rate(s) is not null);

        static (double, double, double, DateTimeOffset, CrossFlow?)? Figures(CrossRated way) => (way.Spend, way.Days, way.Visits, way.At, way.Flow);
    }

    /// <summary>Looking for some strategies only is the same as when all others are the worst there are.</summary>
    [Fact]
    public void FindsTheBestOfThoseThatAreLookedFor()
    {
        var asking = Asking(TenOnions);
        foreach (var (only, there) in new (Func<CrossStrategy, bool>, bool)[] { (s => s.Crosses.ContainsKey(Onion), true), (s => s.Crosses.TryGetValue(Onion, out var rule) && rule.Layout != CrossLayout.ByTurns, true), (s => s.Crosses.Count == 0, true), (_ => false, false) })
        {
            var (found, same) = (new CrossSearch(asking).Best(w => w.Spend, only), new CrossSearch(asking).Best(w => only(w.Strategy) ? w.Spend : double.PositiveInfinity));
            Assert.Equal(there, only(found!.Strategy));
            Assert.Equal((same!.Strategy.Key, same.Spend, same.Days), (found.Strategy.Key, found.Spend, found.Days));
        }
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
