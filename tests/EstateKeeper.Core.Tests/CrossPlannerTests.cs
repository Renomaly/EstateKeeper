using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Crossbreeding: which seeds to cross, where, and in how many rounds. The crosses here are made up.</summary>
public class CrossPlannerTests
{
    private const int Cabbage = 9, Tomato = 10, Apple = 17, Kukuru = 36, Mimett = 46, Krakka = 49, Onion = 50, Fig = 65, Shard = 71;

    private static readonly DateTimeOffset Now = new(2026, 12, 28, 11, 0, 0, TimeSpan.FromHours(11));
    private static readonly Estate Amberdome = Home("Amberdome"), Frostlantern = Home("Frostlantern");
    private static readonly CrossPatch Deluxe = new(Amberdome, PlanterKind.Deluxe), Oblong = new(Frostlantern, PlanterKind.Oblong), Round = new(Frostlantern, PlanterKind.Round, 2);

    private static readonly CrossTable Table = new(
    [
        (Mimett, Krakka, Cabbage), (Cabbage, Cabbage, Krakka), (Kukuru, Apple, Fig), (Onion, Kukuru, Mimett),
    ]);

    // What the player can come by: seeds a cross gives have to be crossed, and the others can be bought.
    private readonly Dictionary<int, SeedOffer> seeds = new()
    {
        [Krakka] = new(4, 900), [Cabbage] = new(0, 50, true), [Apple] = new(3, 60, true), [Fig] = new(0, 700),
    };

    private readonly Dictionary<uint, SeedOffer> soils = new() { [Soils.Best.Item] = new(8, 2000), [Soils.Potting] = new(0, 10, true) };

    private static Estate Home(string name) => new() { Nickname = name, World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9 };

    private CrossRequest Ask(int target, int wanted, params CrossPatch[] patches) =>
        new(target, wanted, CrossGoal.FewestDays, patches, c => seeds.GetValueOrDefault(c) ?? new(), s => soils.GetValueOrDefault(s) ?? new(), Now);

    private static string Beds(CrossStep step) => string.Join(", ", step.Beds.Select(b => $"{b.Pair.One}+{b.Pair.Other}={b.Gives.Id} {b.Patch.Home?.Nickname} {b.Patch.UpTo}"));

    private static string Needs(CrossPlan plan) => string.Join(", ", plan.Needs.Select(n => $"{n.Crop?.Id.ToString() ?? "soil " + n.Item} {n.Have}/{n.Need}"));

    [Fact]
    public void TenOnionSeedsAsInTheMockUp()
    {
        var harvest = Now.AddDays(5);
        var late = Deluxe with { FreeAt = harvest };
        var plan = CrossPlanner.Plan(Table, Ask(Onion, 10, Oblong, late) with { Where = new Dictionary<int, CrossPatch> { [Mimett] = late, [Onion] = late } })!;

        Assert.Equal(2, plan.Steps.Count);
        Assert.Equal("17+65=36 Frostlantern 5, 9+49=46 Amberdome 7", Beds(plan.Steps[0]));
        Assert.Equal("36+46=50 Amberdome 7", Beds(plan.Steps[1]));
        Assert.Equal((harvest, harvest.AddDays(5)), (plan.Steps[0].From, plan.Steps[0].To));
        Assert.Equal((harvest.AddDays(5), harvest.AddDays(11)), (plan.Steps[1].From, plan.Steps[1].To));
        Assert.Equal((2, 7, harvest.AddDays(22)), (plan.Rounds, plan.PerRound, plan.ReadyAt));
        Assert.Equal(Amberdome, plan.WaitsFor!.Home);

        // Bed 1 of each of the three patches gets the plain soil.
        Assert.Equal("17 3/3, 65 0/3, 9 0/4, 49 4/4, soil 7766 8/19, soil 16026 0/3", Needs(plan));
        Assert.Equal(21, plan.ToGet);
    }

    private static CrossPage Page(CrossPlan plan) => new(plan, new GardenClock(Now, Zone), c => $"{Name(c)} Seeds", Name);

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Sydney", TimeSpan.FromHours(11), "Sydney", "Sydney");

    private static string Name(Crop crop) => crop.Id switch { Krakka => "Krakka Root", Cabbage => "Midland Cabbage", Onion => "Thavnairian Onion", Kukuru => "Royal Kukuru", _ => $"Crop {crop.Id}" };

    [Fact]
    public void SaysItAsInTheMockUp()
    {
        CrossPatch late = Deluxe with { FreeAt = Now.AddDays(5) };
        CrossPatch[] patches = [late, Oblong, Round];
        var plan = CrossPlanner.Plan(Table, Ask(Onion, 10, patches) with { Where = new Dictionary<int, CrossPatch> { [Mimett] = late, [Kukuru] = Oblong, [Onion] = late } })!;
        var page = Page(plan);
        Assert.Equal(("Crossbreeding", "Ten Thavnairian Onion seeds, ready around Sun 24 Jan", "Ten seeds by Sun 24 Jan"), (page.Heading.Title, page.Heading.Line, page.Heading.Short));
        Assert.Equal(["Sat 2 to Thu 7 Jan", "Thu 7 to Wed 13 Jan"], plan.Steps.Select(page.Dates));
        Assert.Equal("Then both steps once more, because one round gives 7 seeds at most", page.Again);
        Assert.Equal("Then once more, for all ten", page.AgainBriefly);
        Assert.Equal(("For the first round", "21 to get"), (page.NeedsTitle, page.ToGet));
        Assert.Equal("Starts when the last bed in Amberdome is harvested.", page.Starts);

        var bed = plan.Steps[0].Beds.Single(b => b.Gives.Id == Mimett);
        Assert.Equal(("Midland Cabbage and Krakka Root", "up to 7 seeds", "up to 7"), (page.Pair(bed), CrossPage.UpTo(bed), CrossPage.UpTo(bed, brief: true)));
        Assert.Equal(["Amberdome", "Frostlantern, patch 1", "Frostlantern, patch 2", "A deluxe patch"], new[] { late, Oblong, Round, new(null, PlanterKind.Deluxe) }.Select(p => CrossPage.Place(p, patches)));
        Assert.Equal([("Each cross takes", "89 times in 100"), ("It can also give", "Midland Cabbage Seeds"), ("Water", "every 24 hours")], page.About(bed, Soils.Best));
        Assert.Equal(["1 first", "2", "8 last"], new[] { 1, 2, 8 }.Select(n => CrossPage.Turn(n, 8)));
    }

    [Fact]
    public void SaysWhenOnceIsEnough()
    {
        soils[Soils.Best.Item] = soils[Soils.Potting] = new(99);
        seeds[Apple] = seeds[Fig] = new(9);
        var plan = CrossPlanner.Plan(Table, Ask(Kukuru, 1, new CrossPatch(null, PlanterKind.Oblong)))!;
        var page = Page(plan);
        Assert.Equal("One Royal Kukuru seed, ready around Sat 2 Jan", page.Heading.Line);
        Assert.Equal((null, null, "What it takes", "you have it all"), (page.Again, page.AgainBriefly, page.NeedsTitle, page.ToGet));
        Assert.Equal("Step 1 can start now in an oblong patch.", page.Starts);
        Assert.Equal("nothing else", page.About(plan.Steps[0].Beds[0], Soils.Best)[1].Words);

        Assert.Equal("Then twice more, because one round gives 5 seeds at most", Page(CrossPlanner.Plan(Table, Ask(Kukuru, 13, Oblong))!).Again);
        Assert.Equal("Then all three steps three more times, because one round gives 7 seeds at most", Page(CrossPlanner.Plan(Table, Ask(Onion, 28, Deluxe))!).Again);
        Assert.Equal("Wed 30 Dec to Mon 4 Jan", new GardenClock(Now, Zone).Dates(Now.AddDays(2), Now.AddDays(7)));
        Assert.Equal("Mon 28 Dec", new GardenClock(Now, Zone).Dates(Now, Now.AddHours(2)));
    }

    [Fact]
    public void KnowsWhenAPatchIsFree()
    {
        var home = Home("Amberdome");
        Assert.Empty(CrossPatch.Of([home], Now));
        home.Garden = new Garden();
        var deluxe = home.Garden.Planter(PlanterKind.Deluxe, 1);
        home.Garden.Planter(PlanterKind.Flowerpot, 1).Beds[0].Plant(Crops.Find(79)!, 0, Now);
        deluxe.Beds[0].Plant(Crops.Find(Krakka)!, 0, Now.AddDays(-1));
        deluxe.Beds[1].Plant(Crops.Find(Cabbage)!, 0, Now.AddDays(-1));
        deluxe.Beds[2].Clear(Now);
        Assert.Equal([new CrossPatch(home, PlanterKind.Deluxe, 1, Now.AddDays(4))], CrossPatch.Of([home], Now));
        Assert.Equal([new CrossPatch(home, PlanterKind.Deluxe)], CrossPatch.Of([home], Now.AddDays(5)));
    }

    [Fact]
    public void APatchGrowsTwoCropsByTurns()
    {
        var bed = CrossPlanner.Plan(Table, Ask(Mimett, 5, Deluxe))!.Steps[0].Beds[0];
        Assert.Equal([Cabbage, Krakka, Cabbage, Krakka, Cabbage, Krakka, Cabbage, Krakka], bed.Order);
        Assert.Equal([Cabbage], bed.Also);

        // The slower of the two sets the days, and the thirstier one the watering.
        Assert.Equal((TimeSpan.FromDays(5), TimeSpan.FromHours(24)), (bed.Grows, bed.Water));
        Assert.Null(new CrossBed(new CrossPair(Shard, Shard + 1, [Mimett]), Crops.Find(Mimett)!, Deluxe).Water);
    }

    [Fact]
    public void ASingleCrossTakesAsManyPatchesAsItNeeds()
    {
        var plan = CrossPlanner.Plan(Table, Ask(Kukuru, 10, Round, Oblong, Deluxe))!;
        Assert.Equal("17+65=36 Amberdome 7, 17+65=36 Frostlantern 5", Beds(Assert.Single(plan.Steps)));
        Assert.Equal((1, 12), (plan.Rounds, plan.PerRound));

        Assert.Equal((2, 7), CrossPlanner.Plan(Table, Ask(Kukuru, 10, Deluxe)) is { } alone ? (alone.Rounds, alone.PerRound) : default);
        Assert.Single(CrossPlanner.Plan(Table, Ask(Kukuru, 7, Round, Oblong, Deluxe))!.Steps[0].Beds);
    }

    [Fact]
    public void WithOnePatchTheStepsFollowEachOther()
    {
        var plan = CrossPlanner.Plan(Table, Ask(Onion, 7, Deluxe))!;
        Assert.Equal(["17+65=36 Amberdome 7", "9+49=46 Amberdome 7", "36+46=50 Amberdome 7"], plan.Steps.Select(Beds));
        Assert.Equal(Now.AddDays(16), plan.ReadyAt);
        Assert.Null(plan.WaitsFor);
    }

    [Fact]
    public void TwoCropsInOnePatchTakeTurns()
    {
        var where = new Dictionary<int, CrossPatch> { [Kukuru] = Round, [Mimett] = Round };
        var plan = CrossPlanner.Plan(Table, Ask(Onion, 2, Deluxe, Round) with { Where = where })!;
        Assert.All(plan.Steps, s => Assert.Equal(s.Beds.Count, s.Beds.Select(b => b.Patch).Distinct().Count()));
        Assert.StartsWith("17+65=36 Frostlantern 3", Beds(plan.Steps[0]), StringComparison.Ordinal);
        Assert.StartsWith("9+49=46 Frostlantern 3", Beds(plan.Steps[1]), StringComparison.Ordinal);
    }

    [Fact]
    public void ASmallPatchGrowsASeedTwiceForALargeOne()
    {
        // The deluxe patch takes four of each, and the round one gives three at most.
        var plan = CrossPlanner.Plan(Table, Ask(Onion, 7, Deluxe, Round))!;
        Assert.Equal(["17+65=36 Amberdome 7, 9+49=46 Frostlantern 3", "9+49=46 Amberdome 7", "36+46=50 Amberdome 7"], plan.Steps.Select(Beds));
    }

    [Fact]
    public void DoesntWaitForAPatchWhenTheOthersAreFaster()
    {
        var late = Deluxe with { FreeAt = Now.AddDays(9) };
        var plan = CrossPlanner.Plan(Table, Ask(Kukuru, 10, late, Oblong))!;
        Assert.Equal(("17+65=36 Frostlantern 5", 2, Now.AddDays(10)), (Beds(plan.Steps[0]), plan.Rounds, plan.ReadyAt));

        // Unless the player says so.
        Assert.Equal(late, CrossPlanner.Plan(Table, Ask(Kukuru, 5, late, Oblong) with { Where = new Dictionary<int, CrossPatch> { [Kukuru] = late } })!.WaitsFor);
        Assert.Null(CrossPlanner.Plan(Table, Ask(Kukuru, 5, Deluxe with { FreeAt = Now.AddDays(-1) }))!.WaitsFor);
    }

    [Fact]
    public void SeedsInTheBagsSaveAStep()
    {
        seeds[Mimett] = new(4);
        var plan = CrossPlanner.Plan(Table, Ask(Onion, 7, Deluxe))!;
        Assert.Equal(["17+65=36 Amberdome 7", "36+46=50 Amberdome 7"], plan.Steps.Select(Beds));
        Assert.Contains("46 4/4", Needs(plan), StringComparison.Ordinal);

        // There are only two for each of two rounds, so the plan crosses the rest.
        Assert.Equal(3, CrossPlanner.Plan(Table, Ask(Onion, 10, Deluxe))!.Steps.Count);
    }

    [Fact]
    public void SomeInTheBagsMakeTheRestLess()
    {
        // Three more from the round patch are enough.
        seeds[Mimett] = new(1);
        Assert.Equal(2, CrossPlanner.Plan(Table, Ask(Onion, 7, Deluxe, Round))!.Steps.Count);
    }

    [Fact]
    public void TheGoalDecidesWhatIsBought()
    {
        // Mimett Gourd seeds are for sale, at a price.
        seeds[Mimett] = new(0, 90_000);
        seeds[Kukuru] = new(4);
        CrossPlan Best(CrossGoal goal) => CrossPlanner.Plan(Table, Ask(Onion, 7, Deluxe) with { Goal = goal })!;

        Assert.Single(Best(CrossGoal.FewestDays).Steps);
        Assert.Equal(2, Best(CrossGoal.LowestCost).Steps.Count);
        Assert.Equal(2, Best(CrossGoal.LowestCost).Steps.Count);

        // Eight seeds for the cross are in the bags, and four for the short way aren't.
        Assert.Single(Best(CrossGoal.MostOwned).Steps);
        seeds[Cabbage] = new(4);
        Assert.Equal(2, Best(CrossGoal.MostOwned).Steps.Count);
    }

    [Fact]
    public void ACrossThatGivesNothingElseIsBetter()
    {
        CrossTable table = new([(Onion, Krakka, Cabbage), (Kukuru, Krakka, Cabbage), (Onion, Krakka, Apple)]);
        Assert.Equal(new CrossPair(Apple, Krakka, [Onion]), CrossPlanner.Plan(table, Ask(Onion, 7, Deluxe))!.Steps[0].Beds[0].Pair, SamePair);

        static bool SamePair(CrossPair a, CrossPair b) => (a.One, a.Other) == (b.One, b.Other) && a.Gives.SequenceEqual(b.Gives);
    }

    [Fact]
    public void NoPlanWithoutACrossAPatchOrTheSeeds()
    {
        Assert.Null(CrossPlanner.Plan(Table, Ask(Fig, 5, Deluxe)));
        Assert.Null(CrossPlanner.Plan(Table, Ask(Onion, 5)));
        Assert.Null(CrossPlanner.Plan(Table, Ask(Onion, 5, new CrossPatch(Amberdome, PlanterKind.Flowerpot))));
        Assert.Null(CrossPlanner.Plan(Table, Ask(Onion, 0, Deluxe)));
        Assert.Null(CrossPlanner.Plan(CrossTable.Empty, Ask(Onion, 5, Deluxe)));

        // Each of these two only comes from the other.
        CrossTable circle = new([(Mimett, Tomato, Kukuru), (Kukuru, Tomato, Mimett), (Onion, Mimett, Kukuru)]);
        Assert.Null(CrossPlanner.Plan(circle, Ask(Onion, 5, Deluxe)));
    }

    [Fact]
    public void SeedsThatNobodySellsAreStillAskedFor()
    {
        seeds.Remove(Fig);
        Assert.Equal(4, CrossPlanner.Plan(Table, Ask(Kukuru, 5, Deluxe))!.Needs.Single(n => n.Crop?.Id == Fig).ToGet);
    }

    [Fact]
    public void ReadsATable()
    {
        var table = CrossTable.Read(new StringReader("# Made up\n46: 9+49 49+9\n\n36: 17+65 49+9\n"));
        Assert.Equal([Kukuru, Mimett], table.Crossed);
        var pair = Assert.Single(table.For(Mimett));
        Assert.Equal((Cabbage, Krakka), (pair.One, pair.Other));
        Assert.Equal([Kukuru, Mimett], pair.Gives);
        Assert.Empty(table.For(Onion));
        Assert.Throws<FormatException>(() => CrossTable.Read(new StringReader("46")));
        Assert.Throws<FormatException>(() => CrossTable.Read(new StringReader("46: 9")));
        Assert.Throws<FormatException>(() => CrossTable.Read(new StringReader("46: 9+999")));
    }

    /// <summary>Any table gives a plan that holds together, whatever is in it.</summary>
    [Fact]
    public void PlansFromAnyTableHoldTogether()
    {
        var random = new Random(20261225);
        for (var round = 0; round < 150; round++)
        {
            CrossTable table = new(Enumerable.Range(0, 60).Select(_ => (random.Next(1, 25), random.Next(1, 31), random.Next(1, 31))));
            var offers = Enumerable.Range(1, 31).ToDictionary(c => c, _ => new SeedOffer(random.Next(4) == 0 ? random.Next(9) : 0, random.Next(3) == 0 ? random.Next(9000) : null, random.Next(4) == 0));
            CrossPatch[] patches = [.. Enumerable.Range(1, random.Next(1, 5)).Select(n => new CrossPatch(Amberdome, (PlanterKind)random.Next(3), n, random.Next(2) == 0 ? Now.AddDays(random.Next(9)) : null))];
            var request = new CrossRequest(random.Next(1, 25), random.Next(1, 25), (CrossGoal)random.Next(3), patches, c => offers.GetValueOrDefault(c) ?? new(), _ => new(0, 100), Now);
            if (CrossPlanner.Plan(table, request) is not { } plan)
            {
                continue;
            }

            Assert.True(plan.Rounds * plan.PerRound >= request.Wanted && (plan.Rounds - 1) * plan.PerRound < request.Wanted);
            Dictionary<int, int> bags = plan.Needs.Where(n => n.Crop is not null).ToDictionary(n => n.Crop!.Id, n => n.Need);
            var at = Now;
            foreach (var step in plan.Steps)
            {
                Assert.True(step.From >= at && step.Beds.Count == step.Beds.Select(b => b.Patch).Distinct().Count());
                at = step.To;
                foreach (var crop in step.Beds.SelectMany(b => b.Order))
                {
                    // Crossed seeds the player already has don't stand in the list, because the plan crosses the rest.
                    var had = plan.Steps.Any(s => s.Beds.Any(b => b.Gives.Id == crop)) ? offers[crop].Owned : 0;
                    bags[crop] = bags.TryGetValue(crop, out var left) ? left - 1 : had - 1;
                    Assert.True(bags[crop] >= 0, $"Round {round} has no seed of {crop} left");
                }

                foreach (var bed in step.Beds)
                {
                    var had = bags.TryGetValue(bed.Gives.Id, out var left) ? left : offers[bed.Gives.Id].Owned;
                    bags[bed.Gives.Id] = had + bed.Patch.UpTo;
                }
            }
        }
    }
}
