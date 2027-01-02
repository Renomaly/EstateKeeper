using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What the pages say about a garden, held against the mock-ups Renomaly approved on 24 December 2026.</summary>
public class GardenPageTests
{
    private const int CurielRoot = 44, KrakkaRoot = 49, ThavnairianOnion = 50, Glazenut = 42, Tulip = 86, Viola = 79;

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(11), "test", "test");

    // Monday evening, as in the mock-ups.
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 19, 20, 0, TimeSpan.FromHours(11));

    private static DateTimeOffset Ago(double hours) => Now.AddHours(-hours);

    private static string NameOf(Crop crop) => crop.Id switch
    {
        CurielRoot => "Curiel Root",
        KrakkaRoot => "Krakka Root",
        ThavnairianOnion => "Thavnairian Onion",
        Glazenut => "Glazenut",
        Tulip => "Tulip",
        Viola => "Viola",
        _ => $"Crop {crop.Id}",
    };

    private static GardenPage Page(Garden garden, DateTimeOffset? now = null) => new(garden, now ?? Now, Zone, NameOf);

    private static void Grow(Bed bed, int crop, double planted, double watered)
    {
        bed.Plant(Crops.Find(crop)!, 7766, Ago(planted));
        bed.Water(Ago(watered));
    }

    // The deluxe patch and two flowerpots of the Garden page.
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
        beds[6].Clear(Ago(3));
        Grow(beds[7], ThavnairianOnion, 197, 45.5);
        garden.Planter(PlanterKind.Flowerpot, 1).Beds[0].Plant(Crops.Find(Tulip)!, 0, Ago(9.8));
        garden.Planter(PlanterKind.Flowerpot, 2).Beds[0].Plant(Crops.Find(Viola)!, 0, Ago(9.8));
        return garden;
    }

    private static Garden Planted(PlanterKind kind, int crop, double planted, double watered, int patches = 1)
    {
        var garden = new Garden();
        for (var i = 1; i <= patches; i++)
        {
            foreach (var bed in garden.Planter(kind, i).Beds)
            {
                Grow(bed, crop, planted, watered);
            }
        }

        return garden;
    }

    [Fact]
    public void ThePageSaysWhatTheGardenHas()
    {
        var page = Page(Amberdome());
        Assert.Equal("A deluxe patch and two flowerpots", page.Holds);
        Assert.Equal("deluxe patch and 2 flowerpots", page.HoldsBeside);
        Assert.Equal("8 beds, 2 flowerpots", page.HoldsBriefly);
        Assert.Equal("Three deluxe patches", Page(Planted(PlanterKind.Deluxe, KrakkaRoot, 1, 1, 3)).Holds);
        Assert.Equal("An oblong patch", Page(Planted(PlanterKind.Oblong, KrakkaRoot, 1, 1)).Holds);
    }

    [Fact]
    public void TheNumbersOverItSayWhatNeedsThePlayer()
    {
        Assert.Equal(
            [
                (4, "To water", "within 6 hours", Tone.Attention),
                (1, "Ready to harvest", "Krakka Root", Tone.Good),
                (4, "Growing", "next tomorrow, 11 AM", Tone.Plain),
                (1, "Empty", "bed 7", Tone.Plain),
            ],
            Page(Amberdome()).Cells.Select(c => (c.Count, c.Name, c.Note, c.Tone)));

        // Everything watered and planted.
        var tended = Planted(PlanterKind.Deluxe, ThavnairianOnion, 100, 1);
        Assert.Equal(
            [(0, "next tomorrow, 7 PM"), (0, "next Sun 3 Jan, 5 PM"), (8, "every bed")],
            Page(tended).Cells.Select(c => (c.Count, c.Note)));
    }

    [Fact]
    public void WhatThereIsToDoStandsInOrder()
    {
        var days = Page(Amberdome()).Days;
        Assert.Equal(["Tonight", "Tomorrow", "Later"], days.Select(d => d.Name));
        Assert.Equal(
            [
                ("Water bed 8", "Thavnairian Onion, wilting", "dies at 9:50 PM", Tone.Lost),
                ("Water beds 3, 4 and 6", "Thavnairian Onion and Glazenut", "wilt by 9:08 PM", Tone.Attention),
                ("Harvest bed 5", "Krakka Root", "ready now", Tone.Good),
            ],
            days[0].Jobs.Select(j => (j.Title, j.About, j.When.Words, j.When.Tone)));
        Assert.Equal(
            [("Harvest both flowerpots", "Tulip and Viola", "11 AM"), ("Harvest beds 1 and 2", "Curiel Root", "9 PM")],
            days[1].Jobs.Select(j => (j.Title, j.About, j.When.Words)));
        Assert.Equal(("Harvest beds 3, 4 and 8", "Wed 30 Dec"), (days[2].Jobs[0].Title, days[2].Jobs[0].When.Words));
    }

    [Fact]
    public void ABedSaysWhatComesNext()
    {
        var page = Page(Amberdome());
        Assert.Equal(
            [
                ("Tue", Tone.Plain),
                ("1h", Tone.Attention),
                ("Ready", Tone.Good),
                ("Empty", Tone.Plain),
                ("2h", Tone.Lost),
                ("Tue", Tone.Plain),
            ],
            new[] { 0, 2, 4, 6, 7, 8 }.Select(i => page.TileOf(page.Spots[i])).Select(n => (n.Words, n.Tone)));
        Assert.Equal(("Bed 8", "Pot 2"), (page.NameOf(page.Spots[7]), page.NameOf(page.Spots[9])));
    }

    [Theory]
    [InlineData(1, "about 10 PM")]
    [InlineData(24, "about tomorrow, 9 PM")]
    [InlineData(48, "about Wed 30 Dec, 9 PM")]
    [InlineData(72, "about Thu 31 Dec, 9 PM")]
    [InlineData(96, "about Fri 1 Jan, 9 PM")]
    [InlineData(120, "about Sat 2 Jan, 9 PM")]
    [InlineData(144, "about Sun 3 Jan, 9 PM")]
    [InlineData(168, "about Mon 4 Jan, 9 PM")]
    [InlineData(192, "about Tue 5 Jan, 9 PM")]
    [InlineData(240, "about Thu 7 Jan, 9 PM")]
    public void ABedThatIsOpenedSaysWhenItsReadyOnAnyDay(int left, string says)
    {
        // Saturday once read "about S2 Jan", as "Sat " has an "at " in it.
        var page = Page(Planted(PlanterKind.Deluxe, ThavnairianOnion, 240 - left, 0));
        Assert.Equal(says, page.FactsOf(page.Spots[0]).Single(f => f.Name == "Ready").Text.Words);
    }

    [Fact]
    public void ABedThatIsOpenedSaysWhatIsKnown()
    {
        var garden = Amberdome();
        var onion = garden.Planters[0].Beds[7];
        onion.Fertilize(Ago(100));
        onion.Fertilize(Ago(90));
        var page = Page(garden);
        Assert.Equal(
            [
                ("Water", "Wilting, dies at 9:50 PM"),
                ("Ready", "about Wed 30 Dec, 1 PM"),
                ("Last watered", "Sat 26 Dec, 9:50 PM"),
                ("Planted", "Sun 20 Dec, 2:20 PM"),
                ("Fertilised", "twice, 3 hours sooner"),
            ],
            page.FactsOf(page.Spots[7]).Select(f => (f.Name, f.Text.Words)));
        onion.See(BedLook.Wilting, Crops.Find(ThavnairianOnion), Ago(2));
        Assert.Equal(("Last seen", "today, 5:20 PM"), Page(garden) is var seen ? seen.FactsOf(seen.Spots[7]).Select(f => (f.Name, f.Text.Words)).Last() : default);
        Assert.Equal("2 of 10 days left", page.LeftOf(page.Spots[7]));

        // Whoever fertilises it sees it too.
        onion.Fertilize(Ago(1));
        Assert.Equal(("Last seen", "today, 6:20 PM"), Page(garden) is var fed ? fed.FactsOf(fed.Spots[7]).Select(f => (f.Name, f.Text.Words)).Last() : default);

        // Seen doing well long after it should have wilted, nobody can say when it was watered, or by whom.
        onion.See(BedLook.Empty, null, Ago(40));
        onion.See(BedLook.Well, Crops.Find(ThavnairianOnion), Ago(2));
        var others = Page(garden);
        Assert.Equal(("Last watered", "after yesterday, 4:17 PM"), others.FactsOf(others.Spots[7]).Select(f => (f.Name, f.Text.Words)).Single(f => f.Name == "Last watered"));
        Assert.Equal("not seen", others.LastWatered(others.Spots[7]));

        // One that should have died may have been watered by someone else, until the game shows that it's dead.
        onion.See(BedLook.Well, Crops.Find(ThavnairianOnion), Ago(60));
        var lost = Page(garden);
        Assert.Equal("Dead?", lost.TileOf(lost.Spots[7]).Words);
        onion.See(BedLook.Dead, null, Ago(1));
        Assert.Equal("Dead", Page(garden) is var dead ? dead.TileOf(dead.Spots[7]).Words : null);
        Assert.Equal("16 hours left", page.LeftOf(page.Spots[8]));

        // The game may show it an hour late, but a crop never needs more days than it takes.
        var fresh = Page(Planted(PlanterKind.Round, ThavnairianOnion, 0, 0));
        Assert.Equal("10 of 10 days left", fresh.LeftOf(fresh.Spots[0]));
        Assert.Equal(string.Empty, page.LeftOf(page.Spots[6]));
    }

    // "Also show time left until harvest on crops" (Renomaly, 2026-12-27).
    // Both were ripe seven minutes after the page had said "50m" and "1 PM" (DalamudQA, 2027-01-02): that was the latest they could be.
    [Theory]
    [InlineData(-5, false)]
    [InlineData(5, true)]
    [InlineData(55, true)]
    public void ACropThatHadItsTimeCanBeRipeAnyMinute(int minutes, bool any)
    {
        var garden = Planted(PlanterKind.Round, KrakkaRoot, 1, 1);
        var bed = garden.Planters[0].Beds[0];
        garden.Planters[0].Beds.ForEach(b => b.Water(b.ReadyAt!.Value.AddHours(-2)));
        var page = Page(garden, bed.ReadyAt!.Value.AddMinutes(minutes));
        var spot = page.Spots[0];
        var at = page.Clock.Ripe(spot.Reading.ReadyAt!.Value);
        Assert.Equal(BedState.Growing, spot.Reading.State);
        Assert.Equal(any, page.AnyMinute(spot.Reading));
        Assert.Equal(any, page.AtLatest(spot.Reading));
        Assert.Equal(any ? "Soon" : "2h", page.HarvestIn(spot));
        Assert.Equal(any ? "ready any minute" : "2 hours left", page.LeftOf(spot));
        Assert.Equal(any ? page.Clock.By(at) : page.Clock.About(at), page.FactsOf(spot).Single(f => f.Name == "Ready").Text.Words);
        Assert.Equal(any ? page.Clock.By(at) : page.Clock.Time(at), page.Days[0].Jobs.Single(j => j.Title.StartsWith("Harvest", StringComparison.Ordinal)).When.Words);
        Assert.Contains(any ? $"Ready {page.Clock.By(at)}" : $"Ready {page.Clock.When(at)}", page.Line.Text.Words, StringComparison.Ordinal);

        // Once the game shows it, it's simply ready.
        bed.See(BedLook.Ready, Crops.Find(KrakkaRoot), page.Clock.Now);
        var ripe = Page(garden, page.Clock.Now);
        Assert.False(ripe.AnyMinute(ripe.Spots[0].Reading));
        Assert.Null(ripe.HarvestIn(ripe.Spots[0]));
    }

    [Fact]
    public void ATileSaysHowLongUntilTheHarvest()
    {
        var page = Page(Amberdome());
        Assert.Equal(["1d 2h", "1d 2h", "1d 21h", "1d 21h", null, "5d 20h", null, "1d 21h", "16h", "16h"], page.Spots.Select(page.HarvestIn));

        // The bed's window says the same. The tile once said 10h beside 11 hours (DalamudQA, 2026-12-28).
        Assert.Equal("16 hours left", page.LeftOf(page.Spots[9]));

        // The bar under it is as full as the crop is far.
        Assert.All(page.Spots.Where(s => page.HarvestIn(s) is not null), s => Assert.InRange(s.Reading.Grown!.Value, 0.01f, 0.99f));

        // Nobody saw it planted, so it's ready by then at the latest.
        var garden = Planted(PlanterKind.Round, KrakkaRoot, 1, 1);
        var bed = garden.Planters[0].Beds[0];
        bed.Clear(Ago(1));
        bed.See(BedLook.Well, Crops.Find(ThavnairianOnion), Ago(0));
        Assert.StartsWith("~", Page(garden) is var seen ? seen.HarvestIn(seen.Spots[0]) : null, StringComparison.Ordinal);
        bed.See(BedLook.Dead, null, Now);
        Assert.Null(Page(garden) is var dead ? dead.HarvestIn(dead.Spots[0]) : string.Empty);
    }

    [Fact]
    public void BedsAreNamedByTheirPatch()
    {
        var page = Page(Planted(PlanterKind.Deluxe, KrakkaRoot, 1, 1, 3));
        BedSpot[] Of(int patch, params int[] beds) => [.. page.Spots.Where(s => s.Planter.Number == patch && beds.Contains(s.Bed.Number))];
        Assert.Equal("bed 5 of patch 1 and patch 3", page.Where([.. Of(1, 5), .. Of(3, 1, 2, 3, 4, 5, 6, 7, 8)]));
        Assert.Equal("beds 1, 2 and 4 to 6 of patch 2", page.Where(Of(2, 1, 2, 4, 5, 6)));

        var pots = Page(Amberdome());
        Assert.Equal("beds 3 to 8", pots.Where([.. pots.Spots.Skip(2).Take(6)]));
        Assert.Equal("all 8 beds and flowerpot 2", pots.Where([.. pots.Spots.Take(8), pots.Spots[9]]));
    }

    [Fact]
    public void AllGardensHaveARowForBedsThatDoTheSame()
    {
        Assert.Equal(
            [
                ("Thavnairian Onion", "Bed 8", "Dies at 9:50 PM", "Wed 30 Dec, 4 PM"),
                ("Thavnairian Onion", "Beds 3 and 4", "Wilts by 9:08 PM", "Wed 30 Dec, 4 PM"),
                ("Glazenut", "Bed 6", "Wilts by 9:08 PM", "Sun 3 Jan, 3 PM"),
                ("Krakka Root", "Bed 5", string.Empty, "Ready"),
                ("Tulip, Viola", "Both flowerpots", string.Empty, "Tomorrow, 11 AM"),
                ("Curiel Root", "Beds 1 and 2", string.Empty, "Tomorrow, 9 PM"),
            ],
            Page(Amberdome()).Rows.Select(r => (r.Crops, r.Where, r.Water.Words, r.Ready.Words)));
    }

    [Fact]
    public void TheHomesCardHasTheMostUrgentThing()
    {
        Assert.Equal((BedState.WaterSoon, "4 to water tonight"), Said(Amberdome()));
        Assert.Equal((BedState.Ready, "4 beds ready"), Said(Planted(PlanterKind.Round, KrakkaRoot, 80, 1)));
        Assert.Equal((BedState.Wilting, "4 to water tonight"), Said(Planted(PlanterKind.Round, KrakkaRoot, 40, 30)));
        Assert.Equal((BedState.Growing, "Water by tomorrow, 10 AM"), Said(Planted(PlanterKind.Oblong, ThavnairianOnion, 40, 9.5)));
        Assert.Equal((BedState.Growing, "Ready tomorrow, 11 AM"), Said(Planted(PlanterKind.Flowerpot, Tulip, 9.8, 9.8)));
        var fresh = new Garden();
        fresh.Planter(PlanterKind.Deluxe, 1);
        Assert.Equal((BedState.Unknown, "Garden not seen yet"), Said(fresh));
        Assert.True(Page(fresh).Learning);
        Assert.True(fresh.Planters[0].Beds[2].Notice(Crops.Find(KrakkaRoot), Now));
        Assert.Equal((BedState.Unknown, "Crops not looked at yet"), Said(fresh));
        Assert.Equal(("Krakka Root", "Not looked at"), (Page(fresh).CropOf(Page(fresh).Spots[2]), Page(fresh).TileOf(Page(fresh).Spots[2]).Words));
        fresh.Planters[0].Beds.ForEach(b => b.Clear(Now));
        Assert.Equal((BedState.Empty, "Nothing planted"), Said(fresh));

        static (BedState State, string Words) Said(Garden garden) => Page(garden).Line is var (state, text) ? (state, text.Words) : default;
    }

    [Fact]
    public void TheHeaderCountsEveryGarden()
    {
        GardenPage[] two = [Page(Amberdome()), Page(Planted(PlanterKind.Round, KrakkaRoot, 80, 1))];
        Assert.Equal(("Due now: 4 to water, 5 to harvest", "4 to water, 5 to harvest"), Words(two));
        Assert.Equal("Nothing due now, 4 crops growing", Words([Page(Planted(PlanterKind.Round, KrakkaRoot, 1, 1))]).Line);

        // Nobody knows yet whether something grows in a new garden.
        var fresh = new Garden();
        fresh.Planter(PlanterKind.Deluxe, 1);
        Assert.Equal(("Not seen yet", "Not seen yet"), Words([Page(fresh)]));
        fresh.Planters[0].Beds[2].Notice(Crops.Find(KrakkaRoot), Now);
        Assert.Equal(("Crops not looked at yet", "Not looked at"), Words([Page(fresh)]));
        fresh.Planters[0].Beds.ForEach(b => b.Clear(Now));
        Assert.Equal("Nothing planted", Words([Page(fresh)]).Line);

        (string Line, string Short) Words(GardenPage[] pages) => GardenPage.Heading(pages) is var words ? (words.Line, words.Short) : default;
    }

    // Half past in Adelaide: the hours there are full when UTC's aren't.
    [Fact]
    public void TimesAreFullHoursWhereThePlayerIs()
    {
        var clock = new GardenClock(new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero), TimeZoneInfo.CreateCustomTimeZone("half", TimeSpan.FromMinutes(630), "half", "half"));
        var at = new DateTimeOffset(2026, 12, 29, 1, 10, 0, TimeSpan.Zero);
        Assert.Equal(("tomorrow, 12 PM", "tomorrow, 11 AM"), (clock.When(clock.Ripe(at)), clock.When(clock.Due(at))));
        Assert.Equal("tonight", clock.Today);
    }
}
