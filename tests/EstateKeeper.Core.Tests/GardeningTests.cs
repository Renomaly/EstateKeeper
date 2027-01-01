using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class GardeningTests
{
    private const int KrakkaRoot = 49; // Grows 3 days, wilts after 24 hours.
    private const int CurielRoot = 44; // Grows 5 days, wilts after 48 hours.
    private const int ThavnairianOnion = 50; // Grows 10 days, wilts after 24 hours.
    private const int Tulip = 86; // Grows a day in a flowerpot, and is ready before it could wilt.
    private const uint Topsoil = 7766;

    private static readonly DateTimeOffset Planted = new(2026, 12, 25, 20, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset After(double hours) => Planted.AddHours(hours);

    private static Crop Crop(int id) => Crops.Find(id)!;

    private static Bed PlantedBed(int crop)
    {
        var bed = new Bed();
        bed.Plant(Crop(crop), Topsoil, Planted);
        return bed;
    }

    private static BedReading Read(Bed bed, double hours) => BedReading.Of(bed, After(hours));

    [Fact]
    public void EveryCropOfTheGameHasItsTimes()
    {
        Assert.Equal(Enumerable.Range(1, 108), Crops.All.Select(c => c.Id));
        Assert.Equal(108, Crops.All.Select(c => c.Seed).Distinct().Count());
        Assert.All(Crops.All, c =>
        {
            Assert.InRange(c.GrowHours, 12, 240);
            Assert.True(c.WiltHours is null or 24 or 36 or 48);

            // Without a time to wilt, it's ready before the thirstiest crop would die.
            Assert.True(c.WiltHours is not null || c.GrowHours <= 48);
            Assert.True(!c.PotOnly || c is { GrowHours: 24, WiltHours: null });
        });
        Assert.Equal(KrakkaRoot, Crops.OfSeed(Crop(KrakkaRoot).Seed)?.Id);
        Assert.Null(Crops.OfSeed(Topsoil));
        Assert.Null(Crops.Find(0));
    }

    // The rule for the colours: nothing until six hours before it can wilt, although the onion needs water every day. The game shows
    // it wilting up to 63 minutes after its time.
    [Theory]
    [InlineData(0, BedState.Growing)]
    [InlineData(17.9, BedState.Growing)]
    [InlineData(18, BedState.WaterSoon)]
    [InlineData(23.9, BedState.WaterSoon)]
    [InlineData(25, BedState.WaterSoon)]
    [InlineData(25.06, BedState.Wilting)]
    [InlineData(49, BedState.Wilting)]
    [InlineData(49.06, BedState.Dead)]
    public void ACropThatNobodyWatersWiltsAndDies(double hours, BedState state)
    {
        var reading = Read(PlantedBed(ThavnairianOnion), hours);
        Assert.Equal(state, reading.State);
        Assert.False(reading.Seen);
        if (state != BedState.Dead)
        {
            Assert.Equal((After(24) + Bed.GameUpdate, After(48), After(240) + Bed.GameUpdate), (reading.WiltsAt, reading.DiesAt, reading.ReadyAt));
        }
    }

    // Renomaly, 2026-12-30: ""Wilts at" being an hour early shouldnt be the case." A Garlic that was due at 11:18 AM smoked at 12:13 PM.
    [Fact]
    public void ItWiltsWhenTheGameIsSureToShowIt()
    {
        var bed = PlantedBed(ThavnairianOnion);
        Assert.Equal((After(24) + Bed.GameUpdate, After(24), After(48)), (Read(bed, 0).WiltsAt, Read(bed, 0).WiltsFrom, Read(bed, 0).DiesAt));

        // Seen well a little after its time, it's no sign that someone else watered it.
        bed.See(BedLook.Well, Crop(ThavnairianOnion), After(24.9));
        Assert.Equal((BedState.WaterSoon, After(24) + Bed.GameUpdate, After(48)), (Read(bed, 25).State, Read(bed, 25).WiltsAt, Read(bed, 25).DiesAt));
        Assert.Equal((BedState.Wilting, false), (Read(bed, 25.06).State, Read(bed, 25.06).Seen));

        // Once it's seen wilting, nothing is added, and it still dies a day after its own time at the earliest.
        bed.See(BedLook.Wilting, Crop(ThavnairianOnion), After(24.95));
        Assert.Equal((BedState.Wilting, true, After(48)), (Read(bed, 24.95).State, Read(bed, 24.95).Seen, Read(bed, 24.95).DiesAt));
    }

    [Fact]
    public void WateringStartsTheClockAgain()
    {
        var bed = PlantedBed(ThavnairianOnion);
        bed.Water(After(20));
        Assert.Equal((BedState.Growing, After(44) + Bed.GameUpdate, After(44)), (Read(bed, 24).State, Read(bed, 24).WiltsAt, Read(bed, 24).WiltsFrom));

        // A wilting crop recovers, and still ripens on time.
        bed.See(BedLook.Wilting, Crop(ThavnairianOnion), After(45));
        Assert.Equal((BedState.Wilting, true, After(68)), (Read(bed, 45).State, Read(bed, 45).Seen, Read(bed, 45).DiesAt));
        bed.Water(After(46));
        Assert.Equal((BedState.Growing, After(70) + Bed.GameUpdate, After(240) + Bed.GameUpdate), (Read(bed, 46).State, Read(bed, 46).WiltsAt, Read(bed, 46).ReadyAt));
    }

    [Fact]
    public void ACropThatIsReadyFirstNeedsNoMoreWater()
    {
        var bed = PlantedBed(KrakkaRoot);
        bed.Water(After(23));
        Assert.True(Read(bed, 46).ToWater);
        bed.Water(After(48));
        var last = Read(bed, 71);
        Assert.Equal((BedState.Growing, null, null, After(72) + Bed.GameUpdate), (last.State, last.WiltsAt, last.DiesAt, last.ReadyAt));

        // The game shows it at its next update, up to 63 minutes later.
        Assert.Equal((BedState.Growing, BedState.Ready), (Read(bed, 73).State, Read(bed, 73.06).State));
        Assert.Equal(BedState.Ready, Read(bed, 2000).State);

        var pot = PlantedBed(Tulip);
        Assert.Equal((BedState.Growing, null), (Read(pot, 23).State, Read(pot, 23).WiltsAt));
        Assert.Equal(BedState.Ready, Read(pot, 25.06).State);
    }

    [Fact]
    public void ACropCanRipenWhileItWilts()
    {
        // Watered at 40 hours, it wilts from 64 and is ready at 72, before it would die.
        var bed = PlantedBed(KrakkaRoot);
        bed.Water(After(23));
        bed.Water(After(40));
        Assert.Equal((BedState.Wilting, After(64) + Bed.GameUpdate, null), (Read(bed, 66).State, Read(bed, 66).WiltsAt, Read(bed, 66).DiesAt));
        Assert.Equal(BedState.Ready, Read(bed, 73.06).State);
    }

    [Theory]
    [InlineData(23.5)]
    [InlineData(24)]
    [InlineData(47.5)]
    [InlineData(48)]
    public void ACropWhoseTimeHasComeNeedsNoWaterUntilTheGameShowsIt(double after)
    {
        // It would wilt or die between its time and the game's next update, which shows it ripe.
        var bed = PlantedBed(ThavnairianOnion);
        bed.ReadyAt = After(after);
        var waits = Read(bed, after + 1);
        Assert.Equal((BedState.Growing, false, null, null), (waits.State, waits.ToWater, waits.WiltsAt, waits.DiesAt));
        Assert.Equal(BedState.Ready, Read(bed, after + 1.06).State);
    }

    [Fact]
    public void FertilizerTakesAHundredthOffTheTimeLeft()
    {
        var bed = PlantedBed(CurielRoot);
        Assert.True(bed.TakesFertilizer(After(20)));
        bed.Fertilize(After(20));
        Assert.Equal(After(119), bed.ReadyAt);
        Assert.False(bed.TakesFertilizer(After(20.9)));
        Assert.True(bed.TakesFertilizer(After(21)));
        Assert.Equal(0.5f, Read(bed, 59.5).Grown!.Value, 0.001f);
    }

    [Fact]
    public void ACropNobodySawPlantedIsReadyAtTheLatest()
    {
        // Seen for the first time, doing well: planted now at the latest, and nobody knows when it was watered.
        var bed = new Bed();
        Assert.Equal(BedState.Unknown, Read(bed, 0).State);
        bed.See(BedLook.Well, Crop(CurielRoot), Planted);
        var first = Read(bed, 0);
        Assert.Equal((BedState.Growing, true, After(120) + Bed.GameUpdate, null), (first.State, first.ReadyByThen, first.ReadyAt, first.WiltsAt));
        Assert.Equal((After(24) - Bed.GameUpdate, After(24) - Bed.GameUpdate, null), (first.DiesAt, first.WaterBy, first.Grown));

        // It can't die before that day is over, but it may be wilting already, so it's to be watered half a day before that.
        Assert.Equal((BedState.Growing, BedState.WaterSoon), (Read(bed, 10.9).State, Read(bed, 10.96).State));
        Assert.Equal((BedState.WaterSoon, BedState.Wilting), (Read(bed, 49).State, Read(bed, 49.06).State));

        // Watered once, its times are known. It turns out to be ready sooner.
        bed.Water(After(1));
        Assert.Equal((BedState.Growing, After(49) + Bed.GameUpdate), (Read(bed, 2).State, Read(bed, 2).WiltsAt));
        bed.See(BedLook.Ready, Crop(CurielRoot), After(30));
        Assert.Equal((BedState.Ready, true, After(30)), (Read(bed, 31).State, Read(bed, 31).Seen, Read(bed, 31).ReadyAt));
    }

    [Fact]
    public void SomeoneElsesWateringShowsWhenTheCropIsStillWell()
    {
        // It should have wilted at 24 hours and does well at 30, so it was watered between 6 and 30 hours, or in the hour before that
        // which the game can be late.
        var bed = PlantedBed(ThavnairianOnion);
        bed.See(BedLook.Well, Crop(ThavnairianOnion), After(30));
        var reading = Read(bed, 30);
        Assert.Equal((BedState.Growing, null, After(54) - Bed.GameUpdate, false), (reading.State, reading.WiltsAt, reading.WaterBy, reading.ReadyByThen));
        Assert.Equal(BedState.WaterSoon, Read(bed, 48).State);
        Assert.Equal((BedState.WaterSoon, BedState.Wilting), (Read(bed, 55).State, Read(bed, 55.06).State));
        Assert.Equal((BedState.Wilting, BedState.Dead), (Read(bed, 79).State, Read(bed, 79.06).State));
    }

    [Fact]
    public void SaysHowSureItIsOfTheLastWatering()
    {
        var bed = PlantedBed(ThavnairianOnion);
        bed.Water(After(6));
        Assert.Equal(new LastWatering(Certainty.Seen, After(6)), LastWatering.Of(bed));

        // It should have wilted at 30. The game can be an hour late with that, but not ten.
        bed.See(BedLook.Well, Crop(ThavnairianOnion), After(30.5));
        Assert.Equal(new LastWatering(Certainty.Seen, After(6)), LastWatering.Of(bed));
        bed.See(BedLook.Well, Crop(ThavnairianOnion), After(40));
        Assert.Equal(new LastWatering(Certainty.Estimated, After(16) - Bed.GameUpdate), LastWatering.Of(bed));

        // It never counts on a watering just before the look: the crop's time to wilt could have come since the game's last update.
        Assert.Equal((After(64) - Bed.GameUpdate, After(40) - Bed.GameUpdate), (Read(bed, 40).DiesAt, BedReading.DryAt(bed)));

        // Wilting two hours after a watering makes no sense, so one of the two is wrong.
        bed.Water(After(50));
        bed.See(BedLook.Wilting, Crop(ThavnairianOnion), After(52));
        Assert.Equal(new LastWatering(Certainty.Unknown, null), LastWatering.Of(bed));

        // Nor is anything known of a crop first seen wilting, or of one that isn't recognised.
        Bed late = new(), strange = new();
        late.See(BedLook.Wilting, Crop(CurielRoot), Planted);
        strange.See(BedLook.Well, null, Planted);
        Assert.Equal([Certainty.Unknown, Certainty.Unknown, Certainty.Unknown], new[] { late, strange, new Bed() }.Select(b => LastWatering.Of(b).How));
    }

    // Renomaly, 2026-12-28: "Anything that can narrow down when something was last watered by someone?"
    [Fact]
    public void WiltingOnOneVisitAndWellOnTheNextWasWateredInBetween()
    {
        var bed = PlantedBed(CurielRoot);
        bed.See(BedLook.Wilting, Crop(CurielRoot), After(50));
        bed.See(BedLook.Well, Crop(CurielRoot), After(60));
        Assert.Equal(new LastWatering(Certainty.Estimated, After(50)), LastWatering.Of(bed));

        // Without the first look, it could have begun to wilt around the second one.
        Assert.Equal(After(98), BedReading.DryAt(bed));

        // A later look doesn't take that away, until its own hours say more.
        bed.See(BedLook.Well, Crop(CurielRoot), After(70));
        Assert.Equal((After(50), After(98)), (LastWatering.Of(bed).At, BedReading.DryAt(bed)));
        bed.See(BedLook.Well, Crop(CurielRoot), After(103));
        Assert.Equal((After(55) - Bed.GameUpdate, After(103) - Bed.GameUpdate), (LastWatering.Of(bed).At, BedReading.DryAt(bed)));

        // The player's own watering is exact, and comes after all of that.
        bed.Water(After(104));
        Assert.Equal((new LastWatering(Certainty.Seen, After(104)), null), (LastWatering.Of(bed), bed.WateredSince));
    }

    [Fact]
    public void EmptyOnOneVisitAndPlantedOnTheNextWasWateredInBetween()
    {
        var bed = new Bed();
        bed.See(BedLook.Empty, null, Planted);
        bed.See(BedLook.Empty, null, After(3));

        // The game shows what grows there, and a click on a later visit how it does.
        Assert.True(bed.Notice(Crop(CurielRoot), After(20)));
        bed.See(BedLook.Well, Crop(CurielRoot), After(30));
        Assert.Equal(new LastWatering(Certainty.Estimated, After(3)), LastWatering.Of(bed));
        Assert.Equal((null, After(75)), (Read(bed, 30).WiltsAt, Read(bed, 30).DiesAt));

        // Wilting later, it can't have begun before that either.
        bed.See(BedLook.Wilting, Crop(CurielRoot), After(60));
        Assert.Equal((After(51), After(75)), (bed.WiltingFrom, Read(bed, 60).DiesAt));

        // Harvested and planted again between two visits is the same.
        bed.See(BedLook.Ready, Crop(CurielRoot), After(150));
        bed.See(BedLook.Well, Crop(CurielRoot), After(170));
        Assert.Equal((After(150), After(198)), (LastWatering.Of(bed).At, BedReading.DryAt(bed)));
    }

    [Fact]
    public void WhatOnlyThePlayerSaysNarrowsNothingDown()
    {
        // They say that it's empty, and the game shows a crop later: it may have been there all along.
        var bed = PlantedBed(CurielRoot);
        bed.Clear(After(60), shown: false);
        bed.See(BedLook.Well, Crop(CurielRoot), After(61));
        Assert.Equal((null, After(61) - Bed.GameUpdate), (bed.WateredSince, BedReading.DryAt(bed)));

        // The same when they say what grows in a bed that was empty.
        var told = new Bed();
        told.See(BedLook.Empty, null, Planted);
        told.Tell(Crop(CurielRoot), null, After(10));
        Assert.Null(told.WateredSince);

        // Nor does the time when they say something about a crop that was seen wilting.
        var wilting = PlantedBed(CurielRoot);
        wilting.See(BedLook.Wilting, Crop(CurielRoot), After(50));
        wilting.Tell(Crop(CurielRoot), Planted, After(55));
        wilting.See(BedLook.Well, Crop(CurielRoot), After(60));
        Assert.Equal(After(50), wilting.WateredSince);
    }

    // Anyone may water, harvest and plant at any time, and the player only looks now and then. Whatever is worked out from that must
    // never be later than the truth, or a crop dies that was said to be safe.
    [Theory]
    [InlineData(ThavnairianOnion, false)]
    [InlineData(CurielRoot, false)]
    [InlineData(ThavnairianOnion, true)]
    [InlineData(CurielRoot, true)]
    public void NoLimitIsEverLaterThanTheTruth(int crop, bool hourly)
    {
        // The game shows a crop wilting at once, or only at its next update.
        double Shown(double at) => hourly ? Math.Floor(at / Bed.GameUpdate.TotalHours) * Bed.GameUpdate.TotalHours : at;
        var (random, narrowed, looks) = (new Random(crop), 0, 0);
        for (var garden = 0; garden < 400; garden++)
        {
            var (bed, grows, wilts, at) = (new Bed(), Crop(crop).GrowHours, Crop(crop).WiltHours!.Value, 0d);
            double? planted = null, watered = null;
            while (at < 900)
            {
                at += random.NextDouble() * 20;
                var dead = watered + wilts + 24 < at && !(planted + grows < watered + wilts + 24);
                var ripe = !dead && planted + grows <= at;
                switch (random.Next(5))
                {
                    case 0 when planted is null || ripe || dead:
                        planted = watered = random.Next(3) == 0 ? null : at;
                        break;
                    case 1 when planted is not null && !ripe && !dead:
                        watered = at;
                        break;
                    case 2 when planted is not null && !ripe && !dead && random.Next(4) == 0:
                        bed.See(Shown(at) - watered >= wilts ? BedLook.Wilting : BedLook.Well, Crop(crop), After(at));
                        bed.Water(After(at));
                        watered = at;
                        break;
                    case 3 or 4:
                        bed.See(planted is null ? BedLook.Empty : dead ? BedLook.Dead : ripe ? BedLook.Ready : Shown(at) - watered >= wilts ? BedLook.Wilting : BedLook.Well, planted is null ? null : Crop(crop), After(at));
                        if (planted is null || dead || ripe)
                        {
                            break;
                        }

                        looks++;
                        narrowed += BedReading.DryAt(bed) > After(at) && bed.LastWatered is null ? 1 : 0;
                        Assert.True(!(LastWatering.Of(bed).At > After(watered!.Value)), $"garden {garden}, {at:0.0} h: watered {watered:0.0} h, said after {LastWatering.Of(bed).At - Planted}");
                        Assert.True(!(BedReading.DryAt(bed) > After(Math.Max(at, watered.Value + wilts))), $"garden {garden}, {at:0.0} h: wilts at {watered + wilts:0.0} h, said {BedReading.DryAt(bed) - Planted}");
                        Assert.True(!(Read(bed, at).DiesAt > After(watered.Value + wilts + 24)), $"garden {garden}, {at:0.0} h: dies at {watered + wilts + 24:0.0} h, said {Read(bed, at).DiesAt - Planted}");
                        break;
                }
            }
        }

        Assert.InRange(narrowed, looks / 20, looks);
    }

    [Fact]
    public void ACropFirstSeenWiltingCanDieAnyMoment()
    {
        var bed = new Bed();
        bed.See(BedLook.Wilting, Crop(CurielRoot), Planted);
        Assert.Equal((BedState.Wilting, true, Planted), (Read(bed, 0).State, Read(bed, 0).Seen, Read(bed, 0).DiesAt));

        // Seen well at 10 hours and wilting at 12, it can't have begun before the game's last update before 10.
        var watched = new Bed();
        watched.See(BedLook.Well, Crop(CurielRoot), After(10));
        watched.See(BedLook.Wilting, Crop(CurielRoot), After(12));
        watched.See(BedLook.Wilting, Crop(CurielRoot), After(14));
        Assert.Equal(After(34) - Bed.GameUpdate, Read(watched, 14).DiesAt);
    }

    [Fact]
    public void ACropInTheBedOfAnotherIsNew()
    {
        var bed = PlantedBed(KrakkaRoot);
        bed.See(BedLook.Well, Crop(CurielRoot), After(5));
        Assert.Equal((CurielRoot, null, 0u, After(125)), (bed.Crop, bed.PlantedAt, bed.Soil, bed.ReadyAt));

        // The same crop, doing well long after it was ready: harvested and planted again.
        var again = PlantedBed(KrakkaRoot);
        again.See(BedLook.Well, Crop(KrakkaRoot), After(200));
        Assert.Equal((null, After(272)), (again.PlantedAt, again.ReadyAt));

        // A little late, the game just hasn't got to it yet.
        var late = PlantedBed(KrakkaRoot);
        late.Water(After(50));
        late.See(BedLook.Well, Crop(KrakkaRoot), After(72.5));
        Assert.Equal((Planted, After(72.5) + Bed.GameUpdate), (late.PlantedAt, late.RipeBy));
        Assert.Equal((BedState.Growing, BedState.Ready), (Read(late, 73.5).State, Read(late, 73.56).State));
    }

    [Fact]
    public void AnUnknownCropKeepsItsWateringOnceItsNameIsKnown()
    {
        var bed = new Bed();
        bed.See(BedLook.Well, null, Planted);
        Assert.Equal((0, null), (bed.Crop, bed.ReadyAt));
        bed.Water(After(1));
        bed.See(BedLook.Well, Crop(CurielRoot), After(2));
        Assert.Equal((CurielRoot, After(1), After(122)), (bed.Crop, bed.WateredAt, bed.ReadyAt));
    }

    [Fact]
    public void AHarvestedBedIsEmpty()
    {
        var bed = PlantedBed(KrakkaRoot);
        bed.Clear(After(73));
        Assert.Equal((0, 0u, null, null), (bed.Crop, bed.Soil, bed.ReadyAt, bed.WateredAt));
        Assert.Equal((BedState.Empty, true), (Read(bed, 500).State, Read(bed, 500).Seen));
        bed.Water(After(74));
        Assert.Null(bed.WateredAt);
    }

    [Fact]
    public void ADeadCropCantBeWatered()
    {
        var bed = PlantedBed(ThavnairianOnion);
        bed.See(BedLook.Dead, Crop(ThavnairianOnion), After(49));
        bed.Water(After(50));
        Assert.Equal((BedState.Dead, true), (Read(bed, 50).State, Read(bed, 50).Seen));
        Assert.False(bed.TakesFertilizer(After(50)));
    }

    [Theory]
    [InlineData(PlanterKind.Round, 4)]
    [InlineData(PlanterKind.Oblong, 6)]
    [InlineData(PlanterKind.Deluxe, 8)]
    [InlineData(PlanterKind.Flowerpot, 1)]
    public void APlanterHasTheGamesBeds(PlanterKind kind, int beds)
    {
        var planter = new Garden().Planter(kind, 1);
        Assert.Equal(Enumerable.Range(1, beds), planter.Beds.Select(b => b.Number));
    }

    [Fact]
    public void PatchesAndFlowerpotsAreCountedApart()
    {
        var garden = new Garden();
        var pot = garden.Planter(PlanterKind.Flowerpot, 1);
        var second = garden.Planter(PlanterKind.Oblong, 2);
        var first = garden.Planter(PlanterKind.Deluxe, 1);
        Assert.Equal([first, second, pot], garden.Planters);
        Assert.Same(first, garden.Planter(PlanterKind.Deluxe, 1));

        // Another kind of patch in its place starts afresh.
        first.Beds[0].Plant(Crop(KrakkaRoot), Topsoil, Planted);
        var round = garden.Planter(PlanterKind.Round, 1);
        Assert.Equal([round, second, pot], garden.Planters);
        Assert.Equal(BedState.Unknown, BedReading.Of(round.Beds[0], Planted).State);
    }

    // The deluxe patch and two flowerpots of the approved Garden page.
    [Fact]
    public void AGardenCountsItsBeds()
    {
        var garden = new Garden();
        var beds = garden.Planter(PlanterKind.Deluxe, 1).Beds;
        foreach (var bed in beds)
        {
            bed.Plant(Crop(ThavnairianOnion), Topsoil, Planted);
        }

        beds[0].Water(After(23));
        beds[1].Water(After(24));
        beds[4].See(BedLook.Ready, null, After(25));
        beds[6].Clear(After(25));
        beds[5].See(BedLook.Dead, null, After(25));
        beds[7].Look = BedLook.Unseen;
        garden.Planter(PlanterKind.Flowerpot, 1).Beds[0].Plant(Crop(Tulip), 0, After(20));

        var counts = GardenCounts.Of(garden, After(25.5));
        Assert.Equal((2, 2, 1, 3, 1, 1, 1), (counts.ToWater, counts.Wilting, counts.Ready, counts.Growing, counts.Empty, counts.Dead, counts.Unknown));
        Assert.Equal((After(44) + Bed.GameUpdate, After(47) + Bed.GameUpdate, After(48)), (counts.NextReadyAt, counts.NextWaterAt, counts.NextDiesAt));
    }

    [Fact]
    public void AGardenIsSavedWithItsHome()
    {
        var folder = Directory.CreateTempSubdirectory("garden").FullName;
        try
        {
            var home = new Estate();
            home.Garden = new Garden();
            home.Garden.Planter(PlanterKind.Round, 1).Beds[2].Plant(Crop(KrakkaRoot), Topsoil, Planted);
            var path = Path.Combine(folder, "estate-data.json");
            new JsonFileStore<EstateData>(path).Save(new EstateData { Estates = [home, new Estate()] });
            Assert.DoesNotContain("growing", File.ReadAllText(path));

            var saved = new JsonFileStore<EstateData>(path).Load().Value.Estates;
            Assert.Null(saved[1].Garden);
            var bed = saved[0].Garden!.Planter(PlanterKind.Round, 1).Beds[2];
            Assert.Equal((3, KrakkaRoot, Topsoil, After(72)), (bed.Number, bed.Crop, bed.Soil, bed.ReadyAt));
            Assert.Equal(BedReading.Of(home.Garden.Planters[0].Beds[2], After(20)), BedReading.Of(bed, After(20)));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
