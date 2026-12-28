using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Several plans at once: what's kept for each, in which order they go, and what one may change by itself.</summary>
public class CrossSharesTests
{
    private const int Krakka = 49, Mimett = 46, Kukuru = 36, Apricot = 37, Onion = 50, Glazenut = 42;

    private static readonly DateTimeOffset Now = new(2027, 1, 21, 19, 0, 0, TimeSpan.FromHours(11));

    private readonly Estate amberdome = Home("Amberdome", PlanterKind.Deluxe), hanami = Home("Hanami House", PlanterKind.Round);
    private readonly Dictionary<uint, int> bags = [];
    private readonly CrossUse onions, glazenuts;

    /// <summary>Initializes a new instance of the <see cref="CrossSharesTests"/> class: both plans need Kukuru Beans, and both want Amberdome.</summary>
    public CrossSharesTests()
    {
        onions = Use(Onion, 7, (1, amberdome, Mimett, Kukuru));
        glazenuts = Use(Glazenut, 6, (1, hanami, Kukuru, Apricot), (2, amberdome, Glazenut, Apricot));
        (bags[Seed(Mimett)], bags[Seed(Kukuru)], bags[Seed(Apricot)]) = (4, 5, 7);
        (bags[Soils.Best.Item], bags[Soils.Potting]) = (12, 9);
    }

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static Estate Home(string name, PlanterKind kind)
    {
        var home = new Estate { Id = Guid.NewGuid(), Nickname = name, World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9, Garden = new() };
        home.Garden.Planter(kind, 1).Beds.ForEach(b => b.Clear(Now.AddDays(-1)));
        return home;
    }

    private static CrossUse Use(int target, int wanted, params (int Step, Estate Home, int One, int Other)[] steps) => new()
    {
        Target = target,
        Wanted = wanted,
        StartedAt = Now.AddHours(-1),
        Strategy = CrossStrategy.Of(new Dictionary<int, CrossPair> { [target] = new(steps[0].One, steps[0].Other, [target]) }),
        Plantings = [.. steps.SelectMany(s => ByTurns(s.Step, s.Home, s.One, s.Other, target))],
    };

    // Both crops of a cross, one in every other bed.
    private static CrossPlanting[] ByTurns(int step, Estate home, int one, int other, int gives)
    {
        var (ofOne, ofOther) = CrossBeds.Of(home.Garden!.Planters[0].Kind, CrossLayout.ByTurns);
        CrossPlanting Of(int crop, int beside, BedSet beds) => new() { Step = step, Home = home.Id, Crop = crop, Beside = beside, Gives = gives, Soil = Soils.Best.Item, Beds = [.. beds.Numbers], Alone = beds.Has(1) ? [1] : [] };
        return [Of(one, other, ofOne), Of(other, one, ofOther)];
    }

    private static CrossTurn TurnOf(int target, int wanted, CrossPair pair, IReadOnlyList<CrossPatch> patches, bool crops = false) =>
        new(new(new(target, wanted, crops), CrossStrategy.Of(new Dictionary<int, CrossPair> { [target] = pair }), patches, CrossOutlook.Even), []);

    private CrossShares Shares(params CrossUse[] order) => new(order, [amberdome, hanami], i => bags.GetValueOrDefault(i), Now);

    private static string Plants(CrossShares shares, Estate home) => string.Join(" ", shares.In(home, harvests: true).Steps.Select(s => s.Crop!.Id));

    [Fact]
    public void TheFirstPlanGetsWhatItNeedsFirst()
    {
        var shares = Shares(onions, glazenuts);
        var kukuru = shares.Kept.Single(k => k.Item == Seed(Kukuru));

        // Four of the onions' beds, and two of the glazenuts'. One is left over for them.
        Assert.Equal([(4, 4), (1, 2)], kukuru.Plans);
        Assert.Equal((5, 0, 1, true), (kukuru.Held, kukuru.Free, kukuru.Missing, kukuru.Contested));

        // The other way round it's the onions that lack one.
        Assert.Equal([(2, 2), (3, 4)], Shares(glazenuts, onions).Kept.Single(k => k.Item == Seed(Kukuru)).Plans);

        // Seeds only one plan needs are no reason for a word, and what's over is free.
        var apricot = shares.Kept.Single(k => k.Item == Seed(Apricot));
        Assert.Equal([(0, 0), (6, 6)], apricot.Plans);
        Assert.Equal((1, false), (apricot.Free, apricot.Contested));
        Assert.Equal((1, 6, 0), (shares.Free(Seed(Apricot)), shares.Of(glazenuts, Seed(Apricot)), shares.Of(onions, Seed(Apricot))));
    }

    [Fact]
    public void EachCrossGetsTheSoilItsStrategyNames()
    {
        // The second plan crosses in the cheaper soil, so it takes none of the first one's.
        glazenuts.Plantings.ForEach(p => p.Soil = Soils.ForCrossing[1].Item);
        (bags[Soils.Best.Item], bags[Soils.ForCrossing[1].Item]) = (5, 4);
        var shares = Shares(onions, glazenuts);
        Assert.Equal([(5, 7), (0, 0)], shares.Kept.Single(k => k.Item == Soils.Best.Item).Plans);
        Assert.Equal([(0, 0), (4, 10)], shares.Kept.Single(k => k.Item == Soils.ForCrossing[1].Item).Plans);
        Assert.Equal([(Soils.Best.Item, 7, 2), (Soils.ForCrossing[1].Item, 10, 6)], shares.ToGet.Where(g => Soils.Crossing(g.Item) is not null).OrderByDescending(g => g.Item));
    }

    [Fact]
    public void OnlyTheFirstSeedsOfWhatItCrossesAreBought()
    {
        // The onions' own strategy also crosses the gourds and buys three to start with. One came out of a harvest since.
        onions.Strategy.Crosses[Mimett] = CrossRule.Of(new(Krakka, 9, [Mimett]));
        onions.Strategy.Starts[Mimett] = 3;
        bags[Seed(Mimett)] = 1;
        Assert.Equal([(Seed(Mimett), 3, 2)], Shares(onions).ToGet.Where(g => g.Item == Seed(Mimett)));
        onions.Had[Seed(Mimett)] = 1;
        Assert.Equal([(Seed(Mimett), 4, 3)], Shares(onions).ToGet.Where(g => g.Item == Seed(Mimett)));
        onions.Strategy.Starts.Clear();
        Assert.DoesNotContain(Shares(onions).ToGet, g => g.Item == Seed(Mimett));
    }

    [Fact]
    public void WhatThePlanIsForIsKeptForItToo()
    {
        bags[Seed(Onion)] = 3;
        Assert.Equal([(3, 7)], Shares(onions).Kept.Single(k => k.Item == Seed(Onion)).Plans);
    }

    [Fact]
    public void APatchBelongsToOnePlanAtATime()
    {
        var shares = Shares(onions, glazenuts);
        Assert.Equal([onions, glazenuts], shares.Queue(amberdome.Id, 1));
        Assert.Equal([glazenuts], shares.Queue(hanami.Id, 1));
        Assert.Equal(string.Join(" ", Enumerable.Repeat($"{Mimett} {Kukuru}", 4)), Plants(shares, amberdome));

        // One Kukuru Bean is left for the first cross of the glazenuts, and it says what's missing.
        var there = shares.In(hanami, harvests: true);
        Assert.Equal([Kukuru, Apricot], there.Steps.Select(s => s.Crop!.Id));
        Assert.Equal(Seed(Kukuru), there.Lacks);
        Assert.Equal([1], there.Patches);
    }

    [Fact]
    public void SaysWhatAnotherOrderChanges()
    {
        CropNames names = new(c => c.Id == Onion ? "Thavnairian Onion" : "Glazenut", c => c.Id == Onion ? "Thavnairian Onions" : "Glazenuts", c => $"{c.Id} seeds");
        GardenClock clock = new(Now, TimeZoneInfo.CreateCustomTimeZone("Sydney", TimeSpan.FromHours(11), "Sydney", "Sydney"));
        (onions.Crops, glazenuts.Crops) = (true, true);
        CrossPatch deluxe = new(amberdome, PlanterKind.Deluxe), round = new(hanami, PlanterKind.Round);
        CrossDates Dates(int early, int late, params (CrossPatch Patch, int From)[] growths) =>
            new([.. growths.Select(g => new CrossGrowth(g.Patch, Onion, 0, Onion, BedSet.Of([1, 2, 3, 4]), Now.AddDays(g.From), Now.AddDays(g.From + 5), 4))], Now.AddDays(early), Now.AddDays((early + late) / 2), Now.AddDays(late));
        var (first, second) = (Dates(23, 34, (deluxe, 0), (deluxe, 6)), Dates(44, 55, (round, 0), (deluxe, 23)));
        var (later, sooner) = (Dates(34, 45, (deluxe, 12)), Dates(30, 41, (round, 0), (deluxe, 1)));

        // The glazenuts go first: two more Kukuru Beans, soil and Amberdome are theirs then.
        var items = CrossOrder.Items(glazenuts, Shares(onions, glazenuts), Shares(glazenuts, onions));
        Assert.Contains((Seed(Kukuru), 1), items);
        Assert.DoesNotContain(items, i => i.Item == Seed(Apricot));
        var patches = CrossOrder.Patches(glazenuts, [(onions, first), (glazenuts, second)], [(glazenuts, sooner), (onions, later)]);
        Assert.Equal([(deluxe, Now.AddDays(1))], patches);
        Assert.Equal("1 Royal Kukuru Seeds and Amberdome from Fri 22 Jan", CrossOrder.Gets([(Seed(Kukuru), 1)], patches, _ => "Royal Kukuru Seeds", clock));
        Assert.Equal([("14 days sooner", Core.Look.Tone.Good), ("11 days later", Core.Look.Tone.Attention), ("Same date", Core.Look.Tone.Plain), (string.Empty, Core.Look.Tone.Plain)], new[] { CrossOrder.Later(second, sooner), CrossOrder.Later(first, later), CrossOrder.Later(first, first), CrossOrder.Later(first, null) }.Select(CrossOrder.Shift));

        // A new plan can go after the others, before them, or where none of them is.
        Assert.Equal(["After Thavnairian Onions", "Before Thavnairian Onions", "Only in Hanami House"], Enum.GetValues<CrossPlace>().Select(p => CrossOrder.NameOf(p, [onions], [hanami], names)));
        Assert.Equal("After the other plans", CrossOrder.NameOf(CrossPlace.After, [onions, glazenuts], [], names));
        Assert.Equal("Starts now · Ready 6 to 17 Mar", CrossOrder.About(CrossPlace.After, second, [], names, clock));
        Assert.Equal("Starts now · Ready 20 Feb to 3 Mar · Thavnairian Onions 11 days later", CrossOrder.About(CrossPlace.Before, sooner, [(onions, 11)], names, clock));
        Assert.Equal("Starts 2 Feb · Ready 24 Feb to 7 Mar · Delays no other plan", CrossOrder.About(CrossPlace.Before, later, [(onions, 0)], names, clock));
        Assert.Equal("Starts 2 Feb · Ready 24 Feb to 7 Mar · Other plans up to 11 days later", CrossOrder.About(CrossPlace.Before, later, [(onions, 1), (glazenuts, 11)], names, clock));
        Assert.Equal("Shares no beds · Ready 6 to 17 Mar", CrossOrder.About(CrossPlace.Apart, second, [], names, clock));
        Assert.Equal("Not possible with these patches", CrossOrder.About(CrossPlace.Apart, null, [], names, clock));
    }

    [Fact]
    public void WhatGrowsIsNeverClearedForAnotherOrder()
    {
        foreach (var step in Shares(onions, glazenuts).In(amberdome, harvests: true).Steps)
        {
            bags[step.Crop!.Seed]--;
            step.Bed.Plant(step.Crop, step.Soil, Now);
        }

        Assert.True(Shares(onions, glazenuts).Observe().New);
        Assert.Equal(Now, onions.Plantings[0].PlantedAt);
        glazenuts.Plantings.RemoveRange(0, 2);
        var other = Shares(glazenuts, onions);
        Assert.Equal([onions, glazenuts], other.Queue(amberdome.Id, 1));
        Assert.Empty(other.In(amberdome, harvests: true).Steps);

        // Once it's harvested, the patch goes to the next one.
        amberdome.Garden!.Planters[0].Beds.ForEach(b => b.Clear(Now.AddDays(6)));
        Assert.Equal([glazenuts], other.Queue(amberdome.Id, 1));
    }

    [Fact]
    public void TheSameCropsInOnePatchCountForOnePlanOnly()
    {
        var more = Use(Onion, 7, (1, amberdome, Mimett, Kukuru));
        amberdome.Garden!.Planters[0].Beds.ForEach(b => b.Plant(Crops.Find(b.Number % 2 == 1 ? Mimett : Kukuru)!, 0, Now));
        Assert.True(Shares(onions, more).Observe().New);
        Assert.NotNull(onions.Plantings[0].PlantedAt);
        Assert.Null(more.Plantings[0].PlantedAt);
        Assert.False(Shares(onions, more).Observe().New);
    }

    [Fact]
    public void APausedPlanLendsItsBedsAndKeepsItsSeeds()
    {
        glazenuts.Plantings.RemoveRange(0, 2);
        bags[Seed(Glazenut)] = 4;
        onions.Paused = true;
        var lends = Shares(onions, glazenuts);
        Assert.Equal([glazenuts, onions], lends.Queue(amberdome.Id, 1));
        Assert.StartsWith($"{Glazenut} {Apricot}", Plants(lends, amberdome), StringComparison.Ordinal);
        Assert.Equal(4, lends.Of(onions, Seed(Kukuru)));

        onions.KeepsBeds = true;
        var keeps = Shares(onions, glazenuts);
        Assert.Equal([onions, glazenuts], keeps.Queue(amberdome.Id, 1));
        Assert.Empty(keeps.In(amberdome, harvests: true).Steps);
    }

    [Fact]
    public void OtherBedsOnlyGetWhatNoPlanNeeds()
    {
        // Seeds for a later step of a plan aren't planted elsewhere: only the seventh Apricot is free.
        hanami.Garden!.Planter(PlanterKind.Round, 2).Beds.ForEach(b => b.Clear(Now.AddDays(-1)));
        hanami.Garden.FreeBedsGet = Apricot;
        var shares = Shares(onions, glazenuts);
        var steps = TendPlan.For(hanami.Garden, false, new(true, true, true, false), 0, Now, Planting.Of(hanami.Garden, shares.Free), shares.In(hanami, true), shares.Free);
        Assert.Equal([1], steps.Where(s => s.Planter.Number == 2).Select(s => s.Bed.Number));

        // A bed's own crop follows the same rule.
        hanami.Garden.Planters[1].Beds[2].Then = Kukuru;
        steps = TendPlan.For(hanami.Garden, false, new(true, true, true, false), 0, Now, Planting.Of(hanami.Garden, shares.Free), shares.In(hanami, true), shares.Free);
        Assert.DoesNotContain(steps, s => s is { Planter.Number: 2, Crop.Id: Kukuru });
    }

    [Fact]
    public void WithoutPlansEverythingIsFree()
    {
        var none = Shares();
        Assert.Equal(7, none.Free(Seed(Apricot)));
        Assert.Same(CrossTending.None, none.In(amberdome, true));
        Assert.Empty(none.Queue(amberdome.Id, 1));
        Assert.False(none.Observe().New);
    }

    [Fact]
    public void AnotherOrderMovesBothPlansDates()
    {
        CrossPatch[] patches = [new(amberdome, PlanterKind.Deluxe)];
        CrossPair onion = new(Mimett, Kukuru, [Onion, Apricot]), glazenut = new(Kukuru, Apricot, [Glazenut]);
        var (first, second) = (TurnOf(Onion, 5, onion, patches), TurnOf(Glazenut, 5, glazenut, patches));
        var usual = CrossQueue.Dates([first, second], Now, _ => 0);
        var swapped = CrossQueue.Dates([second, first], Now, _ => 0);

        // The second one starts in the patch when the first one is done there.
        Assert.Equal(Now, usual[0]!.Growths[0].From);
        Assert.Equal(usual[0]!.Growths[^1].To, usual[1]!.Growths[0].From);
        Assert.Equal(Now, swapped[0]!.Growths[0].From);
        Assert.True(swapped[0]!.Middle < usual[1]!.Middle);
        Assert.True(swapped[1]!.Middle > usual[0]!.Middle);

        // What grows for a plan stays where it is, also when another goes first.
        var grows = second with { Growing = [new(patches[0], Kukuru, Apricot, Glazenut, BedSet.Of([1, 3, 5, 7]), Now.AddDays(-2), Now.AddDays(4), 3), new(patches[0], Apricot, Kukuru, Glazenut, BedSet.Of([2, 4, 6, 8]), Now.AddDays(-2), Now.AddDays(4), 3)] };
        Assert.Equal(Now.AddDays(4), CrossQueue.Dates([first, grows], Now, _ => 0)[0]!.Growths[0].From);
    }

    [Fact]
    public void APausedPlanKeepsItsSeedsAndItsBedsOnlyWhenAsked()
    {
        CrossPatch[] patches = [new(amberdome, PlanterKind.Deluxe)];
        CrossTurn Turn(int wanted) => TurnOf(Onion, wanted, new(Mimett, Kukuru, [Onion]), patches, crops: true);
        CrossTurn waits = Turn(8) with { Rests = new(new Dictionary<int, int> { [Onion] = 8 }, []) };

        // Its eight onion seeds aren't touched, so the other one crosses its own in the bed that's free.
        var dates = CrossQueue.Dates([waits, Turn(4)], Now, c => c == Onion ? 8 : 0);
        Assert.Null(dates[0]);
        Assert.False(dates[1]!.Growths[0].Grows);
        Assert.Equal(Now, dates[1]!.Growths[0].From);

        // With its beds kept too, there's nowhere left to grow.
        Assert.Null(CrossQueue.Dates([waits with { Rests = waits.Rests with { Patches = patches } }, Turn(4)], Now, _ => 0)[1]);
    }

    [Fact]
    public void SeedsTheFirstPlanUsesArentCountedTwice()
    {
        CrossPatch[] patches = [new(amberdome, PlanterKind.Deluxe), new(hanami, PlanterKind.Round)];
        CrossTurn Turn(int wanted) => TurnOf(Onion, wanted, new(Mimett, Kukuru, [Onion]), patches, crops: true);
        var dates = CrossQueue.Dates([Turn(8), Turn(4)], Now, c => c == Onion ? 8 : 0);

        // Eight onion seeds are there. The first plan plants them all, so the second has to cross its own.
        Assert.All(dates[0]!.Growths, g => Assert.True(g.Grows));
        Assert.False(dates[1]!.Growths[0].Grows);
    }

    [Fact]
    public void SmallChangesGoAheadAndLargeOnesAsk()
    {
        // 190,000 gil expected, Krakka Root Seeds at 3,480 the dearest, done by 24 February.
        CrossAsked plan = new() { Gil = 190_000, Dearest = 3_480, Homes = [amberdome.Id, amberdome.Id], DoneBy = new(2027, 2, 24, 12, 0, 0, TimeSpan.FromHours(11)) };
        var limits = CrossLimits.For(plan);
        Assert.Equal((255_000, 5_000), (limits.Gil, limits.Each));
        Assert.Equal([amberdome.Id], limits.Homes);
        Assert.Equal(new DateTimeOffset(2027, 3, 3, 12, 0, 0, TimeSpan.FromHours(11)), limits.DoneBy);
        Assert.Empty(limits.Beyond(plan));

        Assert.Equal([CrossAsk.Gil], limits.Beyond(With(c => c.Gil = 255_001)));
        Assert.Equal([CrossAsk.Dear], limits.Beyond(With(c => c.Dearest = 6_000)));
        Assert.Equal([CrossAsk.Home], limits.Beyond(With(c => c.Homes = [amberdome.Id, hanami.Id])));
        Assert.Equal([CrossAsk.Plan], limits.Beyond(With(c => c.Takes = [new() { Item = Seed(Kukuru), Count = 4, From = Glazenut }])));
        Assert.Equal([CrossAsk.Date], limits.Beyond(With(c => c.DoneBy = plan.DoneBy.AddDays(8))));

        // A little more each time adds up, because it's held against what was allowed.
        onions.Limits = limits;
        Assert.True(CrossLimits.Try(onions, With(c => c.DoneBy = plan.DoneBy.AddDays(4))));
        Assert.False(CrossLimits.Try(onions, With(c => c.DoneBy = plan.DoneBy.AddDays(8))));

        CrossAsked With(Action<CrossAsked> change)
        {
            CrossAsked next = new() { Gil = plan.Gil, Dearest = plan.Dearest, Homes = plan.Homes, DoneBy = plan.DoneBy };
            change(next);
            return next;
        }
    }

    [Fact]
    public void APlanThatAsksPlantsNothingUntilThePlayerAgrees()
    {
        onions.Limits = new() { Gil = 100, Each = 50, Homes = [amberdome.Id], DoneBy = Now.AddDays(9) };
        CrossAsked change = new() { Gil = 150, Dearest = 20, Homes = [amberdome.Id, hanami.Id], DoneBy = Now.AddDays(5) };
        Assert.False(CrossLimits.Try(onions, change));
        var waits = Shares(onions, glazenuts);
        Assert.Empty(waits.In(amberdome, harvests: true).Steps);
        Assert.Equal([onions, glazenuts], waits.Queue(amberdome.Id, 1));

        // It waits after a restart too.
        var read = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(new EstateData { Crossbreeding = [onions, glazenuts] }))!.Crossbreeding!;
        Assert.Equal([Onion, Glazenut], read.Select(u => u.Target));
        Assert.Equal((150, 100), (read[0].Asks!.Gil, read[0].Limits!.Gil));

        // The player's yes raises only what it was about, with a little to spare.
        CrossLimits.Allow(onions);
        Assert.Null(onions.Asks);
        Assert.Equal((160, 50, 2, Now.AddDays(9)), (onions.Limits.Gil, onions.Limits.Each, onions.Limits.Homes.Count, onions.Limits.DoneBy));
        Assert.Equal(8, Shares(onions, glazenuts).In(amberdome, harvests: true).Steps.Count);
    }
}
