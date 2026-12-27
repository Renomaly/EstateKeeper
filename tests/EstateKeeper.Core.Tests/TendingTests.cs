using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What automatic gardening does, in which order, when it stops and what it says about it.</summary>
public class TendingTests
{
    private const int CurielRoot = 44, KrakkaRoot = 49, ThavnairianOnion = 50, Glazenut = 42, Tulip = 86;

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(11), "test", "test");
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 19, 20, 0, TimeSpan.FromHours(11));
    private static readonly TendChoices All = new(Water: true, Harvest: true, Plant: true, Fertilize: false);

    private static string NameOf(Crop crop) => crop.Id switch
    {
        CurielRoot => "Curiel Root",
        KrakkaRoot => "Krakka Root",
        ThavnairianOnion => "Thavnairian Onion",
        Glazenut => "Glazenut",
        _ => $"Crop {crop.Id}",
    };

    private static GardenPage Page(Garden garden, DateTimeOffset? now = null) => new(garden, now ?? Now, Zone, NameOf);

    private static void Grow(Bed bed, int crop, double planted, double watered)
    {
        bed.Plant(Crops.Find(crop)!, 7766, Now.AddHours(-planted));
        bed.Water(Now.AddHours(-watered));
    }

    // The deluxe patch of the mock-ups, with a flowerpot that's ready.
    private static Garden Amberdome()
    {
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Deluxe, 1).Beds;
        Grow(beds[0], CurielRoot, 95.5, 20);
        Grow(beds[1], CurielRoot, 95.5, 20);
        Grow(beds[2], ThavnairianOnion, 197, 23.25);
        Grow(beds[3], ThavnairianOnion, 197, 23.25);
        Grow(beds[4], KrakkaRoot, 80, 20);
        Grow(beds[5], Glazenut, 30, 23.25);
        beds[6].Clear(Now.AddHours(-3));
        Grow(beds[7], ThavnairianOnion, 197, 45.5);
        garden.Planter(PlanterKind.Flowerpot, 1).Beds[0].Plant(Crops.Find(Tulip)!, 0, Now.AddHours(-30));
        return garden;
    }

    private static Planting Krakka(int seeds, int soils = 99) => new(Crops.Find(KrakkaRoot)!, Soils.Potting, seeds, soils);

    private static string Order(IEnumerable<TendStep> steps) => string.Join(" ", steps.Select(s => $"{s.Job.ToString()[0]}{s.Bed.Number}"));

    [Fact]
    public void TheCropClosestToDyingComesFirst()
    {
        var steps = TendPlan.For(Amberdome(), indoors: false, All, 0, Now);
        Assert.Equal("W8 W3 W4 W6 H5", Order(steps));
        Assert.Equal("Waters 4, harvests 1", TendPlan.Promise(steps));
        Assert.True(TendPlan.Due(steps, Now));
    }

    [Fact]
    public void FlowerpotsAreTendedInsideAndPatchesInTheYard()
    {
        var pot = Assert.Single(TendPlan.For(Amberdome(), indoors: true, All, 0, Now));
        Assert.True(pot.Pot);
        Assert.Equal(TendJob.Harvest, pot.Job);

        // Fish Meal works in a flowerpot too.
        var tulip = Amberdome();
        tulip.Planters.Single(p => p.Kind == PlanterKind.Flowerpot).Beds[0].Plant(Crops.Find(Tulip)!, 0, Now.AddHours(-3));
        Assert.Equal(TendJob.Fertilize, Assert.Single(TendPlan.For(tulip, indoors: true, All with { Fertilize = true }, 5, Now)).Job);
        Assert.Empty(TendPlan.For(tulip, indoors: true, All with { Fertilize = true }, 0, Now));
    }

    [Fact]
    public void OnlyWhatThePlayerAllowsIsDone()
    {
        var garden = Amberdome();
        Assert.Equal("H5", Order(TendPlan.For(garden, false, All with { Water = false }, 9, Now)));
        Assert.Equal("W8 W3 W4 W6", Order(TendPlan.For(garden, false, All with { Harvest = false }, 9, Now)));
        Assert.Empty(TendPlan.For(garden, false, new(false, false, false, false), 9, Now, Krakka(9)));
        Assert.Equal(string.Empty, TendPlan.Promise([]));
    }

    [Fact]
    public void FertilizerGoesAsFarAsTheBagsDoAndOnceAnHour()
    {
        var garden = Amberdome();
        var choices = new TendChoices(false, false, false, Fertilize: true);
        Assert.Equal("F1 F2 F3", Order(TendPlan.For(garden, false, choices, 3, Now)));
        garden.Planters[0].Beds[0].Fertilize(Now.AddMinutes(-20));

        // Not the ripe one in bed 5, nor the empty bed 7.
        Assert.Equal("F2 F3 F4 F6 F8", Order(TendPlan.For(garden, false, choices, 99, Now)));
        Assert.Empty(TendPlan.For(garden, false, choices, 0, Now));
    }

    [Fact]
    public void FreeBedsGetTheChosenCropAsFarAsSeedsAndSoilGo()
    {
        // Bed 5 is free once it's harvested, and bed 7 is free now.
        var garden = Amberdome();
        var steps = TendPlan.For(garden, false, All, 0, Now, Krakka(6));
        Assert.Equal("W8 W3 W4 W6 H5 P5 P7", Order(steps));
        Assert.Equal("Waters 4, harvests 1, plants 2", TendPlan.Promise(steps));
        Assert.All(steps.Where(s => s.Job == TendJob.Plant), s => Assert.Equal((KrakkaRoot, Soils.Potting), (s.Crop!.Id, s.Soil)));

        // Without harvesting, bed 5 stays as it is.
        Assert.Equal("P7", Order(TendPlan.For(garden, false, All with { Water = false, Harvest = false }, 0, Now, Krakka(6))));
        Assert.Equal("H5 P5", Order(TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(1))));
        Assert.Equal("H5 P5", Order(TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(6, 1))));
        Assert.Equal("H5", Order(TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(6, 0))));
        Assert.Equal("H5", Order(TendPlan.For(garden, false, All with { Water = false, Plant = false }, 0, Now, Krakka(6))));
        Assert.DoesNotContain(TendPlan.For(garden, true, All, 0, Now, Krakka(6)), s => s.Job == TendJob.Plant);
        Assert.True(TendPlan.Due([.. steps.Where(s => s.Job == TendJob.Plant)], Now));
    }

    [Fact]
    public void WhatFreeBedsGetIsChosenForEachGardenFromWhatsInTheBags()
    {
        Dictionary<uint, int> bags = new() { [8182] = 6, [14007] = 3, [Soils.Potting] = 2, [7763] = 5 };
        var garden = Amberdome();
        Assert.Null(Planting.Of(garden, Held));

        // Oldrose seeds only grow in a flowerpot.
        Assert.Equal([(KrakkaRoot, 6)], Planting.Choices(garden, Held).Select(c => (c.Crop.Id, c.Seeds)));
        Assert.Equal([(Soils.Potting, 2), (7763u, 5)], Planting.SoilChoices(garden, Held));

        garden.FreeBedsGet = Glazenut;
        var none = Planting.Of(garden, Held)!;
        Assert.Equal((0, 2, 0), (none.Seeds, none.Soils, none.Beds));
        Assert.Equal("no seeds in your bags", none.Missing(Page(garden), "Potting Soil"));
        Assert.Equal([(Glazenut, 0), (KrakkaRoot, 6)], Planting.Choices(garden, Held).Select(c => (c.Crop.Id, c.Seeds)));

        (garden.FreeBedsGet, bags[Soils.Potting]) = (KrakkaRoot, 0);
        Assert.Equal("no Potting Soil in your bags", Planting.Of(garden, Held)!.Missing(Page(garden), "Potting Soil"));
        garden.FreeBedsSoil = 7763;
        Assert.Equal(5, Planting.Of(garden, Held)!.Beds);
        Assert.Equal(string.Empty, Planting.Of(garden, Held)!.Missing(Page(garden), "Grade 3 Shroud Topsoil"));

        // With every bed planted nothing is missing.
        Grow(garden.Planters[0].Beds[6], Glazenut, 1, 1);
        garden.FreeBedsGet = Glazenut;
        Assert.Equal(string.Empty, Planting.Of(garden, Held)!.Missing(Page(garden), "Potting Soil"));

        int Held(uint item) => bags.GetValueOrDefault(item);
    }

    [Fact]
    public void FreeBedsOnlyGetValuableSoilOnceThePlayerAllowsIt()
    {
        const uint Shroud = 7763;
        var garden = Amberdome();
        (garden.FreeBedsGet, garden.FreeBedsSoil) = (KrakkaRoot, Shroud);
        long? worth = 2_300;
        var guard = new SoilGuard(1_000, soil => soil == Shroud ? worth : 40);
        var steps = TendPlan.For(garden, false, All, 0, Now, new Planting(Crops.Find(KrakkaRoot)!, Shroud, 6, 6));
        var beds = steps.Count(s => s.Job == TendJob.Plant);
        HashSet<int> none = [];

        // Everything else is done meanwhile.
        Assert.Equal([(Shroud, beds, 2_300L)], guard.Asks(garden, steps, none));
        Assert.Equal(steps.Where(s => s.Job != TendJob.Plant), guard.Allowed(garden, steps, none));

        // A plan has limits of its own, and a price nobody knows is no reason to ask.
        Assert.Empty(guard.Asks(garden, steps, new HashSet<int> { 1 }));
        Assert.Equal(steps, guard.Allowed(garden, steps, new HashSet<int> { 1 }));
        worth = null;
        Assert.Equal(steps, guard.Allowed(garden, steps, none));
        worth = 1_000;
        Assert.Empty(guard.Asks(garden, steps, none));

        // The player chose the soil of a cross for these beds themselves.
        worth = 2_300;
        List<Bed> crossed = [.. steps.Where(s => s.Job == TendJob.Plant).Select(s => s.Bed)];
        crossed.ForEach(b => b.Choose(KrakkaRoot, Shroud, Glazenut));
        Assert.Empty(guard.Asks(garden, steps, none));
        Assert.Equal(steps, guard.Allowed(garden, steps, none));
        crossed.ForEach(b => b.Choose(KrakkaRoot, Soils.Potting, Glazenut));
        Assert.Equal([(Shroud, beds, 2_300L)], guard.Asks(garden, steps, none));
        crossed.ForEach(b => b.Choose(0, 0, 0));

        // It's asked once for each garden and soil.
        garden.SoilsAllowed = [Shroud];
        Assert.Equal(steps, guard.Allowed(garden, steps, none));
        Assert.Equal([Shroud], garden.SoilsUsed);
    }

    [Fact]
    public void PlantingStandsTogetherInTheListAndSaysWhatItUses()
    {
        var garden = Amberdome();
        var hands = new Hands { Reply = TendReply.Done };
        var run = new TendRun(hands, TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(6)));
        var page = new TendPage(run, Page(garden), _ => 6);
        Assert.Equal(["Beds 5 and 7: Krakka Root, 6 seeds in your bags"], page.Groups[1].Rows.Select(r => $"{r.Name}: {r.Crop}"));
        run.Tick(Now);
        run.Tick(Now);
        garden.Planters[0].Beds[4].Clear(Now);
        run.Tick(Now);
        page = new TendPage(run, Page(garden), _ => 6);
        Assert.Equal("Planting bed 5", page.Title);
        Assert.Equal(["Bed 5 now", "Bed 7 "], page.Groups[1].Rows.Select(r => $"{r.Name} {r.Word}"));
        Finish(run);
        var result = new TendPage(run, Page(garden)).Result!;
        Assert.Equal(["Harvested bed 5: Krakka Root", "Planted beds 5 and 7: Krakka Root"], result.Jobs.Select(j => $"{j.Title}: {j.About}"));
    }

    [Fact]
    public void NothingIsPlantedInABedThatWasLeftAlone()
    {
        var garden = Amberdome();
        var hands = new Hands { Reply = TendReply.Done, NotAsExpected = 5 };
        var run = new TendRun(hands, TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(6)));
        Finish(run);
        Assert.Equal("H5 P7", Order(hands.Begun));
        Assert.Equal(["Planted bed 7", "Left bed 5 alone"], new TendPage(run, Page(garden)).Result!.Jobs.Select(j => j.Title));
    }

    [Fact]
    public void WhatAwaitsAHarvestIsDecidedAfterIt()
    {
        // Bed 5 is harvested and planted for a plan, and bed 7 for no plan.
        var garden = Amberdome();
        var hands = new Hands { Reply = TendReply.Done };
        List<TendStep> steps = [.. TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(6)).Select(s => s.Job == TendJob.Plant && s.Bed.Number == 5 ? s with { Awaits = true } : s)];
        Assert.Equal("H5 P5 P7", Order(steps));

        // What came out changes the plan, so bed 5 gets something else. Bed 7 is planted once.
        var asked = 0;
        var run = new TendRun(hands, steps, () =>
        {
            // Once everything is planted it asks again, because a harvest can make another one possible.
            if (++asked > 1)
            {
                Assert.Equal("H5 P5 P7", Order(hands.Begun));
                return [];
            }

            Assert.Equal("H5", Order(hands.Begun));
            return [.. steps.Where(s => s.Job == TendJob.Plant).Select(s => s.Bed.Number == 5 ? s with { Crop = Crops.Find(CurielRoot), Awaits = false } : s)];
        });
        Finish(run);
        Assert.Equal(("H5 P5 P7", CurielRoot, KrakkaRoot, 2), (Order(hands.Begun), hands.Begun[1].Crop!.Id, hands.Begun[2].Crop!.Id, asked));
        Assert.Equal(TendEnd.Done, run.End);
    }

    [Fact]
    public void ItWaitsWhileThePlansThinkAndLeavesTheRestWhenTheyTakeTooLong()
    {
        // The plans need a moment after a harvest. Then the crop that stayed comes out too, and the seeds are planted. It asks
        // once more after that, because another half may have come free.
        var garden = Amberdome();
        var steps = TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(6)).Select(s => s.Job == TendJob.Plant ? s with { Awaits = true } : s).ToList();
        Queue<IReadOnlyList<TendStep>?> answers = new([null, null, [steps[0] with { Bed = garden.Planters[0].Beds[5] }, steps[1]], null, [steps[1] with { Awaits = false }, steps[2] with { Awaits = false }], []]);
        var hands = new Hands { Reply = TendReply.Done };
        TendRun run = new(hands, steps, answers.Dequeue);
        Finish(run);
        Assert.Equal("H5 H6 P5 P7", Order(hands.Begun));
        Assert.Equal(TendEnd.Done, run.End);
        Assert.Empty(answers);

        // Without an answer nothing is planted, and the work ends all the same.
        hands = new Hands { Reply = TendReply.Done };
        run = new(hands, steps, () => null);
        Finish(run);
        Assert.Equal(TendEnd.None, run.End);
        run.Tick(Now + TendRun.Patience + TimeSpan.FromSeconds(1));
        Assert.Equal("H5", Order(hands.Begun));
        Assert.Equal(TendEnd.Done, run.End);
    }

    [Fact]
    public void OnlyItsOwnTemporarySeedIsPulledOut()
    {
        var garden = Amberdome();
        var plant = TendPlan.For(garden, false, All with { Water = false }, 0, Now, Krakka(6)).Last(s => s.Job == TendJob.Plant);
        TendStep lend = plant with { Job = TendJob.Lend }, remove = plant with { Job = TendJob.Remove };
        var hands = new Hands { Reply = TendReply.Done };
        Finish(new(hands, [lend, remove, plant]));
        Assert.Equal([TendJob.Lend, TendJob.Remove, TendJob.Plant], hands.Begun.Select(s => s.Job));

        // Without the seed there's nothing to pull out: whatever grows there is the player's.
        hands = new Hands { Reply = TendReply.Done };
        TendRun run = new(hands, [remove]);
        Finish(run);
        Assert.Empty(hands.Begun);
        Assert.Equal(TendStand.LeftAlone, run.Items[0].Stand);
        hands = new Hands { Reply = TendReply.Done, NotAsExpected = plant.Bed.Number };
        Finish(new(hands, [lend, remove, plant]));
        Assert.Equal([TendJob.Lend], hands.Begun.Select(s => s.Job));
    }

    [Fact]
    public void WhatWiltsTomorrowIsWateredOnTheWayButIsNoReasonToStart()
    {
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Round, 1).Beds;
        beds.ForEach(b => Grow(b, ThavnairianOnion, 50, 10));
        var steps = TendPlan.For(garden, false, All, 0, Now);
        Assert.Equal(4, steps.Count);
        Assert.False(TendPlan.Due(steps, Now));

        // Just watered: not again.
        beds[1].Water(Now.AddMinutes(-10));
        Assert.Equal("W1 W3 W4", Order(TendPlan.For(garden, false, All, 0, Now)));
    }

    [Fact]
    public void AWholePatchIsWateredExceptCropsWithMoreThanADayLeft()
    {
        // Onions wilt a day after watering, Curiel Root and Krakka Root after two.
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Deluxe, 1).Beds;
        beds.ForEach(b => b.Clear(Now));
        Grow(beds[0], ThavnairianOnion, 50, 20);
        Grow(beds[1], CurielRoot, 30, 23.9);
        Grow(beds[2], CurielRoot, 30, 24);
        Grow(beds[3], ThavnairianOnion, 50, 2);

        // Ready in five hours: watered with its patch all the same.
        Grow(beds[4], CurielRoot, 115, 30);
        Grow(beds[5], CurielRoot, 115, 10);
        Assert.Equal("W1 W3 W4 W5", Order(TendPlan.For(garden, false, All, 0, Now)));

        // Alone in a patch it's no reason to water, and neither is it for the patch beside it.
        beds[0].Clear(Now);
        beds[2].Clear(Now);
        beds[3].Clear(Now);
        Grow(garden.Planter(PlanterKind.Round, 2).Beds[0], ThavnairianOnion, 50, 20);
        Assert.Equal(2, Assert.Single(TendPlan.For(garden, false, All, 0, Now)).Planter.Number);

        // Nobody knows when it was last watered: it may wilt any time.
        beds[0].See(BedLook.Well, Crops.Find(CurielRoot), Now.AddHours(-2));
        Assert.Contains(TendPlan.For(garden, false, All, 0, Now), s => s.Planter.Number == 1 && s.Bed.Number == 1);

        // A bed that's to be left alone stays dry.
        beds[4].Rule = TendRule.LeaveAlone;
        Assert.DoesNotContain(TendPlan.For(garden, false, All, 0, Now), s => s.Bed == beds[4]);
    }

    [Fact]
    public void ACropThatSomeoneElsePlantedIsWateredAndNeverHarvested()
    {
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Round, 1).Beds;
        beds.ForEach(b => b.Clear(Now));
        Grow(beds[0], ThavnairianOnion, 100, 20);
        Grow(beds[1], KrakkaRoot, 100, 20);
        Grow(beds[2], KrakkaRoot, 100, 20);
        beds[0].See(BedLook.Wilting, Crops.Find(KrakkaRoot), Now);
        beds[1].See(BedLook.Ready, Crops.Find(CurielRoot), Now);
        beds[2].See(BedLook.Ready, Crops.Find(KrakkaRoot), Now);
        beds[3].See(BedLook.Well, Crops.Find(KrakkaRoot), Now);
        Assert.Equal([true, true, false, false], beds.Select(b => b.ByOthers));
        Assert.Equal("W1 W4 H3", Order(TendPlan.For(garden, false, All, 0, Now)));

        // Once it's gone, the bed is the player's again.
        beds[1].See(BedLook.Empty, null, Now);
        Assert.False(beds[1].ByOthers);
        Assert.Equal("W1 W4 H3 P2 P3", Order(TendPlan.For(garden, false, All, 0, Now, Krakka(6))));
    }

    [Fact]
    public void ACropThatShouldBeDeadIsLookedAtAndOneSeenDeadIsLeft()
    {
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Round, 1).Beds;
        beds.ForEach(b => b.Clear(Now));
        Grow(beds[0], ThavnairianOnion, 150, 140);
        Grow(beds[1], ThavnairianOnion, 150, 140);
        beds[1].See(BedLook.Dead, null, Now.AddMinutes(-5));
        Assert.Equal("W1", Order(TendPlan.For(garden, false, All, 0, Now)));
        Assert.True(TendPlan.Due(TendPlan.For(garden, false, All, 0, Now), Now));
    }

    [Fact]
    public void ItGoesFromBedToBedAndSaysSo()
    {
        var garden = Amberdome();
        var hands = new Hands();
        var run = new TendRun(hands, TendPlan.For(garden, false, All, 0, Now));
        run.Tick(Now);
        Assert.Equal("Watering bed 8", new TendPage(run, Page(garden)).Title);
        hands.Reply = TendReply.Done;
        run.Tick(Now);
        hands.Reply = TendReply.Busy;
        run.Tick(Now);

        var page = new TendPage(run, Page(garden));
        Assert.Equal("Watering bed 3", page.Title);
        Assert.Equal("2 of 5. Move your character or press Stop to take over.", page.Line);
        Assert.Equal("Move to take over", page.Short);
        Assert.Equal("2 of 5 in Amberdome", page.LineAt("Amberdome"));
        Assert.Equal((1, 1, 3), page.Parts);
        Assert.Equal(["Water", "Harvest"], page.Groups.Select(g => g.Name));
        Assert.Equal(["Bed 8 watered", "Bed 3 now", "Bed 4 ", "Bed 6 "], page.Groups[0].Rows.Select(r => $"{r.Name} {r.Word}"));
        Assert.Equal("Thavnairian Onion", page.Groups[0].Rows[0].Crop);
        var spots = Page(garden).Spots;
        Assert.Equal((TendStand.Done, TendStand.Now), (page.RowOf(spots[7])!.Stand, page.RowOf(spots[2])!.Stand));
        Assert.Null(page.RowOf(spots[3]));
        Assert.Null(page.Result);
    }

    [Fact]
    public void WhenItsDoneItSaysWhatItDid()
    {
        var garden = Amberdome();
        var hands = new Hands { Reply = TendReply.Done };
        var run = new TendRun(hands, TendPlan.For(garden, false, All, 0, Now));
        Finish(run);
        Assert.Equal(TendEnd.Done, run.End);
        Assert.Null(run.Current);
        garden.Planters[0].Beds[4].Clear(Now);
        var result = new TendPage(run, Page(garden, Now.AddMinutes(2))).Result!;
        Assert.Equal("Done at 7:20 PM", result.Name);
        Assert.Equal(string.Empty, result.Why);
        Assert.Equal(string.Empty, new TendPage(run, Page(garden)).Trouble);

        // The crop that was harvested is still named.
        Assert.Equal(["Watered beds 3, 4, 6 and 8: Thavnairian Onion and Glazenut", "Harvested bed 5: Krakka Root"], result.Jobs.Select(j => $"{j.Title}: {j.About}"));
    }

    [Fact]
    public void ABedThatIsntAsExpectedIsLeftAlone()
    {
        var garden = Amberdome();
        var hands = new Hands { Reply = TendReply.Done, NotAsExpected = 4 };
        var run = new TendRun(hands, TendPlan.For(garden, false, All, 0, Now));
        Finish(run);
        Assert.Equal(TendEnd.Done, run.End);
        var job = new TendPage(run, Page(garden)).Result!.Jobs[^1];
        Assert.Equal("Left bed 4 alone", job.Title);
        Assert.Equal("It wasn't as expected. Have a look at it.", job.About);
        Assert.Equal("EstateKeeper left bed 4 alone. It wasn't as expected. Have a look at it.", new TendPage(run, Page(garden)).Trouble);
    }

    [Fact]
    public void PauseFinishesTheBedAndWaits()
    {
        var garden = Amberdome();
        var hands = new Hands();
        var run = new TendRun(hands, TendPlan.For(garden, false, All, 0, Now));
        run.Tick(Now);
        run.Pause();
        Assert.False(run.Paused);
        Assert.Equal("1 of 5. It waits once this one is done.", new TendPage(run, Page(garden)).Line);
        Assert.Equal("Waits after this one", new TendPage(run, Page(garden)).Short);
        hands.Reply = TendReply.Done;
        run.Tick(Now);
        Assert.True(run.Paused);

        // The player may walk about meanwhile.
        hands.Hindered = TendEnd.Moved;
        run.Tick(Now.AddMinutes(5));
        Assert.Equal(TendEnd.None, run.End);
        var page = new TendPage(run, Page(garden));
        Assert.Equal("Paused", page.Title);
        Assert.Equal("Watering bed 3 comes next, 2 of 5.", page.Line);
        Assert.Equal("Next: bed 3", page.Short);

        hands.Hindered = TendEnd.None;
        run.Resume();
        Finish(run);
        Assert.Equal(TendEnd.Done, run.End);
        Assert.Equal(5, hands.Begun.Count);
    }

    [Theory]
    [InlineData(TendEnd.Moved, "You moved your character, so the rest is yours.")]
    [InlineData(TendEnd.Fight, "A fight started.")]
    [InlineData(TendEnd.Left, "You left the garden.")]
    public void ItStopsWhenThePlayerTakesOverOrAFightStarts(TendEnd why, string words)
    {
        var garden = Amberdome();
        var hands = new Hands();
        var run = new TendRun(hands, TendPlan.For(garden, false, All, 0, Now));
        run.Tick(Now);
        hands.Hindered = why;
        run.Tick(Now);
        Assert.Equal(why, run.End);
        Assert.True(hands.Free);
        var result = new TendPage(run, Page(garden)).Result!;
        Assert.Equal(("Stopped at 7:20 PM", words), (result.Name, result.Why));
        Assert.Empty(result.Jobs);

        // It stays stopped.
        hands.Hindered = TendEnd.None;
        run.Tick(Now);
        run.Stop(Now);
        Assert.Equal(why, run.End);
        Assert.Single(hands.Begun);
    }

    [Fact]
    public void ItStopsWhenTheBagsAreFullOrTheGameDoesntAnswer()
    {
        var garden = Amberdome();
        var full = new TendRun(new Hands { Reply = TendReply.BagsFull }, TendPlan.For(garden, false, All, 0, Now));
        full.Tick(Now);
        full.Tick(Now);
        Assert.Equal(TendEnd.BagsFull, full.End);
        Assert.Equal("Your bags are full. Make some room and start again.", new TendPage(full, Page(garden)).Trouble);

        var silent = new TendRun(new Hands(), TendPlan.For(garden, false, All, 0, Now));
        silent.Tick(Now);
        silent.Tick(Now + TendRun.Patience);
        Assert.Equal(TendEnd.None, silent.End);
        silent.Tick(Now + TendRun.Patience + TimeSpan.FromSeconds(1));
        Assert.Equal(TendEnd.NoAnswer, silent.End);
        Assert.Equal(0, silent.Items.Count(i => i.Stand == TendStand.Now));
    }

    [Fact]
    public void NothingToDoIsDoneAtOnce()
    {
        var run = new TendRun(new Hands(), []);
        run.Tick(Now);
        Assert.Equal(TendEnd.Done, run.End);
    }

    private static void Finish(TendRun run)
    {
        for (var i = 0; i < 50 && run.End == TendEnd.None; i++)
        {
            run.Tick(Now);
        }
    }

    private sealed class Hands : IGardenHands
    {
        public TendReply Reply { get; set; } = TendReply.Busy;

        public int NotAsExpected { get; init; }

        public List<TendStep> Begun { get; } = [];

        public bool Free { get; private set; } = true;

        public TendEnd Hindered { get; set; }

        public void Begin(TendStep step)
        {
            Begun.Add(step);
            Free = false;
        }

        public TendReply Work() => Begun[^1].Bed.Number == NotAsExpected ? TendReply.NotAsExpected : Reply;

        public void LetGo() => Free = true;
    }
}
