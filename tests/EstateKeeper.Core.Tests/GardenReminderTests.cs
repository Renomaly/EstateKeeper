using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>When the player is told about their gardens, and in which words (mock-up approved by Renomaly, 2026-12-24).</summary>
public class GardenReminderTests
{
    // The onion wilts after 24 hours and grows for 10 days.
    private const int KrakkaRoot = 49, ThavnairianOnion = 50, Tulip = 86;

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(11), "test", "test");
    private static readonly DateTimeOffset Evening = new(2026, 12, 28, 19, 20, 0, TimeSpan.FromHours(11));
    private static readonly GardenReminderChoices Usual = new(true, false, true, HarvestReminder.EachCrop, false, true);

    private static string NameOf(Crop crop) => crop.Id switch
    {
        KrakkaRoot => "Krakka Root",
        ThavnairianOnion => "Thavnairian Onion",
        Tulip => "Tulip",
        _ => $"Crop {crop.Id}",
    };

    private static Estate Home(string name = "Amberdome") => new() { Nickname = name, World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9, Garden = new Garden() };

    private static HomeGarden At(Estate home, DateTimeOffset now) => new(home, new GardenPage(home.Garden!, now, Zone, NameOf));

    private static List<Bed> Patch(Estate home, int number = 1) => home.Garden!.Planter(PlanterKind.Deluxe, number).Beds;

    private static void Onion(Bed bed, DateTimeOffset watered)
    {
        bed.Plant(Crops.Find(ThavnairianOnion)!, 0, watered.AddDays(-3));
        bed.Water(watered);
    }

    // Checks every minute, as the plugin does, and gives when each reminder came.
    private static List<(DateTimeOffset At, GardenReminder Reminder)> Run(Estate home, DateTimeOffset from, TimeSpan span, GardenReminderChoices choices, Action<DateTimeOffset>? meanwhile = null)
    {
        List<(DateTimeOffset, GardenReminder)> came = [];
        for (var now = from; now < from + span; now = now.AddMinutes(1))
        {
            meanwhile?.Invoke(now);
            foreach (var reminder in GardenReminders.Due(At(home, now), now.AddMinutes(-1), now, choices))
            {
                came.Add((now, reminder));
                if (reminder is { Kind: GardenReminderKind.Water, Only: false })
                {
                    home.Garden!.WaterToldAt = now;
                }
            }
        }

        return came;
    }

    [Fact]
    public void WaterIsToldTwoHoursBeforeWiltingAndThreeHoursBeforeDying()
    {
        var home = Home();
        Onion(Patch(home)[2], Evening);
        var came = Run(home, Evening, TimeSpan.FromHours(50), Usual);
        Assert.Equal([Evening.AddHours(22), Evening.AddHours(45)], came.Select(c => c.At));
        Assert.Equal(("Water 1 crop tonight", "Bed 3 wilts by 8:23 PM", Tone.Attention), (came[0].Reminder.Title, came[0].Reminder.Note.Words, came[0].Reminder.Note.Tone));
        Assert.Equal(("Bed 3 is wilting and dies at 7:20 PM", Tone.Lost), (came[1].Reminder.Note.Words, came[1].Reminder.Note.Tone));
        Assert.Equal(Evening.AddHours(48), came[1].Reminder.DueAt);
    }

    [Fact]
    public void EachMomentIsAChoice()
    {
        var home = Home();
        Onion(Patch(home)[2], Evening);
        Assert.Empty(Run(home, Evening, TimeSpan.FromHours(50), Usual with { BeforeWilting = false, BeforeDying = false }));
        home.Garden!.WaterToldAt = null;
        Assert.Equal(Evening.AddHours(24) + Bed.GameUpdate, Assert.Single(Run(home, Evening, TimeSpan.FromHours(50), Usual with { BeforeWilting = false, Wilting = true, BeforeDying = false })).At);
    }

    [Fact]
    public void ARoundOfWateringIsToldOnce()
    {
        // Watered one after the other, within eight minutes.
        var home = Home();
        var beds = Patch(home);
        for (var i = 0; i < beds.Count; i++)
        {
            Onion(beds[i], Evening.AddMinutes(i));
        }

        // The player waters the first ones while the others come due.
        var came = Run(home, Evening, TimeSpan.FromHours(30), Usual, now =>
        {
            if (now == Evening.AddHours(22).AddMinutes(3))
            {
                beds[0].Water(now);
                beds[1].Water(now);
            }
        });
        var (at, reminder) = Assert.Single(came);
        Assert.Equal(Evening.AddHours(22), at);
        Assert.Equal(("Water 8 crops tonight", "The first wilts by 8:23 PM"), (reminder.Title, reminder.Note.Words));
    }

    [Fact]
    public void WithoutOneForTheGardenEachCropHasItsOwn()
    {
        var home = Home();
        var beds = Patch(home);
        Onion(beds[0], Evening);
        Onion(beds[1], Evening.AddMinutes(1));
        beds[4].Plant(Crops.Find(KrakkaRoot)!, 0, Evening.AddMinutes(-10));
        beds[4].Look = BedLook.Well;
        beds[4].ReadyAt = Evening.AddHours(20);
        var came = Run(home, Evening, TimeSpan.FromHours(23), Usual with { OnePerGarden = false });
        Assert.Equal(["Krakka Root ready to harvest", "Water Thavnairian Onion tonight", "Water Thavnairian Onion tonight"], came.Select(c => c.Reminder.Title));
        Assert.Equal(["Bed 5", "Bed 1 wilts by 8:23 PM", "Bed 2 wilts by 8:24 PM"], came.Select(c => c.Reminder.Note.Words));
        Assert.Equal(3, came.Select(c => c.Reminder.Key).Distinct().Count());
    }

    [Fact]
    public void ACropThatIsReadyFirstNeedsNoWater()
    {
        var home = Home();
        var bed = Patch(home)[0];
        Onion(bed, Evening);
        bed.ReadyAt = Evening.AddHours(23.5);
        var (at, reminder) = Assert.Single(Run(home, Evening, TimeSpan.FromHours(50), Usual));

        // The game gets to it by 7:53 PM: the reminder comes at 8 PM rather than at 6:50 PM.
        Assert.Equal((new DateTimeOffset(2026, 12, 29, 20, 0, 0, Evening.Offset), GardenReminderKind.Harvest), (at, reminder.Kind));
        Assert.Equal(("1 crop ready to harvest", "Thavnairian Onion", Tone.Plain), (reminder.Title, reminder.Note.Words, reminder.Note.Tone));
    }

    [Fact]
    public void WhatThePlayerSawReadyIsNoNews()
    {
        var home = Home();
        var bed = Patch(home)[0];
        Onion(bed, Evening);
        bed.See(BedLook.Ready, bed.Growing, Evening.AddMinutes(5));
        Assert.Empty(Run(home, Evening.AddMinutes(5), TimeSpan.FromHours(3), Usual));
    }

    // The player is in the yard, and the game shows two of them ripe sooner than reckoned.
    [Theory]
    [InlineData(HarvestReminder.EachCrop)]
    [InlineData(HarvestReminder.WholePatch)]
    public void WhatTheGameShowsAsRipeIsToldAtOnceAndOnlyOnce(HarvestReminder when)
    {
        var home = Home();
        var beds = Patch(home);
        beds.ForEach(b => b.Clear(Evening));
        Onion(beds[0], Evening);
        Onion(beds[1], Evening);
        var came = Run(home, Evening, TimeSpan.FromDays(4), Usual with { BeforeWilting = false, BeforeDying = false, Harvest = when }, now =>
        {
            if (now == Evening.AddMinutes(20))
            {
                beds.Take(2).ToList().ForEach(b => b.Ripens(null, now.AddSeconds(-5)));
            }
        });
        var (at, reminder) = Assert.Single(came);
        Assert.Equal((Evening.AddMinutes(20), "2 crops ready to harvest"), (at, reminder.Title));

        // Whose reminder has come already isn't told again on the way to them.
        beds[2].Plant(Crops.Find(KrakkaRoot)!, 0, Evening.AddDays(-9));
        beds[2].Water(Evening.AddDays(4).AddHours(-3));
        beds[2].Ripens(null, Evening.AddDays(4));
        Assert.Empty(Run(home, Evening.AddDays(4), TimeSpan.FromHours(3), Usual with { BeforeWilting = false, BeforeDying = false, Harvest = when }));
    }

    [Fact]
    public void AWholePatchWaitsForItsLastCropAndNotForOtherPatches()
    {
        var home = Home();
        var (first, second) = (Patch(home), Patch(home, 2));
        first[0].Plant(Crops.Find(KrakkaRoot)!, 0, Evening);
        first[1].Plant(Crops.Find(KrakkaRoot)!, 0, Evening);
        first[2].Clear(Evening);
        second[0].Plant(Crops.Find(KrakkaRoot)!, 0, Evening);
        for (var i = 3; i < 8; i++)
        {
            first[i].Clear(Evening);
        }

        (first[0].ReadyAt, first[1].ReadyAt, second[0].ReadyAt) = (Evening.AddHours(1), Evening.AddHours(3), Evening.AddHours(8));
        var (at, reminder) = Assert.Single(Run(home, Evening, TimeSpan.FromHours(6), Usual with { BeforeWilting = false, BeforeDying = false, Harvest = HarvestReminder.WholePatch }));
        Assert.Equal((new DateTimeOffset(2026, 12, 29, 0, 0, 0, Evening.Offset), "2 crops ready to harvest"), (at, reminder.Title));
        Assert.Empty(Run(home, Evening, TimeSpan.FromHours(6), Usual with { BeforeWilting = false, BeforeDying = false, Harvest = HarvestReminder.Off }));
    }

    [Fact]
    public void AnEmptyBedIsToldOnceADay()
    {
        var home = Home();
        var beds = Patch(home);
        beds.ForEach(b => b.Plant(Crops.Find(KrakkaRoot)!, 0, Evening));
        beds[6].Clear(Evening);
        beds[7].Clear(Evening.AddHours(2));
        var choices = Usual with { BeforeWilting = false, BeforeDying = false, Harvest = HarvestReminder.Off, EmptyBeds = true };

        // Seeing it empty again doesn't put it off.
        var came = Run(home, Evening, TimeSpan.FromHours(60), choices, now =>
        {
            if (now == Evening.AddHours(20))
            {
                beds[6].See(BedLook.Empty, null, now);
            }
        });
        Assert.Equal([Evening.AddDays(1), Evening.AddDays(2)], came.Select(c => c.At));
        Assert.Equal(("2 empty beds", "Beds 7 and 8"), (came[0].Reminder.Title, came[0].Reminder.Note.Words));
        beds[6].Plant(Crops.Find(KrakkaRoot)!, 0, Evening);
        Assert.Null(beds[6].EmptySince);
        Assert.Empty(GardenReminders.Due(At(home, Evening.AddDays(3)), Evening, Evening.AddDays(3), choices with { EmptyBeds = false }));
    }

    [Fact]
    public void AfterDaysAwayThereIsOneAboutHowItIsNow()
    {
        var home = Home();
        var beds = Patch(home);
        Onion(beds[0], Evening);
        Onion(beds[1], Evening.AddHours(6));
        Onion(beds[2], Evening.AddHours(6));
        var now = Evening.AddHours(47);
        var reminder = Assert.Single(GardenReminders.Due(At(home, now), Evening, now, Usual));
        Assert.Equal(("Water 3 crops tonight", "All 3 are wilting, and the first dies at 7:20 PM"), (reminder.Title, reminder.Note.Words));

        // All dead: nothing left to water.
        Assert.Empty(GardenReminders.Due(At(home, Evening.AddDays(4)), Evening, Evening.AddDays(4), Usual));
    }

    [Fact]
    public void ACardFollowsTheGarden()
    {
        var home = Home();
        var beds = Patch(home);
        Onion(beds[0], Evening);
        Onion(beds[1], Evening);
        var now = Evening.AddHours(22);
        var reminder = Assert.Single(GardenReminders.Due(At(home, now), now.AddMinutes(-1), now, Usual));
        beds[0].Water(now);
        Assert.Equal("Water 1 crop tonight", GardenReminders.Again(At(home, now), reminder)?.Title);
        beds[1].Water(now);
        Assert.Null(GardenReminders.Again(At(home, now), reminder));
    }

    [Fact]
    public void AnUnknownWateringIsToldBeforeTheCropCanDie()
    {
        var home = Home();
        var bed = Patch(home)[0];
        bed.See(BedLook.Well, Crops.Find(ThavnairianOnion), Evening);
        var came = Run(home, Evening, TimeSpan.FromHours(24), Usual);
        Assert.Equal([(Evening.AddHours(12) - Bed.GameUpdate, "Bed 1 needs water by 6:17 PM"), (Evening.AddHours(21) - Bed.GameUpdate, "Bed 1 needs water by 6:17 PM")], came.Select(c => (c.At, c.Reminder.Note.Words)));

        // It's told too when the player only wants to hear of wilting, because that may have begun.
        var only = Home();
        Patch(only)[0].See(BedLook.Well, Crops.Find(ThavnairianOnion), Evening);
        Assert.Equal(Evening.AddHours(12) - Bed.GameUpdate, Assert.Single(Run(only, Evening, TimeSpan.FromHours(24), Usual with { BeforeDying = false })).At);
    }

    [Fact]
    public void TheLoginSummaryHasOneRowForEach()
    {
        var (amber, violet, kai) = (Home(), Home("Violet Rest"), Home("Kai's apartment"));
        foreach (var bed in Patch(amber).Take(4))
        {
            Onion(bed, Evening.AddHours(-23));
        }

        foreach (var home in new[] { amber, violet, kai })
        {
            home.Garden!.Planter(PlanterKind.Flowerpot, 1).Beds[0].See(BedLook.Ready, Crops.Find(Tulip), Evening);
        }

        var rows = LoginSummaries.Gardens([At(amber, Evening), At(violet, Evening), At(kai, Evening)], Evening).ToList();
        Assert.Equal(["Water 4 crops", "3 crops ready to harvest"], rows.Select(r => r.Title));
        Assert.Equal(["Amberdome", "Three homes"], rows.Select(r => r.CardDetail));
        Assert.Equal(["by 9:23 PM", null], rows.Select(r => r.Value));
        Assert.Equal([Tone.Attention, Tone.Good], rows.Select(r => r.Tone.Meaning()));
        Assert.Equal([NavTarget.GardenOf(amber.Id), NavTarget.Open(MainTab.Gardens)], rows.Select(r => r.Target));
        Assert.Equal("• Water 4 crops: Amberdome, by 9:23 PM.", rows[0].ChatLine);

        // As in the mock-up: a home that has to be visited in nine days comes after both.
        var visit = new SummaryRow(SummaryRowKind.Home, DigestTone.Soon, "Visit Violet Rest", string.Empty, "9 days left", Evening.AddDays(9));
        Assert.Equal([rows[0], rows[1], visit], LoginSummaries.Order([visit, .. rows]));
        Assert.Empty(LoginSummaries.Gardens([At(Home(), Evening)], Evening));
    }

    [Fact]
    public void TheHeaderSaysWhenWaterIsDue()
    {
        var home = Home();
        Assert.Null(Note(home, Evening));
        Onion(Patch(home)[0], Evening.AddHours(-22.5));
        var note = Note(home, Evening)!;
        Assert.Equal(("2h until watering", "2h", NoteTone.Soon, home.Id), (note.Text, note.Short, note.Tone, note.Home));
        Assert.Equal("Amberdome: 1 to water by 9:53 PM.", note.Tip);

        // Red once it wilts, as on the page.
        note = Note(home, Evening.AddHours(3))!;
        Assert.Equal(("1 crop wilting", "1 wilting", NoteTone.LastDay), (note.Text, note.Short, note.Tone));
        Assert.Equal("Amberdome: 1 crop wilting, dies tomorrow, 8 PM.", note.Tip);

        // Ripe crops have no deadline.
        Patch(home)[0].See(BedLook.Ready, Crops.Find(ThavnairianOnion), Evening);
        note = Note(home, Evening)!;
        Assert.Equal(("1 ready to harvest", NoteTone.Ready, home.Id, "Amberdome: 1 ready to harvest."), (note.Text, note.Tone, note.Home, note.Tip));
        Assert.Null(note.DueIn);
    }

    [Fact]
    public void TheHeaderSaysTheWorstAlone()
    {
        // As in Renomaly's picture: one crop wilts at a home where three more are due sooner than it dies.
        var (amber, kai) = (Home(), Home("Kai's apartment"));
        Onion(Patch(amber)[0], Evening.AddHours(-46));
        foreach (var bed in Patch(amber).Skip(1).Take(3))
        {
            Onion(bed, Evening.AddHours(-23.25));
        }

        foreach (var pot in new[] { 1, 2 })
        {
            kai.Garden!.Planter(PlanterKind.Flowerpot, pot).Beds[0].See(BedLook.Ready, Crops.Find(Tulip), Evening);
        }

        var note = PlaceNotes.Gardening([At(kai, Evening), At(amber, Evening)], Evening)!;
        Assert.Equal(("1 crop wilting", NoteTone.LastDay, amber.Id, 2), (note.Text, note.Tone, note.Home, (int)note.DueIn!.Value.TotalHours));
        Assert.Equal("Amberdome: 1 crop wilting, dies at 9:20 PM, 3 more to water.\nKai's apartment: 2 ready to harvest.", note.Tip);

        // Watered, that one is out of the way; then what's ready is all there is, and any deadline elsewhere goes before it.
        Patch(amber)[0].Water(Evening);
        Assert.Equal(("1h until watering", NoteTone.Soon), PlaceNotes.Gardening([At(kai, Evening), At(amber, Evening)], Evening) is { } soon ? (soon.Text, soon.Tone) : default);
        Patch(amber).ForEach(b => b.Water(Evening));
        note = PlaceNotes.Gardening([At(kai, Evening), At(amber, Evening)], Evening)!;
        Assert.Equal(("2 ready to harvest", "2 ready", NoteTone.Ready), (note.Text, note.Short, note.Tone));
        Assert.Equal((MainPlace.Gardening, note), PlaceNotes.Nearest([null, null, null, note]));
        PlaceNote visit = new("5d to visit", "5d", NoteTone.Plain, string.Empty) { DueIn = TimeSpan.FromDays(5) };
        Assert.Equal((MainPlace.Homes, visit), PlaceNotes.Nearest([null, visit, null, note]));
    }

    private static PlaceNote? Note(Estate home, DateTimeOffset now) => PlaceNotes.Gardening([At(home, now)], now);

    [Fact]
    public void TheMiniWindowPutsWaterBeforeAVisitThatCanWait()
    {
        var (thirsty, ripe, visit) = (Home("Thirsty"), Home("Ripe"), Home("Visit"));
        Onion(Patch(thirsty)[0], Evening.AddHours(-23));
        Patch(ripe)[0].See(BedLook.Ready, Crops.Find(KrakkaRoot), Evening);
        foreach (var (home, days) in new[] { (thirsty, 36), (ripe, 1), (visit, 34) })
        {
            (home.LastVisitAt, home.LastVisitSource, home.OwnerCharacterId, home.Members) = (Evening.AddDays(-days), VisitSource.Seen, 1, [1]);
        }

        Assert.Equal("Thirsty Garden, Visit Visit, Ripe Garden", Picked());
        visit.LastVisitAt = Evening.AddDays(-44.5);
        Assert.Equal("Visit Visit, Thirsty Garden, Ripe Garden", Picked());

        string Picked() => string.Join(", ", MiniPicks.Homes([.. new[] { ripe, visit, thirsty }.Select(h => new HomeNeeds(DemolitionClock.StatusOf(h, [], Evening), 0, At(h, Evening).Page))]).Select(h => $"{h.Home.Status.Estate.Nickname} {h.Why}"));
    }
}
