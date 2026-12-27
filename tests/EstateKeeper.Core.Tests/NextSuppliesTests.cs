using System.Text.Json;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A growing plan's own shopping list: what's on it, what it keeps, what its trips paid, and what becomes of it.</summary>
public class NextSuppliesTests
{
    private const int Mimett = 46, Kukuru = 36, Onion = 50;
    private const uint Cheap = 17, Dear = 18;

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 11, 0, 0, TimeSpan.FromHours(11));

    private readonly Estate home = Home();
    private readonly EstateData data = new();
    private CrossUse use;
    private readonly Dictionary<uint, int> held = new() { [Seed(Kukuru)] = 9, [Soils.Potting] = 1 };

    public NextSuppliesTests()
    {
        use = new()
        {
            Target = Onion, Wanted = 4, StartedAt = Now, Shops = true, Late = Now.AddDays(30),
            Strategy = CrossStrategy.Of(new Dictionary<int, CrossPair> { [Onion] = new(Mimett, Kukuru, [Onion]) }),
            Plantings = [Part(Mimett, Kukuru, [1, 3, 5, 7]), Part(Kukuru, Mimett, [2, 4, 6, 8])],
            Limits = new() { Gil = 20_000, Each = 9_999, Homes = [home.Id], DoneBy = Now.AddDays(90) },
        };
        data.Crossbreeding = [use];
    }

    private CrossShares Shares => new(data.Crossbreeding!, [home], i => held.GetValueOrDefault(i), Now);

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static Estate Home()
    {
        var home = new Estate { Id = Guid.NewGuid(), Nickname = "Amberdome", World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9, Garden = new() };
        home.Garden.Planter(PlanterKind.Deluxe, 1).Beds.ForEach(b => b.Clear(Now.AddDays(-1)));
        return home;
    }

    private CrossPlanting Part(int crop, int beside, List<int> beds) => new() { Step = 1, Home = home.Id, Crop = crop, Beside = beside, Gives = Onion, Soil = Soils.Best.Item, Beds = beds, Alone = beds.Contains(1) ? [1] : [] };

    private static PlanStage Stage(params (uint Item, int Need, int Have)[] items) => new(Now, [.. items.Select(i => new StageItem(i.Item, i.Need, i.Have))]);

    private IReadOnlyList<SupplyLine> Lines(PlanStage? stage, params uint[] gathered) => NextSupplies.Of(use, stage, Shares, i => i == Seed(Kukuru) ? 2 : held.GetValueOrDefault(i), i => new() { Price = 100, CanGather = gathered.Contains(i) });

    private bool Write(params SupplyLine[] lines) => NextSupplies.Write(data, use, lines, Shares, "Onions", i => $"Item {i}", Now);

    private IEnumerable<(uint, int)> Listed(DecorProject list) => data.Wishlist.Where(w => w.ProjectId == list.Id).Select(w => (w.ItemId, w.Quantity)).Order();

    [Fact]
    public void TheListHoldsWhatTheStageStillNeeds()
    {
        // Four Mimett Gourd Seeds to buy, four Kukuru Beans of which two are with a retainer, and seven of the eight soils.
        var stage = Stage((Seed(Mimett), 4, 0), (Seed(Kukuru), 4, 4), (Soils.Best.Item, 7, 0), (Soils.Potting, 1, 1));
        Assert.Equal([new(Seed(Mimett), 4, 4), new(Seed(Kukuru), 4, 0), new(Soils.Best.Item, 7, 7)], Lines(stage));

        // What the plan gathers isn't bought, but only while it does gather.
        Assert.Contains(Lines(stage, Seed(Mimett)), l => l.Item == Seed(Mimett));
        use.Gathers = true;
        Assert.DoesNotContain(Lines(stage, Seed(Mimett)), l => l.Item == Seed(Mimett));
    }

    [Fact]
    public void AnotherPluginGathersWhatTheStageStillNeeds()
    {
        var stage = Stage((Seed(Mimett), 4, 1), (Soils.Best.Item, 7, 0), (Soils.Potting, 1, 1));
        IReadOnlyList<GatherLine> Gathers(PlanStage? next) => NextSupplies.Gathers(use, next, Shares, i => new() { Price = 100, CanGather = i != Soils.Best.Item });

        // Only for a plan whose player chose that.
        Assert.Empty(Gathers(stage));
        use.Gathers = true;
        Assert.Empty(Gathers(stage));
        use.GathersForMe = true;
        Assert.Equal([new(Seed(Mimett), 3)], Gathers(stage));
        Assert.Empty(Gathers(null));
        use.Paused = true;
        Assert.Empty(Gathers(stage));
        use.Paused = false;

        // Of the seeds it crosses itself only those it starts with are gathered.
        use.Strategy.Crosses[Mimett] = CrossRule.Of(new(49, 9, [Mimett]));
        Assert.Empty(Gathers(stage));
        use.Strategy.Starts[Mimett] = 2;
        Assert.Equal([new(Seed(Mimett), 2)], Gathers(stage));
    }

    [Fact]
    public void WhatIsStillMissingAfterGatheringIsBought()
    {
        held[Seed(Mimett)] = 1;
        var stage = Stage((Seed(Mimett), 4, 1), (Soils.Best.Item, 7, 0));
        (use.Gathers, use.GathersForMe) = (true, true);
        Assert.Equal([Soils.Best.Item], Lines(stage, Seed(Mimett)).Select(l => l.Item));

        use.EndGathering(over: true);
        Assert.Equal((true, false), (use.FellShort, use.GathersNext));
        Assert.Contains(new(Seed(Mimett), 4, 3), Lines(stage, Seed(Mimett)));

        // That's kept with the plan, and what's planted next is gathered again.
        use = JsonSerializer.Deserialize<CrossUse>(JsonSerializer.Serialize(use))!;
        Assert.True(use.FellShort);
        use.Plantings[0].PlantedAt = Now;
        Assert.Equal((false, true), (use.FellShort, use.GathersNext));

        // The player can ask for it once more.
        use.EndGathering(over: true);
        use.EndGathering(over: false);
        Assert.Equal((null, true), (use.GatherOver, use.GathersNext));

        // Where the player gathers, nothing ever ends early.
        use.EndGathering(over: true);
        use.GathersForMe = false;
        Assert.True(use.GathersNext);
    }

    [Fact]
    public void WhatOnlyComesForSealsIsLeftToThePlayer()
    {
        var stage = Stage((Seed(Mimett), 4, 0), (Soils.Best.Item, 4, 0));
        IReadOnlyList<SupplyLine> Of(SeedOffer seeds) => NextSupplies.Of(use, stage, Shares, i => held.GetValueOrDefault(i), i => i == Seed(Mimett) ? seeds : new(0, 100));
        Assert.Equal([new(Soils.Best.Item, 4, 4)], Of(new() { Trade = "15 Allied Seals" }));
        Assert.Equal([new(Seed(Mimett), 4, 4), new(Soils.Best.Item, 4, 4)], Of(new(0, 9_000) { Trade = "500 company seals" }));
    }

    [Fact]
    public void ShoppingCountsWhatIsThereAndBuysTheRest()
    {
        held[Seed(Mimett)] = 3;
        Assert.Equal([new(Seed(Mimett), 4, 1)], Lines(Stage((Seed(Mimett), 4, 3))));
    }

    [Fact]
    public void SeedsOfItsOwnCrossesAreGrownAndNotBought()
    {
        // Two are missing, and a harvest of its own is to give them. With two to start with they're bought.
        use.Strategy.Crosses[Mimett] = CrossRule.Of(new(49, 9, [Mimett]));
        Assert.Empty(Lines(Stage((Seed(Mimett), 2, 0))));
        use.Strategy.Starts[Mimett] = 2;
        Assert.Equal([new(Seed(Mimett), 2, 2)], Lines(Stage((Seed(Mimett), 2, 0))));
    }

    [Fact]
    public void APlanThatWaitsOrIsPausedBuysNothing()
    {
        var stage = Stage((Seed(Mimett), 4, 0));
        Assert.Single(Lines(stage));
        Assert.Empty(Lines(null));

        foreach (var (stop, on) in new (Action, Action)[]
        {
            (() => use.Paused = true, () => use.Paused = false),
            (() => use.Asks = new(), () => use.Asks = null),
            (() => use.DoneAt = Now, () => use.DoneAt = null),
            (() => use.Late = null, () => use.Late = Now),
        })
        {
            stop();
            Assert.False(NextSupplies.Goes(use));
            Assert.Empty(Lines(stage));
            on();
            Assert.Single(Lines(stage));
        }
    }

    [Fact]
    public void TheListFollowsThePlan()
    {
        Assert.True(Write(new(Cheap, 4, 4), new(Dear, 2, 1)));
        var list = NextSupplies.ListOf(data, use)!;
        Assert.Equal(("Onions", ListKind.Shopping, use), (list.Name, list.Kind, NextSupplies.PlanOf(data, list.Id)));
        Assert.Equal([(Cheap, 4), (Dear, 2)], Listed(list));
        Assert.False(Write(new(Cheap, 4, 4), new(Dear, 2, 1)));

        // What was bought goes, what the player changed in it comes back, and it's the same list.
        data.Wishlist[0].Quantity = 99;
        Assert.True(Write(new SupplyLine(Cheap, 3, 3)));
        Assert.Equal([(Cheap, 3)], Listed(list));
        Assert.Same(list, Assert.Single(data.DecorProjects));
        Assert.True(Write());
        Assert.Empty(Listed(list));
        Assert.Same(list, NextSupplies.ListOf(data, use));
    }

    [Fact]
    public void TheListKeepsWhatThePlanStillPlants()
    {
        // Eight beds take four Kukuru Beans. The other five are free for any other list.
        Write(new SupplyLine(Seed(Mimett), 4, 4));
        var list = NextSupplies.ListOf(data, use)!;
        Assert.Equal((4, 1), (Reservations.Of(data.DecorReservations, list.Id, Seed(Kukuru)), Reservations.Of(data.DecorReservations, list.Id, Soils.Potting)));
        Assert.False(Write(new SupplyLine(Seed(Mimett), 4, 4)));

        held[Seed(Kukuru)] = 3;
        Assert.True(Write(new SupplyLine(Seed(Mimett), 4, 4)));
        Assert.Equal(3, Reservations.Of(data.DecorReservations, list.Id, Seed(Kukuru)));
    }

    [Fact]
    public void AStoppedPlanLeavesItsListToThePlayer()
    {
        var other = new DecorProject { Name = "Mine", Kind = ListKind.Shopping };
        data.DecorProjects.Add(other);
        Write(new SupplyLine(Cheap, 4, 4));
        var list = NextSupplies.ListOf(data, use)!;
        Assert.False(list.IsOwnList);
        Assert.False(NextSupplies.Release(data));

        data.Crossbreeding = [];
        Assert.True(NextSupplies.Release(data));
        Assert.Equal((null, true, 0), (list.PlanId, list.IsOwnList, data.DecorReservations.Count));
        Assert.Equal([(Cheap, 4)], Listed(list));
        Assert.Equal([other, list], data.DecorProjects);
        Assert.False(NextSupplies.Release(data));

        // The player takes it back, and the plan has the same list again.
        data.Crossbreeding = [use];
        NextSupplies.Return(data, use, list.Id);
        Assert.Same(list, NextSupplies.ListOf(data, use));
        NextSupplies.Return(data, use, other.Id);
        NextSupplies.Return(data, use, null);
        Assert.Single(data.DecorProjects, p => p.PlanId == use.Id && p == list);
    }

    [Fact]
    public void AnEmptyListOrOneOfAFinishedPlanGoes()
    {
        Write(new SupplyLine(Cheap, 4, 4));
        use.DoneAt = Now;
        Assert.True(NextSupplies.Release(data));
        Assert.Equal((0, 0, 0), (data.DecorProjects.Count, data.Wishlist.Count, data.DecorReservations.Count));
    }

    [Fact]
    public void ATripCountsOnceHoweverOftenItsRead()
    {
        var (list, other) = (Guid.NewGuid(), Guid.NewGuid());
        RunLedger ledger = new() { Limit = 50_000, Started = Now, Shares = [new(list, Cheap, 4), new(other, Cheap, 6)] };
        Assert.False(CrossTrip.Note(use, list, ledger, Now));
        Assert.Empty(use.Trips);

        // Ten in one stack: four are the plan's. Before the game confirms them they count as they were ordered.
        var entry = ledger.Plan(Cheap, "Seeds", "World", true, 10, 1_050, Now)!;
        ledger.Send(entry, 0, 100_000, Now);
        Assert.True(CrossTrip.Note(use, list, ledger, Now));
        Assert.Equal((420L, 4), (use.Trips.Single().Gil, use.Trips.Single().Bought.Single().Count));
        ledger.Observe(entry, 10, 98_950, false, Now);
        Assert.False(CrossTrip.Note(use, list, ledger, Now));

        // Saved, the game started again and the record read once more: still one trip.
        var again = JsonSerializer.Deserialize<CrossUse>(JsonSerializer.Serialize(use))!;
        Assert.False(CrossTrip.Note(again, list, ledger, Now));
        Assert.Equal((1, 420L), (again.Trips.Count, again.Trips[0].Gil));

        // The next trip is another one.
        RunLedger next = new() { Limit = 50_000, Started = Now.AddDays(1), ProjectId = list };
        next.Observe(Sent(next), 2, 90_000, false, Now);
        Assert.True(CrossTrip.Note(again, list, next, Now));
        Assert.Equal((6, 620L), CrossTrip.Of(again)[Cheap]);

        static LedgerEntry Sent(RunLedger ledger)
        {
            var entry = ledger.Plan(Cheap, "Seeds", "World", true, 2, 200, Now)!;
            ledger.Send(entry, 0, 90_200, Now);
            return entry;
        }
    }

    [Fact]
    public void WhatIsLeftIsNeverLessThanNothing()
    {
        Assert.Equal((15_000L, 0L), (NextSupplies.Left(use, 5_000), NextSupplies.Left(use, 25_000)));
        use.Limits = null;
        Assert.Equal(long.MaxValue, NextSupplies.Left(use, 5_000));
    }
}
