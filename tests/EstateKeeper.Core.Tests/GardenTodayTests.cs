using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Gardening's Today page: the beds as they lie, the week, the round through all gardens, and what was done (mock-ups approved by Renomaly, 2026-12-25).</summary>
public class GardenTodayTests
{
    // Krakka Root grows for 3 days and wilts after 24 hours, as the onion does, which grows for 10 days.
    private const int KrakkaRoot = 49, ThavnairianOnion = 50, Tulip = 86;

    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(11), "test", "test");
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 19, 20, 0, TimeSpan.FromHours(11));
    private static readonly GardenClock Clock = new(Now, Zone);
    private static readonly TendChoices All = new(Water: true, Harvest: true, Plant: true, Fertilize: false);

    private static string NameOf(Crop crop) => crop.Id switch
    {
        KrakkaRoot => "Krakka Root",
        ThavnairianOnion => "Thavnairian Onion",
        _ => $"Crop {crop.Id}",
    };

    private static HomeGarden Home(string name, PlanterKind kind = PlanterKind.Oblong)
    {
        var garden = new Garden();
        garden.Planter(kind, 1);
        return new(new Estate { Nickname = name, World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9, Garden = garden }, new(garden, Now, Zone, NameOf));
    }

    private static List<Bed> Beds(HomeGarden home) => home.Page.Garden.Planters[0].Beds;

    private static void Grow(IEnumerable<Bed> beds, int crop, double planted, double watered)
    {
        foreach (var bed in beds)
        {
            bed.Plant(Crops.Find(crop)!, Soils.Potting, Now.AddHours(-planted));
            bed.Water(Now.AddHours(-watered));
        }
    }

    // The page reads its beds when it's made.
    private static HomeGarden Read(HomeGarden home, DateTimeOffset? now = null) => home with { Page = new(home.Home.Garden!, now ?? Now, Zone, NameOf) };

    [Fact]
    public void ADayHasAShortNameAndAFullOne()
    {
        Assert.Equal(["Tonight", "Tue 29", "Wed 30", "Thu 31", "Fri 1 Jan"], Enumerable.Range(0, 5).Select(Clock.Day));
        Assert.Equal("Friday 1 January", Clock.FullDay(4));
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.FromHours(11)), Clock.Start(1));
        Assert.Equal("Today", new GardenClock(Now.AddHours(-8), Zone).Day(0));
    }

    [Fact]
    public void ATileOnlyCountsDownWhenTheBedNeedsThePlayer()
    {
        var home = Home("Amberdome", PlanterKind.Deluxe);
        var beds = Beds(home);
        Grow([beds[0]], ThavnairianOnion, 100, 20.5);
        Grow([beds[1]], ThavnairianOnion, 100, 2);
        Grow([beds[2]], ThavnairianOnion, 100, 45);
        Grow([beds[3]], KrakkaRoot, 80, 20);
        beds[4].Clear(Now);
        home = Read(home);
        Assert.Equal(
            [("4h", Tone.Attention), ("Tue", Tone.Plain), ("3h", Tone.Lost), ("Ready", Tone.Good), ("Empty", Tone.Plain), ("Not seen", Tone.Plain)],
            home.Page.Spots.Take(6).Select(s => home.Page.TileOf(s)).Select(t => (t.Words, t.Tone)));
        var (first, then) = home.Page.MiddleOf(home.Page.Garden.Planters[0]);
        Assert.Equal(("2 to water", Tone.Lost, "1 ready, 1 empty"), (first.Words, first.Tone, then));
        Assert.Equal(("Last updated just now", "Updated just now", "Just now"), home.Page.Updated);
        Assert.Equal(("Last updated yesterday", "Updated yesterday", "Yesterday"), Read(home, Now.AddHours(20)).Page.Updated);
    }

    [Fact]
    public void AGardenCanBeLeftOutOfOneDaysRound()
    {
        var garden = Home("Kai's apartment").Page.Garden;
        Assert.False(garden.SkippedToday(Clock));
        garden.SkippedAt = Now;
        Assert.True(garden.SkippedToday(Clock));
        Assert.True(garden.SkippedToday(new(Now.AddHours(4), Zone)));

        // After midnight where the player is, the round has it again, and nothing else about it has changed.
        Assert.False(garden.SkippedToday(new(Now.AddHours(5), Zone)));
        Assert.False(garden.NotInRounds);
    }

    [Fact]
    public void AWeekGoesOnFromEachVisitMadeInTime()
    {
        var home = Home("Amberdome");
        Grow(Beds(home), KrakkaRoot, 40, 20);
        (home.Page.Garden.FreeBedsGet, home.Page.Garden.FreeBedsSoil) = (KrakkaRoot, Soils.Potting);
        var week = GardenWeek.Of([Read(home)], Clock, All);

        // Six watered tonight and again tomorrow night; ripe on Wednesday at 3 AM, when new ones go in.
        Assert.Equal(["Tonight", "Tue 29", "Wed 30", "Thu 31", "Fri 1 Jan", "Sat 2", "Sun 3"], week.Select(d => d.Name));
        Assert.Equal([6, 6, 0, 6, 6, 0, 6], week.Select(d => d.Water));
        Assert.Equal([0, 0, 6, 0, 0, 6, 0], week.Select(d => d.Harvest));
        Assert.Equal("Harvest 6, plant 6", Assert.Single(week[2].Visits).Jobs);
        Assert.True(week[0].Visits[0].By);
        Assert.Equal(Now.AddHours(4), week[0].Visits[0].At);

        // Those watered a moment ago aren't watered along with the rest.
        Grow(Beds(home), KrakkaRoot, 40, 23.5);
        Grow(Beds(home).Take(2), KrakkaRoot, 40, 0.1);
        Assert.Equal(4, GardenWeek.Of([Read(home)], Clock, All)[0].Water);
        Grow(Beds(home), KrakkaRoot, 40, 20);

        // Chosen for the free beds of that time alone, nothing goes in after the harvest.
        home.Page.Garden.FreeBedsOnce = Now;
        Assert.Equal([6, 6, 0, 0, 0, 0, 0], GardenWeek.Of([Read(home)], Clock, All).Select(d => d.Water));
    }

    // The visit's time is the one that the garden's own page tells, unless that's only on the next day.
    [Fact]
    public void AVisitSaysTheSameTimeAsTheGarden()
    {
        var home = Home("Amberdome");
        Grow(Beds(home), ThavnairianOnion, 40, 21.5);
        home = Read(home);
        var visit = GardenWeek.Of([home], Clock, All)[0].Visits[0];
        Assert.Equal((true, Now.AddHours(2.5) + Bed.GameUpdate), (visit.By, visit.At));
        Assert.Equal($"Wilts by {Clock.Time(visit.At)}", home.Page.Rows[0].Water.Words);
    }

    [Fact]
    public void APlansNextStepStartsOnItsDay()
    {
        var home = Home("Amberdome");
        Grow(Beds(home), KrakkaRoot, 40, 20);
        var onion = Crops.Find(ThavnairianOnion)!;
        PlannedPatch step = new(home.Home.Id, 1, Now.AddDays(2), 3, b => b <= 4 ? onion : null, _ => Soils.Potting);
        var week = GardenWeek.Of([Read(home)], Clock, All, [step]);
        Assert.Equal([0, 0, 3, 0, 0, 0, 0], week.Select(d => d.Step));
        Assert.Equal("Harvest 6, plant step 3", week[2].Visits[0].Jobs);
        Assert.Equal(4, week[2].Visits[0].Plants.Count);
        Assert.Equal(4, week[3].Water);
    }

    [Fact]
    public void AfterTheRoundComeTheNextVisits()
    {
        var (tonight, later) = (Home("Amberdome"), Home("Frostlantern"));
        Grow(Beds(tonight), ThavnairianOnion, 40, 22);
        Grow(Beds(later), ThavnairianOnion, 40, 19.5);
        HomeGarden[] all = [Read(tonight), Read(later)];
        var week = GardenWeek.Of(all, Clock, All);
        var round = GardenRound.Stops([all[0]], ByHand);

        // Frostlantern isn't in the round, so its visit later tonight is the first one after it.
        Assert.Equal(["Frostlantern", "Amberdome", "Frostlantern"], GardenWeek.After(week, round, 3).Select(v => v.Home.Nickname));
    }

    [Fact]
    public void TheRoundGoesToTheMostUrgentGardenFirst()
    {
        var (soon, dying, ripe, fine) = (Home("Soon"), Home("Dying"), Home("Ripe"), Home("Fine"));
        Grow(Beds(soon), ThavnairianOnion, 40, 23);
        Grow(Beds(dying), ThavnairianOnion, 40, 46);
        Grow(Beds(ripe), KrakkaRoot, 80, 2);
        Grow(Beds(fine), KrakkaRoot, 20, 2);
        HomeGarden[] all = [.. new[] { fine, ripe, soon, dying }.Select(h => Read(h))];
        var stops = GardenRound.Stops(all, ByHand);
        Assert.Equal(
            [("Dying", "Water 6", "dies in 2h", Tone.Lost), ("Soon", "Water 6", "wilts in 2h", Tone.Attention), ("Ripe", "Harvest 6", "ready", Tone.Good)],
            stops.Select(s => (s.Home.Nickname, s.Jobs, s.When.Words, s.When.Tone)));
        Assert.Equal(("Tonight's round", "Tonight's tasks"), (GardenRound.Title(Clock), GardenRound.Title(Clock, byHand: true)));

        // With automatic gardening it's what that does: planting too, and nothing for a garden it leaves alone.
        (all[1].Page.Garden.FreeBedsGet, all[1].Page.Garden.FreeBedsSoil) = (KrakkaRoot, Soils.Potting);
        var tended = GardenRound.Stops(all, home =>
        {
            var steps = TendPlan.For(home.Garden!, false, All, 0, Now, new(Crops.Find(KrakkaRoot)!, Soils.Potting, 9, 9));
            return home.Nickname != "Soon" && TendPlan.Due(steps, Now) ? steps : [];
        });
        Assert.Equal(["Water 6", "Harvest 6, plant 6"], tended.Select(s => s.Jobs));
        Assert.Equal(string.Empty, GardenRound.Promise(0, 0, 0));
    }

    // What there is to do when the player does it all, with nothing to plant.
    private static IReadOnlyList<TendStep> ByHand(Estate home) =>
        TendPlan.For(home.Garden!, false, TendChoices.ByHand, 0, Now) is var steps && TendPlan.Due(steps, Now) ? steps : [];

    [Fact]
    public void TheBedsAndHarvestsSayWhatWasDoneToday()
    {
        var garden = Home("Amberdome");
        var home = garden.Home;
        Grow(Beds(garden), ThavnairianOnion, 40, 23);
        HarvestLog log = new();
        Assert.False(GardenDone.Of(home, Clock, log).Any);

        // Two are watered, one is harvested and planted again, and the rest wait.
        var beds = Beds(garden);
        beds[0].Water(Now);
        beds[1].Water(Now);
        log.Add(home.Id, home.Garden!.Planters[0], beds[2], 3, 0, Now);
        beds[2].Clear(Now);
        beds[2].Plant(Crops.Find(KrakkaRoot)!, Soils.Potting, Now);
        var done = GardenDone.Of(home, Clock, log);
        Assert.Equal((2, 1, 1, "Watered 2, harvested 1, planted 1"), (done.Water, done.Harvest, done.Plant, done.Words));

        // Tomorrow it's all to do again, and another home's harvest is none of it.
        Assert.False(GardenDone.Of(home, new GardenClock(Now.AddDays(1), TimeZoneInfo.Utc), log).Any);
        Assert.Equal(string.Empty, GardenDone.Of(Home("Frostlantern").Home, Clock, log).Words);
    }

    [Fact]
    public void ARoundGoesFromGardenToGarden()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var tour = new GardenTour([first, second]);
        var fine = Home("Amberdome");
        Grow(Beds(fine), ThavnairianOnion, 40, 0);
        var page = Read(fine).Page;
        Assert.Equal((TourPhase.Travels, first, second, 1), (tour.Phase, tour.Now, tour.Next, tour.Stop));
        tour.Began();
        tour.Ended(TendEnd.Done, page, rest: null, Now);
        Assert.Equal((TourPhase.GoesOn, Now + GardenTour.Rests), (tour.Phase, tour.GoesOnAt));
        Assert.Equal(second, tour.GoOn());
        Assert.Equal((TourPhase.Travels, null, 2), (tour.Phase, tour.Next, tour.Stop));

        // What's left is inside the house, where the player goes in; then it's over.
        tour.Began();
        tour.Ended(TendEnd.Done, page, rest: TourPhase.Inside, Now);
        Assert.Equal(TourPhase.Inside, tour.Phase);
        tour.Done(Now);
        Assert.Equal((TourPhase.Over, null), (tour.Phase, tour.Now));
        Assert.Null(tour.Again());
    }

    [Fact]
    public void ARoundShopsBeforeTheFirstGarden()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        GardenTour tour = new([first, second]);
        Assert.Null(tour.Shopped(_ => true));
        tour.ShopFirst();
        Assert.Equal((TourPhase.Shops, null, first, 0, false), (tour.Phase, tour.Now, tour.Next, tour.Behind, tour.ComesBack));

        // The gardens still ahead are visited whatever the trip brought: there's water to give as well.
        Assert.Equal(first, tour.Shopped(_ => false));
        Assert.Equal((TourPhase.Travels, first, second), (tour.Phase, tour.Now, tour.Next));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARoundShopsAfterTheLastHarvestAndComesBackOnlyToPlant(bool brought)
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        GardenTour tour = new([first, second]);
        tour.Done(Now, shops: true);
        Assert.Equal(second, tour.GoOn());

        // After the last garden it looks at once whether there's something to buy for the beds that are free now.
        tour.Began();
        tour.Done(Now, shops: true);
        Assert.Equal((TourPhase.GoesOn, Now, null), (tour.Phase, tour.GoesOnAt, tour.Next));
        tour.ShopThen([first, second]);
        Assert.Equal((TourPhase.Shops, null, first, 2, true), (tour.Phase, tour.Now, tour.Next, tour.Behind, tour.ComesBack));

        // It goes back only where there's something to plant, and doesn't shop a second time.
        Assert.Equal(brought ? second : null, tour.Shopped(h => brought && h == second));
        if (brought)
        {
            Assert.Equal((TourPhase.Travels, null), (tour.Phase, tour.Next));
            tour.Began();
            tour.Done(Now, shops: true);
        }

        Assert.Equal((TourPhase.Over, null), (tour.Phase, tour.Now));
    }

    [Fact]
    public void ARoundSaysWhatItPlantsOnceItHasTheSupplies()
    {
        var garden = Home("Amberdome");
        Grow(Beds(garden), ThavnairianOnion, 40, 23);
        var stops = GardenRound.Stops([Read(garden)], ByHand, _ => (6, false));
        Assert.Equal("Water 6, plant 6 after shopping", stops.Single().Jobs);
        Assert.Equal("Water 6, plant 6 after gathering", GardenRound.Stops([Read(garden)], ByHand, _ => (6, true)).Single().Jobs);
        Assert.Equal("Water 6", GardenRound.Stops([Read(garden)], ByHand).Single().Jobs);

        // One where nothing else is to do is visited only for that, and says it when something else is planted there already.
        Assert.Equal("Plant 6 after shopping", GardenRound.Say(Read(garden).Page, [], 6));
        var planter = garden.Home.Garden!.Planters[0];
        TendStep plants = new(planter, planter.Beds[0], TendJob.Plant, Crops.Find(KrakkaRoot)) { Soil = Soils.Potting };
        Assert.Equal("Plant 1, plant 6 more after shopping", GardenRound.Say(Read(garden).Page, [plants], 6));
    }

    [Fact]
    public void ARoundGathersBeforeItPlants()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        GardenTour tour = new([first, second]);
        tour.GatherFirst();
        Assert.Equal((TourPhase.Gathers, true, null, first), (tour.Phase, tour.Supplies, tour.Now, tour.Next));

        // The rest is bought after that, and it only goes where there's something to plant then.
        tour.ShopFirst();
        Assert.Equal((TourPhase.Shops, true), (tour.Phase, tour.Supplies));
        Assert.Equal(second, tour.Shopped(h => h == second));
        Assert.Equal((TourPhase.Travels, second, null, false), (tour.Phase, tour.Now, tour.Next, tour.Supplies));

        // Nothing came in, so there's nothing to go for.
        GardenTour none = new([first, second]);
        none.GatherFirst();
        Assert.Null(none.Shopped(_ => false));
        Assert.Equal(TourPhase.Over, none.Phase);
    }

    [Fact]
    public void ARoundGathersAfterTheLastHarvestAndComesBack()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var page = Read(Home("Amberdome")).Page;
        GardenTour tour = new([first, second]);
        foreach (var _ in tour.Homes.ToList())
        {
            tour.Began();
            tour.Ended(TendEnd.Done, page, rest: null, Now, shops: true);
            if (tour.Next is not null)
            {
                tour.GoOn();
            }
        }

        tour.GatherThen([first]);
        Assert.Equal((TourPhase.Gathers, true, null, first), (tour.Phase, tour.ComesBack, tour.Now, tour.Next));
        Assert.Equal(first, tour.Shopped(_ => true));
        Assert.Equal((TourPhase.Travels, first, 3), (tour.Phase, tour.Now, tour.Stop));
    }

    [Fact]
    public void ARoundThatBeginsInTheHouseGoesOnInTheYard()
    {
        var home = Home("Amberdome");
        Grow(Beds(home), ThavnairianOnion, 60, 46);
        var page = Read(home).Page;
        var tour = new GardenTour([home.Home.Id, Guid.NewGuid()]);
        tour.Began();

        // The crops out there are dying, and that's why it goes there and doesn't wait for a choice.
        tour.Ended(TendEnd.Done, page, rest: TourPhase.Outside, Now);
        Assert.Equal((TourPhase.Outside, home.Home.Id), (tour.Phase, tour.Now));
        tour.Began();
        Beds(home).ToList().ForEach(b => b.Water(Now));

        // The player isn't sent back and forth between the two.
        tour.Ended(TendEnd.Done, Read(home).Page, rest: TourPhase.Inside, Now);
        Assert.Equal(TourPhase.GoesOn, tour.Phase);
        tour.GoOn();
        tour.Ended(TendEnd.Done, Read(home).Page, rest: TourPhase.Inside, Now);
        Assert.Equal(TourPhase.Inside, tour.Phase);
    }

    [Fact]
    public void ACropAboutToDieHoldsTheRound()
    {
        var home = Home("Amberdome");
        Grow(Beds(home), ThavnairianOnion, 60, 46);
        var page = Read(home).Page;
        var tour = new GardenTour([home.Home.Id, Guid.NewGuid()]);
        tour.Began();
        tour.Ended(TendEnd.Done, page, rest: null, Now);
        Assert.Equal(TourPhase.Holds, tour.Phase);
        Assert.Equal(home.Home.Id, tour.Again());

        // The player took over: the round is theirs to start again.
        tour.Ended(TendEnd.Moved, page, rest: null, Now);
        Assert.Equal(TourPhase.Over, tour.Phase);
    }

    [Fact]
    public void TheGardenButtonTellsTheMostSevereThing()
    {
        var (dying, thirsty, ripe) = (Home("Amberdome"), Home("Frostlantern"), Home("Hanami House"));
        Grow(Beds(dying).Take(2), ThavnairianOnion, 60, 46);
        Grow(Beds(thirsty).Take(3), ThavnairianOnion, 40, 22);
        Grow(Beds(ripe), KrakkaRoot, 900, 1);
        GardenPage[] pages = [Read(ripe).Page, Read(thirsty).Page, Read(dying).Page];
        Assert.Equal(new GardenBadge("2h", Tone.Lost), GardenBadge.Of(pages, Now));
        Assert.Equal(new GardenBadge("3", Tone.Attention), GardenBadge.Of(pages[..2], Now));
        Assert.Equal(new GardenBadge($"{Beds(ripe).Count()}", Tone.Good), GardenBadge.Of(pages[..1], Now));
        Assert.Null(GardenBadge.Of([], Now));

        Assert.Equal("Here first, then Frostlantern", GardenRound.HereFirst(["Frostlantern"])[0]);
        Assert.Equal("Here first, then Hanami House and Frostlantern", GardenRound.HereFirst(["Hanami House", "Frostlantern"])[0]);
        Assert.Equal(["Here first, then Hanami House and 2 more", "Here first, then 3 more"], GardenRound.HereFirst(["Hanami House", "Frostlantern", "Kai's apartment"]));
        Assert.Empty(GardenRound.HereFirst([]));
    }

    [Fact]
    public void TheReportSaysWhatNeedsThePlayerFirst()
    {
        var home = Home("Amberdome");
        Grow(Beds(home).Take(5), ThavnairianOnion, 60, 46);
        Grow(Beds(home).Skip(5), ThavnairianOnion, 60, 0.5);
        var run = new TendRun(new Gardener(bed => bed.Number == 3), TendPlan.For(home.Home.Garden!, false, All, 0, Now));
        var now = Now;
        while (run.End == TendEnd.None && now < Now.AddMinutes(9))
        {
            now = now.AddSeconds(1);
            run.Tick(now);
            foreach (var done in run.Items.Where(i => i.Stand == TendStand.Done))
            {
                done.Step.Bed.Water(now);
            }
        }

        TendReport Report(TendRun of) => new(of, Read(home, now).Page, i => $"item {i}");
        var report = Report(run);
        Assert.Equal((TendFate.NeedsYou, "Garden needs attention"), (report.Fate, report.Title));
        Assert.Equal(("Bed 3 dies in 1h", Tone.Lost), (report.Rows[0].Title, report.Rows[0].Tone));
        Assert.Contains(report.Rows, r => r is { Title: "Watered beds 1, 2, 4 and 5", Tone: Tone.Good });
        Assert.StartsWith("Amberdome, 7:", report.About("Amberdome", null), StringComparison.Ordinal);

        var tour = new GardenTour([home.Home.Id, Guid.NewGuid()]);
        Assert.EndsWith(", stop 1 of 2", report.About("Amberdome", tour), StringComparison.Ordinal);
        tour.Ended(TendEnd.Done, Read(home, now).Page, rest: null, now);
        Assert.EndsWith(", the round waits here", report.About("Amberdome", tour), StringComparison.Ordinal);

        // Watered by hand since, it's only partly what the player asked for.
        Beds(home)[2].Water(now);
        Assert.Equal((TendFate.Partly, "Garden partially tended"), (Report(run).Fate, Report(run).Title));
    }

    [Fact]
    public void GardensStandWhereTheirBedsFit()
    {
        // Three beds across, three, and two: beside each other in a wide window, the last under the second in a smaller one.
        (int, float)[] gardens = [(3, 200), (3, 300), (2, 150)];
        var wide = GardenLayout.Of(gardens, 900, 30, 60, 96);
        Assert.Equal([0f, 0f, 0f], wide.At.Select(a => a.Y));
        Assert.True(wide.Width <= 900);
        var small = GardenLayout.Of(gardens, 600, 30, 80, 96);
        Assert.Equal([0f, 0f, 200 + GardenLayout.Under], small.At.Select(a => a.Y));
        Assert.Equal(0, small.At[2].X);

        // Too narrow for a patch: under each other, as wide as there's room.
        var narrow = GardenLayout.Of(gardens, 200, 30, 80, 96);
        Assert.Equal([0f, 200 + GardenLayout.Under, 500 + (2 * GardenLayout.Under)], narrow.At.Select(a => a.Y));
        Assert.All(narrow.At, a => Assert.Equal(200, a.Width));

        // Four homes, with two small ones in the middle: those stand under each other, and all have room beside each other.
        var four = GardenLayout.Of([(3, 370), (2, 220), (2, 140), (3, 310)], 737, 30, 78, 132);
        Assert.Equal((0f, four.At[1].X, 220 + GardenLayout.Under, 0f), (four.At[1].Y, four.At[2].X, four.At[2].Y, four.At[3].Y));
        Assert.Equal((80, 380), (four.Bed, four.Height));
        Assert.True(four.At[3].X > four.At[2].X);
    }

    [Fact]
    public void ACropForTheFreeBedsOfTodayGoesInOnce()
    {
        var home = Home("Amberdome");
        var garden = home.Page.Garden;
        Beds(home).ForEach(b => b.Clear(Now.AddHours(-1)));
        (garden.FreeBedsGet, garden.FreeBedsSoil, garden.FreeBedsOnce) = (KrakkaRoot, Soils.Potting, Now);
        Grow([Beds(home)[0]], KrakkaRoot, 80, 20);
        var krakka = new Planting(Crops.Find(KrakkaRoot)!, Soils.Potting, 9, 9);
        Assert.Equal(5, TendPlan.For(garden, false, All, 0, Now, krakka).Count(s => s.Job == TendJob.Plant));
        Assert.False(garden.Fills(Beds(home)[0]));

        // Harvested later, it stays empty until the player chooses again.
        Beds(home)[0].Clear(Now.AddDays(3));
        Assert.False(garden.Fills(Beds(home)[0]));
        garden.FreeBedsOnce = null;
        Assert.All(Beds(home), b => Assert.True(garden.Fills(b)));
    }

    [Fact]
    public void TheRulesHaveTheNamesOfTheMockUp() =>
        Assert.Equal(["Everything", "Water only", "Water and fertilise", "Harvest only", "Exclude from automation"], TendRules.All.Select(TendRules.NameOf));

    [Fact]
    public void AGardenWithoutRemindersStaysQuiet()
    {
        var home = Home("Amberdome");
        Grow(Beds(home), ThavnairianOnion, 40, 24);
        GardenReminderChoices usual = new(true, false, true, HarvestReminder.EachCrop, false, true);
        var due = Assert.Single(GardenReminders.Due(Read(home), Now.AddHours(-24), Now, usual));
        home.Page.Garden.NoReminders = true;
        Assert.Empty(GardenReminders.Due(Read(home), Now.AddHours(-24), Now, usual));
        Assert.Null(GardenReminders.Again(Read(home), due));
    }

    // Answers every step at once, and leaves alone what it's told to.
    private sealed class Gardener(Func<Bed, bool> refuses) : IGardenHands
    {
        private Bed? at;

        public TendEnd Hindered => TendEnd.None;

        public void Begin(TendStep step) => at = step.Bed;

        public TendReply Work() => refuses(at!) ? TendReply.NotAsExpected : TendReply.Done;

        public void LetGo() => at = null;
    }
}
