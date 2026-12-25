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
        StepsInRound = steps.Length,
        Plantings = [.. steps.Select(s => new CrossPlanting { Step = s.Step, Home = s.Home.Id, One = s.One, Other = s.Other, Gives = target })],
    };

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
    public void AnyCrossingSoilCountsAndTheBestGoesFirst()
    {
        (bags[Soils.Best.Item], bags[Soils.ForCrossing[1].Item]) = (5, 4);
        var shares = Shares(onions, glazenuts);
        Assert.Equal([(7, 7), (2, 10)], shares.Kept.Single(k => k.Item == Soils.Best.Item).Plans);
        Assert.Equal((5, 2), (shares.Of(onions, Soils.Best.Item), shares.Of(onions, Soils.ForCrossing[1].Item)));
        Assert.Equal((0, 2), (shares.Of(glazenuts, Soils.Best.Item), shares.Of(glazenuts, Soils.ForCrossing[1].Item)));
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
    public void WhatGrowsIsNeverClearedForAnotherOrder()
    {
        foreach (var step in Shares(onions, glazenuts).In(amberdome, harvests: true).Steps)
        {
            bags[step.Crop!.Seed]--;
            step.Bed.Plant(step.Crop, step.Soil, Now);
        }

        Assert.True(Shares(onions, glazenuts).Observe());
        Assert.Equal(Now, onions.Plantings[0].PlantedAt);
        glazenuts.Plantings.RemoveAt(0);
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
        Assert.True(Shares(onions, more).Observe());
        Assert.NotNull(onions.Plantings[0].PlantedAt);
        Assert.Null(more.Plantings[0].PlantedAt);
        Assert.False(Shares(onions, more).Observe());
    }

    [Fact]
    public void APausedPlanLendsItsBedsAndKeepsItsSeeds()
    {
        glazenuts.Plantings.RemoveAt(0);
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
        Assert.False(none.Observe());
    }

    [Fact]
    public void AnotherOrderMovesBothPlansDates()
    {
        CrossPatch[] patches = [new(amberdome, PlanterKind.Deluxe)];
        CrossPair onion = new(Mimett, Kukuru, [Onion, Apricot]), glazenut = new(Kukuru, Apricot, [Glazenut]);
        CrossTurn first = new(new(new(Onion, 5), new Dictionary<int, CrossPair> { [Onion] = onion }, patches, CrossOutlook.Even(Soils.Best)), []);
        CrossTurn second = new(new(new(Glazenut, 5), new Dictionary<int, CrossPair> { [Glazenut] = glazenut }, patches, CrossOutlook.Even(Soils.Best)), []);
        var usual = CrossQueue.Dates([first, second], Now, _ => 0);
        var swapped = CrossQueue.Dates([second, first], Now, _ => 0);

        // The second one starts in the patch when the first one is done there.
        Assert.Equal(Now, usual[0]!.Growths[0].From);
        Assert.Equal(usual[0]!.Growths[^1].To, usual[1]!.Growths[0].From);
        Assert.Equal(Now, swapped[0]!.Growths[0].From);
        Assert.True(swapped[0]!.Middle < usual[1]!.Middle);
        Assert.True(swapped[1]!.Middle > usual[0]!.Middle);

        // What grows for a plan stays where it is, also when another goes first.
        var grows = second with { Growing = [new(patches[0], glazenut, Glazenut, 8, Now.AddDays(-2), Now.AddDays(4), 6)] };
        Assert.Equal(Now.AddDays(4), CrossQueue.Dates([first, grows], Now, _ => 0)[0]!.Growths[0].From);
    }

    [Fact]
    public void SeedsTheFirstPlanUsesArentCountedTwice()
    {
        CrossPatch[] patches = [new(amberdome, PlanterKind.Deluxe), new(hanami, PlanterKind.Round)];
        CrossTurn Turn(int wanted) => new(new(new(Onion, wanted, Crops: true), new Dictionary<int, CrossPair> { [Onion] = new(Mimett, Kukuru, [Onion]) }, patches, CrossOutlook.Even(Soils.Best)), []);
        var dates = CrossQueue.Dates([Turn(8), Turn(4)], Now, c => c == Onion ? 8 : 0);

        // Eight onion seeds are there. The first plan plants them all, so the second has to cross its own.
        Assert.All(dates[0]!.Growths, g => Assert.Null(g.Pair));
        Assert.NotNull(dates[1]!.Growths[0].Pair);
    }

    [Fact]
    public void SmallChangesGoAheadAndLargeOnesAsk()
    {
        // 190,000 gil expected, Krakka Root Seeds at 3,480 the dearest, done by 24 February.
        CrossChange plan = new() { Gil = 190_000, Dearest = 3_480, Homes = [amberdome.Id, amberdome.Id], DoneBy = new(2027, 2, 24, 12, 0, 0, TimeSpan.FromHours(11)) };
        var limits = CrossLimits.For(plan);
        Assert.Equal((210_000, 5_000), (limits.Gil, limits.Each));
        Assert.Equal([amberdome.Id], limits.Homes);
        Assert.Equal(new DateTimeOffset(2027, 3, 3, 12, 0, 0, TimeSpan.FromHours(11)), limits.DoneBy);
        Assert.Empty(limits.Beyond(plan));

        Assert.Equal([CrossAsk.Gil], limits.Beyond(With(c => c.Gil = 210_001)));
        Assert.Equal([CrossAsk.Dear], limits.Beyond(With(c => c.Dearest = 6_000)));
        Assert.Equal([CrossAsk.Home], limits.Beyond(With(c => c.Homes = [amberdome.Id, hanami.Id])));
        Assert.Equal([CrossAsk.Plan], limits.Beyond(With(c => c.TakesFromPlans = true)));
        Assert.Equal([CrossAsk.Date], limits.Beyond(With(c => c.DoneBy = plan.DoneBy.AddDays(8))));

        // A little more each time adds up, because it's held against what was allowed.
        onions.Limits = limits;
        Assert.True(CrossLimits.Try(onions, With(c => c.DoneBy = plan.DoneBy.AddDays(4))));
        Assert.False(CrossLimits.Try(onions, With(c => c.DoneBy = plan.DoneBy.AddDays(8))));

        CrossChange With(Action<CrossChange> change)
        {
            CrossChange next = new() { Gil = plan.Gil, Dearest = plan.Dearest, Homes = plan.Homes, DoneBy = plan.DoneBy };
            change(next);
            return next;
        }
    }

    [Fact]
    public void APlanThatAsksPlantsNothingUntilThePlayerAgrees()
    {
        onions.Limits = new() { Gil = 100, Each = 50, Homes = [amberdome.Id], DoneBy = Now.AddDays(9) };
        CrossChange change = new() { Gil = 150, Dearest = 20, Homes = [amberdome.Id, hanami.Id], DoneBy = Now.AddDays(5) };
        Assert.False(CrossLimits.Try(onions, change));
        var waits = Shares(onions, glazenuts);
        Assert.Empty(waits.In(amberdome, harvests: true).Steps);
        Assert.Equal([onions, glazenuts], waits.Queue(amberdome.Id, 1));

        // It waits after a restart too.
        var read = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(new EstateData { Crossbreeding = [onions, glazenuts] }))!.Crossbreeding!;
        Assert.Equal([Onion, Glazenut], read.Select(u => u.Target));
        Assert.Equal((150, 100), (read[0].Asks!.Gil, read[0].Limits!.Gil));

        // The player's yes raises only what it was about.
        CrossLimits.Allow(onions);
        Assert.Null(onions.Asks);
        Assert.Equal((150, 50, 2, Now.AddDays(9)), (onions.Limits.Gil, onions.Limits.Each, onions.Limits.Homes.Count, onions.Limits.DoneBy));
        Assert.Equal(8, Shares(onions, glazenuts).In(amberdome, harvests: true).Steps.Count);
    }
}
