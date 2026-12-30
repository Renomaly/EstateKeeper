using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A plan in use: what Tend the garden plants for it, what becomes of it after each harvest, and what it says.</summary>
public partial class CrossUseTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Apricot = 37, Onion = 50, Glazenut = 42;

    private static readonly DateTimeOffset Start = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Sydney", TimeSpan.FromHours(11), "Sydney", "Sydney");
    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru), (Apricot, Mimett, Kukuru)]);
    private static readonly CropNames Names = new(Name, c => $"{Name(c)}s", c => $"{Name(c)} Seeds");

    private readonly Estate amberdome = Home("Amberdome", PlanterKind.Deluxe), frostlantern = Home("Frostlantern", PlanterKind.Oblong), hanami = Home("Hanami House", PlanterKind.Deluxe);
    private readonly Dictionary<uint, int> bags = [];
    private readonly HarvestLog log = new();
    private readonly List<CrossUse> uses = [];
    private DateTimeOffset now = Start;

    private Estate[] Homes => [amberdome, frostlantern, hanami];

    private CrossUse Use => uses[0];

    private static string Name(Crop crop) => crop.Id switch { Krakka => "Krakka Root", Cabbage => "Midland Cabbage", Mimett => "Mimett Gourd", Kukuru => "Royal Kukuru", Onion => "Thavnairian Onion", Glazenut => "Glazenut", _ => $"Crop {crop.Id}" };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static Estate Home(string name, PlanterKind kind)
    {
        var home = new Estate { Id = Guid.NewGuid(), Kind = EstateKind.PersonalHouse, Nickname = name, World = "Gilgamesh", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9, Garden = new() };
        home.Garden.Planter(kind, 1).Beds.ForEach(b => b.Clear(Start.AddDays(-1)));
        return home;
    }

    // Onions in two gardens, as in the mock-up. All seeds that can be bought are in the bags. The strategy is the player's
    // own, so nothing but the harvests changes what comes next.
    private CrossUse Begin(int wanted = 10, bool crops = false, bool custom = true)
    {
        CrossUse use = new()
        {
            Target = Onion,
            Wanted = wanted,
            Crops = crops,
            StartedAt = now,
            Strategy = CrossStrategy.Of(new Dictionary<int, CrossPair> { [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[0], [Onion] = Table.For(Onion)[0] }),
            Limits = new() { Gil = 1_000_000, Each = 9_999, Homes = [amberdome.Id, frostlantern.Id], DoneBy = now.AddDays(400) },
        };
        use.Strategy.Custom = custom;
        uses.Add(use);
        foreach (var item in new[] { Seed(Krakka), Seed(Cabbage), Seed(Apple), Seed(Fig), Soils.Best.Item, Soils.Potting })
        {
            bags[item] = 200;
        }

        Course().Renew([], Offer, Table);
        return use;
    }

    private int Held(uint item) => bags.GetValueOrDefault(item);

    private SeedOffer Offer(uint item) => new(Held(item), item == Seed(Apricot) ? 9 : 100, true);

    private CrossCourse Course() => new(uses, Homes, Held, log, now);

    private CrossProgress At() => new(Use, Homes, now);

    private CrossShares Shares() => new(uses, Homes, Held, now, log);

    // Plants what there is to plant in a garden. Returns how many beds of what.
    private string Plant(Estate home)
    {
        var steps = Shares().In(home, false).Steps;
        foreach (var step in steps)
        {
            now = now.AddSeconds(5);
            Do(step);
            Shares().Observe(log);
        }

        Course().Renew([], Offer, Table);
        return Say(steps);
    }

    private void Do(TendStep step)
    {
        if (step.Job == TendJob.Remove)
        {
            Assert.NotEqual(BedLook.Empty, step.Bed.Look);
            step.Bed.Clear(now);
            return;
        }

        Assert.Equal(BedLook.Empty, step.Bed.Look);
        bags[step.Crop!.Seed]--;
        bags[step.Soil]--;
        step.Planter.Plant(step.Bed.Number, step.Crop, step.Soil, now);
    }

    // Harvests what's ripe and doesn't stay in a garden, and so many seeds of a crop come out of its first beds that crossed.
    private void Harvest(Estate home, int seed, int count)
    {
        var planter = home.Garden!.Planters[0];
        Shares().Mark();
        foreach (var bed in planter.Beds.Where(b => b.Look != BedLook.Empty && !b.Stays))
        {
            now = now.AddSeconds(5);
            var gives = bed is { Beside: not 0 } && bed.Soil != Soils.Potting && count-- > 0 ? seed : 0;
            log.Add(home.Id, planter, bed, 1, gives, now);
            bags[Seed(seed)] = Held(Seed(seed)) + (gives == 0 ? 0 : 1);
            bed.Clear(now);
        }

        var (_, harvested) = Shares().Observe(log);
        Assert.Single(harvested);
        Course().Renew(harvested, Offer, Table);
    }

    private static string Say(IReadOnlyList<TendStep> steps) => steps.Count == 0 ? "nothing" : $"{steps.Count} beds of {string.Join(" and ", steps.Select(s => Name(s.Crop!)).Distinct())}";

    [Fact]
    public void EachHarvestDecidesWhatComesNext()
    {
        var use = Begin();
        Assert.Equal([(1, amberdome.Id, Mimett), (1, frostlantern.Id, Kukuru)], At().Sowings.Take(2).Select(p => (p.Step, p.Home, p.Gives)));

        // By turns, with a plain soil for the first bed: it has no neighbour yet.
        var first = Shares().In(amberdome, false).Steps;
        Assert.Equal("9 49 9 49 9 49 9 49", string.Join(" ", first.Select(s => s.Crop!.Id)));
        Assert.Equal([Soils.Potting, Soils.Best.Item], first.Take(2).Select(s => s.Soil));
        Assert.Equal("8 beds of Midland Cabbage and Krakka Root", Plant(amberdome));
        Assert.Equal("6 beds of Crop 17 and Crop 65", Plant(frostlantern));
        Assert.Equal((1, null), (At().Step, At().Next));
        Assert.Equal("nothing", Plant(amberdome));

        // Only one gourd seed came out: too few for the onions, so the same patch grows more of them.
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 1);
        Assert.Equal((1, 7, 7), (At().Sowings[0].Got, At().Sowings[0].UpTo, use.Plantings.Where(p => p.HarvestedAt is not null).Sum(p => p.Tried)));
        Assert.Equal("8 beds of Midland Cabbage and Krakka Root", Plant(amberdome));
        Harvest(frostlantern, Kukuru, 5);
        Assert.Equal("Mimett Gourd", Name(Crops.Find(At().Next!.Gives)!));
        Assert.Equal("6 beds of Midland Cabbage and Krakka Root", Plant(frostlantern));
        Assert.Equal(2, At().Step);

        // With enough of both the onions follow.
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 4);
        Assert.Equal("8 beds of Royal Kukuru and Mimett Gourd", Plant(amberdome));
        Assert.Equal(3, At().Step);
    }

    [Fact]
    public void APlanIsDoneWhenThePlayerHasWhatTheyWanted()
    {
        var use = Begin(wanted: 2);
        (bags[Seed(Mimett)], bags[Seed(Kukuru)]) = (4, 4);
        Course().Renew([], Offer, Table);
        Assert.Equal("8 beds of Royal Kukuru and Mimett Gourd", Plant(amberdome));
        now = now.AddDays(7);
        Harvest(amberdome, Onion, 3);
        Assert.True(At().Done);
        Assert.All(use.Plantings, p => Assert.NotNull(p.PlantedAt));
        Assert.Empty(Shares().In(amberdome, false).Patches);

        // The seeds aren't kept any more, and using them up doesn't bring the plan back.
        Assert.Equal(3, Shares().Free(Seed(Onion)));
        bags[Seed(Onion)] = 0;
        Course().Renew([], Offer, Table);
        Assert.True(At().Done);
        Assert.Equal("Completed 9 Jan", CrossPage.Now(use, At(), new(now, Zone)));
    }

    [Fact]
    public void APlanThatsDoneKeepsNoBedsThoughItsLastCropsStillGrow()
    {
        var use = Begin(wanted: 2);
        var patch = amberdome.Garden!.Planters[0];
        (bags[Seed(Mimett)], bags[Seed(Kukuru)]) = (4, 4);
        Course().Renew([], Offer, Table);
        Plant(amberdome);
        Assert.Equal(use, Shares().Keeps(amberdome.Id, patch));
        Assert.Contains(patch.Place, Shares().In(amberdome, false).Patches);

        // Half of the patch gave all the seeds that were wanted. The other half grows on, and the empty beds are the player's.
        patch.Beds.Take(4).ToList().ForEach(b => b.Clear(now));
        use.DoneAt = now;
        Assert.Contains(Shares().Plans[0].Progress.Patches, p => p.Grows && (p.Home, p.Patch) == (amberdome.Id, patch.Place));
        Assert.Null(Shares().Keeps(amberdome.Id, patch));
        Assert.DoesNotContain(patch.Place, Shares().In(amberdome, false).Patches);

        // Another plan that comes next has the patch now.
        CrossUse then = new() { Target = Mimett, Plantings = [new() { Home = amberdome.Id, Patch = patch.Place, Crop = Krakka, Beside = Glazenut, Gives = Mimett, Beds = [1, 2, 3, 4] }] };
        uses.Add(then);
        Assert.Equal(then, Shares().Keeps(amberdome.Id, patch));
    }

    [Fact]
    public void TheCropsThemselvesGrowOnceMore()
    {
        var use = Begin(wanted: 10, crops: true);
        bags[Seed(Onion)] = 10;
        Course().Renew([], Offer, Table);
        Assert.Equal([(amberdome.Id, 8, true), (frostlantern.Id, 2, true)], use.Plantings.Select(p => (p.Home, p.Beds.Count, p.Grows)));
        Assert.Equal("8 beds of Thavnairian Onion", Plant(amberdome));
        Assert.Equal("2 beds of Thavnairian Onion", Plant(frostlantern));
        Assert.All(amberdome.Garden!.Planters[0].Beds, b => Assert.Equal(Soils.Potting, b.Soil));
        Assert.Equal([("Seeds", 10, 10), ("Growing", 10, 10), ("Harvested", 0, 10)], CrossPage.Counts(use, At(), Held(Seed(Onion))));

        now = now.AddDays(11);
        Harvest(amberdome, Onion, 0);
        Assert.Equal((8, false), (use.Grown, At().Done));
        Harvest(frostlantern, Onion, 0);
        Assert.True(At().Done);
    }

    [Fact]
    public void CropsCountAtOnceWhileALateBedStillGrows()
    {
        // One bed got its seed half a day later, so it's ripe on the visit after that.
        var use = Begin(wanted: 10, crops: true);
        bags[Seed(Onion)] = 10;
        Course().Renew([], Offer, Table);
        Plant(amberdome);
        Plant(frostlantern);
        var planter = amberdome.Garden!.Planters[0];
        var late = planter.Beds[7];
        (late.PlantedAt, late.ReadyAt) = (late.PlantedAt + TimeSpan.FromHours(12), late.ReadyAt + TimeSpan.FromHours(12));
        now = now.AddDays(10).AddHours(1);
        foreach (var bed in planter.Beds.SkipLast(1))
        {
            log.Add(amberdome.Id, planter, bed, 1, 0, now);
            bed.Clear(now);
        }

        Assert.Equal((true, 0), Shares().Observe(log) is var (news, harvested) ? (news, harvested.Count) : default);
        Course().Renew([], Offer, Table);
        Assert.Equal((7, null), (use.Grown, use.Plantings[0].HarvestedAt));
        Assert.DoesNotContain(use.Plantings, p => p.PlantedAt is null);
        Assert.False(Shares().Observe(log).New);

        now = now.AddHours(12);
        log.Add(amberdome.Id, planter, late, 1, 0, now);
        late.Clear(now);
        Shares().Observe(log);
        Assert.Equal((8, 8), (use.Grown, use.Plantings[0].Got));
        Harvest(frostlantern, Onion, 0);
        Assert.Equal((10, true), (use.Grown, At().Done));
    }

    [Fact]
    public void TheSeedsDecideHowFarItGoesAndTheRestFollows()
    {
        Begin();
        bags[Seed(Krakka)] = 1;

        // Bed 4 has to wait for a seed, and so do the ones after it.
        var tending = Shares().In(amberdome, false);
        Assert.Equal((3, Seed(Krakka)), (tending.Steps.Count, tending.Lacks));
        Assert.Equal((1, 2), (tending.Takes(Seed(Krakka)), tending.Takes(Soils.Best.Item)));
        Plant(amberdome);
        bags[Seed(Krakka)] = 3;
        Assert.Equal([4, 5, 6, 7, 8], Shares().In(amberdome, false).Steps.Select(s => s.Bed.Number));

        // What has been harvested since isn't planted again.
        now = now.AddDays(4);
        amberdome.Garden!.Planters[0].Beds[1].Clear(now);
        Assert.Equal([4, 5, 6, 7, 8], Shares().In(amberdome, false).Steps.Select(s => s.Bed.Number));

        // One bed alone can't be crossed.
        bags[Seed(Fig)] = 0;
        Assert.Equal((0, Seed(Fig)), (Shares().In(frostlantern, false).Steps.Count, Shares().In(frostlantern, false).Lacks));
    }

    [Fact]
    public void APatchHasToBeFreeOrIsHarvestedOnTheWay()
    {
        var beds = amberdome.Garden!.Planters[0].Beds;
        beds[2].Plant(Crops.Find(Krakka)!, 0, Start.AddDays(-4));
        beds[2].Water(Start.AddHours(-1));
        Begin();
        Assert.Equal(BedState.Ready, BedReading.Of(beds[2], now).State);
        Assert.Empty(Shares().In(amberdome, harvests: false).Steps);
        Assert.Equal(8, Shares().In(amberdome, harvests: true).Steps.Count);

        // A growing crop stays where it is, and the plan waits for it.
        beds[2].Plant(Crops.Find(Glazenut)!, 0, Start.AddDays(-1));
        beds[2].Water(Start.AddHours(-1));
        Course().Renew([], Offer, Table);
        var waits = Shares().In(amberdome, harvests: true);
        Assert.Empty(waits.Steps);
        Assert.Equal([1], waits.Patches);
        Assert.False(Shares().Observe().New);
        Assert.True(Use.Plantings.First(p => p.Home == amberdome.Id).From > now);
    }

    [Fact]
    public void WhatThePlayerPlantsByHandCounts()
    {
        var use = Begin();
        now = now.AddHours(1);
        foreach (var bed in amberdome.Garden!.Planters[0].Beds)
        {
            bed.Plant(Crops.Find(bed.Number % 2 == 1 ? Cabbage : Krakka)!, 0, now);
        }

        Assert.True(Shares().Observe().New);
        Assert.False(Shares().Observe().New);
        Assert.Equal(now, use.Plantings.First(p => p.Home == amberdome.Id).PlantedAt);
    }

    [Fact]
    public void OtherFreeBedsStillGetTheChosenCrop()
    {
        Begin();
        amberdome.Garden!.Planter(PlanterKind.Round, 2).Beds.ForEach(b => b.Clear(Start.AddDays(-1)));
        amberdome.Garden.FreeBedsGet = Krakka;
        bags[Seed(Krakka)] = 1000;
        var crosses = Shares().In(amberdome, true);
        Assert.DoesNotContain(2, crosses.Patches);
        var steps = TendPlan.For(amberdome.Garden, false, new(true, true, true, false), 0, now, Planting.Of(amberdome.Garden, i => Held(i) - crosses.Takes(i)), crosses);
        Assert.Equal(["8 in 1", "4 in 2"], steps.GroupBy(s => s.Planter.Number).Select(g => $"{g.Count()} in {g.Key}"));
    }

    [Fact]
    public void ItsWorkedOutAgainOnlyWhenSomethingChanged()
    {
        Begin();
        var before = Course().Basis;
        Assert.Equal(before, Course().Basis);

        // Seeds that can be bought are none of it, and planting isn't news for the seeds, only for the patch.
        bags[Seed(Krakka)] = 3;
        now = now.AddMinutes(5);
        Assert.Equal(before, Course().Basis);
        bags[Seed(Mimett)] = 1;
        Assert.NotEqual(before, Course().Basis);
        bags[Seed(Mimett)] = 0;
        Use.Paused = true;
        Assert.NotEqual(before, Course().Basis);
        Use.Paused = false;
        hanami.Garden!.Planters[0].Beds[0].Plant(Crops.Find(Krakka)!, 0, now);
        Assert.Equal(before, Course().Basis);
        amberdome.Garden!.Planters[0].Beds[0].Plant(Crops.Find(Glazenut)!, 0, now);
        Assert.NotEqual(before, Course().Basis);
    }

    [Fact]
    public void ABedBelongsToThePlanOnceNothingElseGrowsInIt()
    {
        var use = Begin();
        var beds = frostlantern.Garden!.Planters[0].Beds;
        IReadOnlySet<int> Own() => Shares().BedsOf(use, frostlantern.Id, 1);
        Assert.Equal(beds.Select(b => b.Number), Own().Order());

        // An onion that was there before the plan keeps its bed until it's harvested.
        beds[2].Plant(Crops.Find(Onion)!, Soils.Potting, now.AddDays(-1));
        Assert.Equal(beds.Select(b => b.Number).Where(n => n != 3), Own().Order());
        beds[2].Clear(now);
        Plant(frostlantern);
        Assert.Equal(beds.Count, Own().Count);
        Assert.Empty(Shares().BedsOf(use, frostlantern.Id, 9));
    }

    [Fact]
    public void EachPatchSaysWhenItsOwnCropsAreReady()
    {
        var use = Begin();
        Plant(amberdome);
        now = now.AddDays(1);
        Plant(frostlantern);
        GardenClock clock = new(now, Zone);
        string Says(Estate home) => CrossPage.NowAt(use, At(), clock, home.Id, home.Garden!.Planters[0].Place).Split(" · ")[1];
        Assert.EndsWith(" · Ready 7 Jan", CrossPage.Now(use, At(), clock), StringComparison.Ordinal);
        Assert.Equal(("Ready 7 Jan", "Ready 8 Jan"), (Says(amberdome), Says(frostlantern)));

        // What it doesn't use says how the plan goes.
        Assert.Equal(CrossPage.Now(use, At(), clock), CrossPage.NowAt(use, At(), clock, Guid.NewGuid()));
    }

    [Fact]
    public void AHarvestSaysWhatItChanged()
    {
        var use = Begin();
        GardenClock clock = new(now, Zone);
        Plant(amberdome);
        Plant(frostlantern);
        Assert.Equal("Step 1 of 6 · Ready 7 Jan", Regex(CrossPage.Now(use, At(), clock)));
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 0);
        clock = new(now, Zone);
        var news = use.News!;
        Assert.Equal((0, 7, true), (news.Got, news.UpTo, news.More > 0));
        var (title, line) = CrossPage.News(use, HomeOf, Names, clock);
        Assert.Equal("Plan adjusted after harvest", title);
        Assert.Matches("^0 of 7 possible Mimett Gourd Seeds harvested\\. .+ more patch(es, the next)? in Amberdome\\. Estimated completion .+ later\\.$", line);
        var rows = CrossPage.Changes(use, HomeOf, Names, clock);
        Assert.Equal(("0 of 7 Mimett Gourd Seeds harvested", "Expected: about 3"), (rows[0].Title, rows[0].About));
        Assert.EndsWith("more patches to plant", rows[1].Title.Replace("One more patch to plant", "One more patches to plant", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal("Limit: 1,000,000", rows[2].About);

        // The number of steps is an estimate, so only its form counts here.
        static string Regex(string words) => System.Text.RegularExpressions.Regex.Replace(words, @"of \d+", "of 6");
    }

    [Fact]
    public void TheCalendarShowsWhoHasWhichPatch()
    {
        var use = Begin(crops: true);
        CrossCalendar Of(bool past = true) => CrossCalendar.Of([(use, At())], Homes, now, past);
        string[] Says(CrossCalendar calendar, Estate home) => [.. calendar.Lanes.First(l => l.Home == home).Spans.Select(s => $"{s.Kind}: {CrossCalendar.WordsOf(s, Names, new(now, Zone))[0]}")];

        // Nothing is planted yet: it begins today, and a garden without a plan isn't there.
        Assert.Equal([amberdome, frostlantern], Of().Lanes.Select(l => l.Home));
        Assert.Equal((now, "Next: Step 1"), (Of().From, Says(Of(), amberdome)[0]));

        Plant(amberdome);
        Plant(frostlantern);
        Assert.Equal("Grows: Ready Thu", Says(Of(), amberdome)[0]);
        now = now.AddDays(6);
        Assert.Equal("Grows: Ready", Says(Of(), amberdome)[0]);
        Harvest(amberdome, Mimett, 4);
        Plant(amberdome);
        var calendar = Of();
        Assert.Equal(["Harvested: 4 of 7", "Grows: Ready"], [Says(calendar, amberdome)[0], Says(calendar, frostlantern)[0]]);
        Assert.Contains(calendar.Lanes.SelectMany(l => Says(calendar, l.Home)), s => s.StartsWith("Next: Grow ", StringComparison.Ordinal) && s.EndsWith(" Thavnairian Onions", StringComparison.Ordinal));
        Assert.Single(calendar.Lanes.SelectMany(l => l.Spans), s => s.Kind == CrossSpanKind.IfNeeded);

        // The onions in the beds that come free first are planted while the others still stand, and that's how it shows them.
        var last = calendar.Lanes.Single(l => l.Home == amberdome).Spans.Where(s => s.Crops).ToList();
        Assert.Equal([2, 2], last.Select(s => s.Plantings.Sum(p => p.Parts.Sum(b => b.Beds.Count))));
        Assert.InRange(last[1].From - last[0].From, TimeSpan.Zero, TimeSpan.FromDays(2));
        Assert.True(last[1].From < last[0].To);

        // Without the past it begins today, with what grows. No two stretches lie on each other.
        Assert.DoesNotContain(Of(past: false).Lanes.SelectMany(l => l.Spans), s => s.Kind == CrossSpanKind.Harvested || s.From < now);
        Assert.All(calendar.Lanes, l => Assert.All(l.Spans.Zip(l.Spans.Skip(1)), p => Assert.True(p.First.Until <= p.Second.From)));

        // Of a completed plan it shows all that was, and today isn't in it any more.
        var later = now.AddDays(90);
        CrossUse done = new() { Target = Onion, DoneAt = now, Plantings = [.. use.Plantings.Where(p => p.HarvestedAt is not null)] };
        var was = CrossCalendar.Of([(done, new CrossProgress(done, Homes, later))], Homes, later, past: true);
        Assert.Equal(CrossSpanKind.Harvested, Assert.Single(Assert.Single(was.Lanes).Spans).Kind);
        Assert.Equal((done.Plantings[0].PlantedAt, true), (was.From, was.To < later));
        Assert.DoesNotContain(was.Ticks(new(later, Zone), 8), t => t.Words == "Today" || t.At < was.From || t.At > was.To);

        // Steps that follow each other can be shown as one, and the crops at the end apart from them.
        var together = CrossCalendar.Together(Of(past: false).Lanes[0], TimeSpan.Zero, whole: true);
        Assert.Matches("^Steps 2 to [0-9]+$", CrossCalendar.WordsOf(together[0], Names, new(now, Zone))[0]);
        Assert.Equal(Of(past: false).Lanes[0].Spans.Count, CrossCalendar.Together(Of(past: false).Lanes[0], TimeSpan.Zero).Count);
    }

    [Fact]
    public void ALateStepMovesWhatComesAfterIt()
    {
        var use = Begin();
        Assert.Equal(TimeSpan.Zero, At().Behind);
        var planned = CrossCalendar.Of([(use, At())], Homes, now, past: false).Lanes[0].Spans;
        now = now.AddDays(3);
        Assert.Equal(TimeSpan.FromDays(3), At().Behind);
        var late = CrossCalendar.Of([(use, At())], Homes, now, past: false).Lanes[0].Spans;
        Assert.Equal((now, planned[0].To.AddDays(3)), (late[0].From, late[0].To));

        // Paused it isn't late, and nothing is planned.
        use.Paused = true;
        Assert.Equal(TimeSpan.Zero, At().Behind);
        Assert.Empty(CrossCalendar.Of([(use, At())], Homes, now, past: false).Lanes);
    }

    [Fact]
    public void TheDaysOverTheCalendarAreAsFarApartAsThereIsRoom()
    {
        GardenClock clock = new(now, Zone);
        CrossCalendar calendar = new([], now.AddDays(-9), now.AddDays(40));
        Assert.Equal(["Sat 26 Dec", "Today", "Sat 9 Jan", "Sat 16", "Sat 23", "Sat 30", "Sat 6 Feb"], calendar.Ticks(clock, 8).Select(t => t.Words));
        Assert.Equal(["Today", "Sat 16 Jan", "Sat 30"], calendar.Ticks(clock, 4).Select(t => t.Words));
        Assert.Equal(["Today", "Sun 3 Jan", "Mon 4", "Tue 5"], new CrossCalendar([], now, now.AddDays(3)).Ticks(clock, 9).Select(t => t.Words));
    }

    [Fact]
    public void AfterABadHarvestItAsksBeforeItGoesBeyondWhatWasAllowed()
    {
        var use = Begin();
        use.Limits!.DoneBy = use.Late!.Value.AddDays(1);
        Plant(amberdome);
        Plant(frostlantern);
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 0);

        // With the third garden it would be done sooner, so that's what it asks for first.
        var asked = use.Asks!;
        Assert.Equal([amberdome.Id, frostlantern.Id, hanami.Id], asked.Homes);
        Assert.True(asked.Slower!.DoneBy > asked.DoneBy);
        Assert.Empty(Shares().In(amberdome, false).Steps);
        var rows = CrossPage.Asks(use, HomeOf, Names, i => $"{i}", new(now, Zone));
        Assert.Contains(rows, r => r is { Title: "Also grow in Hanami House", Tone: Tone.Attention });
        Assert.StartsWith("Step 1 of", CrossPage.Now(use, At(), new(now, Zone)), StringComparison.Ordinal);
        Assert.EndsWith(" · Needs your OK", CrossPage.Now(use, At(), new(now, Zone)), StringComparison.Ordinal);

        // More time in its settings is an answer too.
        var allowed = use.Limits!.DoneBy;
        use.Limits.DoneBy = asked.Slower.DoneBy.AddDays(-1);
        CrossLimits.Recheck(use);
        Assert.Same(asked, use.Asks);
        use.Limits.DoneBy = asked.Slower.DoneBy;
        CrossLimits.Recheck(use);
        Assert.Null(use.Asks);
        (use.Asks, use.Limits.DoneBy) = (asked, allowed);

        // Slower in its own gardens is fine: only the date moves.
        CrossLimits.Allow(use, slower: true);
        Assert.Equal((2, asked.Slower.DoneBy + CrossLimits.Later), (use.Limits.Homes.Count, use.Limits.DoneBy));
        Course().Renew([], Offer, Table);
        Assert.Equal(8, Shares().In(amberdome, false).Steps.Count);
        Assert.Empty(Shares().In(hanami, false).Steps);
    }

    // The Krakka Roots are ripe two days before the cabbages, so the patch is harvested on two visits.
    [Fact]
    public void APatchThatsHalfHarvestedAsksNothingYetAndCountsBothHalves()
    {
        var use = Begin();
        use.Limits!.DoneBy = use.Late!.Value.AddDays(1);
        Plant(amberdome);
        Plant(frostlantern);
        var planting = At().Sowings.Single(p => p.Home == amberdome.Id && p.PlantedAt is not null);
        var beds = amberdome.Garden!.Planters[0].Beds;
        now = now.AddDays(3).AddHours(1);
        Assert.False(At().Halved(planting));
        Gather(b => b.Crop == Krakka, 0);
        Assert.Equal(4, beds.Count(b => b.Look == BedLook.Empty));
        Assert.True(At().Halved(planting));
        Assert.Empty(Shares().Observe(log).Harvested);
        var (early, late) = (use.Early, use.Late);
        Course().Renew([], Offer, Table);
        Assert.Null(use.Asks);
        Assert.Equal((early, late), (use.Early, use.Late));

        // The rest brings two seeds, and none of the first half's is forgotten.
        now = now.AddDays(2);
        Gather(_ => true, 2);
        var harvested = Shares().Observe(log).Harvested;
        Assert.Equal(planting.Parts, Assert.Single(harvested).Sowing.Parts);
        Assert.Equal(3, planting.Got);

        void Gather(Func<Bed, bool> which, int seeds)
        {
            // The first half gives one seed too.
            seeds = Math.Max(1, seeds);
            foreach (var bed in beds.Where(b => b.Look != BedLook.Empty && which(b)).ToList())
            {
                log.Add(amberdome.Id, amberdome.Garden.Planters[0], bed, 1, seeds-- > 0 ? Mimett : 0, now);
                bags[Seed(Mimett)] = Held(Seed(Mimett)) + (seeds >= 0 ? 1 : 0);
                bed.Clear(now);
            }
        }
    }

    // A crop of the plan is gone without a harvest, and the limits hold for what that changes too.
    [Fact]
    public void SaysWhatsOnlyBoughtAfterTheLastCross()
    {
        var use = Begin(crops: true);
        Assert.Equal(string.Empty, CrossPage.BuysLater(use, At(), Names));

        use.Strategy.BuysLast = 1;
        Assert.Equal("Buy one Thavnairian Onion after the last cross.", CrossPage.BuysLater(use, At(), Names));
        use.Strategy.BuysLast = 2;
        Assert.Equal("Buy two Thavnairian Onions after the last cross.", CrossPage.BuysLater(use, At(), Names));

        // Once every cross is harvested it's on the list with the other materials.
        foreach (var planting in use.Plantings.Where(p => !p.Grows))
        {
            (planting.PlantedAt, planting.HarvestedAt) = (now, now);
        }

        Assert.Equal(string.Empty, CrossPage.BuysLater(use, At(), Names));
    }

    [Fact]
    public void SaysHowManyOfTheCropsAWayBuys()
    {
        CrossWay way = new(CrossWayKind.Balanced, new(), null, [], 0, 0, 0, 0);
        CrossAim aim = new(Onion, 10, true);
        Assert.Equal("from seeds you can get to ten Thavnairian Onions", CrossPage.LeadsTo(way, aim, Names));
        way.Strategy.BuysLast = 1;
        Assert.Equal("from seeds you can get to nine Thavnairian Onions, and one you buy", CrossPage.LeadsTo(way, aim, Names));
        way.Strategy.BuysLast = 9;
        Assert.Equal("from seeds you can get to one Thavnairian Onion, and nine you buy", CrossPage.LeadsTo(way, aim, Names));
    }

    [Fact]
    public void AFailedCrossSaysRoughlyWhatEachWayCosts()
    {
        var use = Begin();
        use.Limits = new() { Gil = 109_364, Each = 9_999, Homes = use.Limits!.Homes, DoneBy = use.Limits.DoneBy };
        CrossOption Way(CrossOnward kind, long gil) => new() { Kind = kind, Strategy = use.Strategy, Gil = gil, Left = gil - 76_737, Early = now.AddDays(3), DoneBy = now.AddDays(5) };
        use.Fork = new() { Gives = Onion, Stops = true, Tried = 10, Spent = 76_737, Ways = [Way(CrossOnward.Same, 125_055), Way(CrossOnward.Pair, 109_864)] };
        GardenClock clock = new(now, Zone);
        Assert.Contains(" 48,000 gil, ready ", CrossPage.About(use, use.Fork.Ways[0], Names, i => $"{i}", clock), StringComparison.Ordinal);

        // What's over the limit is never made smaller than it is.
        Assert.EndsWith("16,000 over the limit. That raises it to 130,000.", CrossPage.About(use, use.Fork.Ways[0], Names, i => $"{i}", clock), StringComparison.Ordinal);
        Assert.Contains(" 500 over the limit.", CrossPage.About(use, use.Fork.Ways[1], Names, i => $"{i}", clock), StringComparison.Ordinal);
        Assert.Equal("Every way goes over the limit, so none is recommended. The smallest step is 500 gil more. Spent so far: 77,000 of 109,000 gil. These are the costs from here on.", CrossPage.Foot(use));
    }

    [Fact]
    public void WhoeverAgreesToMoreGilIsNotAskedForAFewMore()
    {
        // DalamudQA on PR 168: right after 103,299 gil were allowed, it asked for 12 more. What a plan is likely to cost is never the same twice.
        var use = Begin();
        use.Limits = new() { Gil = 360_000, Each = 30_000, Homes = use.Limits!.Homes, DoneBy = use.Limits.DoneBy };
        CrossAsked Change(long gil, long each) => new() { Gil = gil, Dearest = each, Homes = [.. use.Limits.Homes], Early = now, DoneBy = use.Limits.DoneBy };
        Assert.False(CrossLimits.Try(use, Change(463_299, 34_500)));

        // It says how far the limits go up, and that's what they are afterwards.
        var rows = CrossPage.Asks(use, HomeOf, Names, i => $"{i}", new(now, Zone));
        Assert.Contains(rows, r => r is { Title: "Spend up to 480,000 gil", About: "Likely 463,000. Limit now: 360,000", Tone: Tone.Attention });
        Assert.Contains(rows, r => r is { Title: "Buy seeds or soil for up to 36,000 gil each", About: "Limit now: 30,000", Tone: Tone.Attention });
        CrossLimits.Allow(use);
        Assert.Equal((480_000, 36_000), (use.Limits.Gil, use.Limits.Each));
        Assert.True(CrossLimits.Try(use, Change(463_311, 34_512)));

        // Much more is asked again, and what's within the limits raises neither.
        Assert.False(CrossLimits.Try(use, Change(500_000, 100)));
        CrossLimits.Allow(use);
        Assert.Equal((510_000, 36_000), (use.Limits.Gil, use.Limits.Each));

        // There's always a fiftieth to spare, however close the next round figure is.
        Assert.All(Enumerable.Range(1, 4_000).Select(n => n * 1_249L), gil => Assert.InRange(CrossLimits.Agreed(gil), gil * 1.02, gil * 1.13));
    }

    [Fact]
    public void AnyChangeBeyondWhatWasAllowedIsAsked()
    {
        var use = Begin();
        use.Limits!.DoneBy = use.Late!.Value.AddDays(1);
        now = now.AddDays(9);
        foreach (var bed in amberdome.Garden!.Planters[0].Beds.Concat(frostlantern.Garden!.Planters[0].Beds))
        {
            bed.Plant(Crops.Find(Onion)!, Soils.Potting, now);
        }

        Course().Renew([], Offer, Table);
        Assert.Contains(CrossAsk.Date, use.Limits.Beyond(use.Asks!));
        Assert.Empty(Shares().In(amberdome, false).Steps);
    }

    [Fact]
    public void WhatItTakesFromAnotherPlanIsAsked()
    {
        var use = Begin();
        CrossUse glazenuts = new() { Target = Glazenut, Wanted = 6, StartedAt = now, Paused = true, Strategy = CrossStrategy.Of(new Dictionary<int, CrossPair> { [Glazenut] = new(Krakka, Cabbage, [Glazenut]) }), Plantings = [Four(Krakka, Cabbage, [2, 4, 6, 8]), Four(Cabbage, Krakka, [1, 3, 5, 7])] };
        CrossPlanting Four(int crop, int beside, List<int> beds) => new() { Step = 1, Home = hanami.Id, Crop = crop, Beside = beside, Gives = Glazenut, Beds = beds, Soil = Soils.Best.Item };
        uses.Add(glazenuts);
        var all = new CrossProgress(use, Homes, now).Takes[Seed(Krakka)];
        Plant(amberdome);
        Plant(frostlantern);
        bags[Seed(Krakka)] = At().Takes[Seed(Krakka)] + 4;
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 0);

        // The first plan needs four Krakka Roots more than before, and those were kept for the glazenuts.
        var take = Assert.Single(use.Asks!.Takes);
        Assert.Equal((Seed(Krakka), 4, Glazenut), (take.Item, take.Count, take.From));
        Assert.Contains(CrossPage.Asks(use, HomeOf, Names, _ => "Krakka Root Seeds", new(now, Zone)), r => r is { Title: "Take 4 Krakka Root Seeds", About: "Reserved for Glazenuts" });
        Assert.True(all > 4);
        CrossLimits.Allow(use);
        Assert.Null(use.Asks);
    }

    [Fact]
    public void WhatWasSpentBeforeCounts()
    {
        // With 200 of everything in the bags, a harvest that gives nothing makes the whole plan dearer: its seeds and soil are gone.
        var use = Begin();
        var expected = Gil();
        Plant(amberdome);
        Plant(frostlantern);
        Assert.InRange(Gil(), expected - 1_000, expected + 1_000);
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 0);
        var without = Gil();
        Assert.True(without > expected);
        Assert.InRange(CrossLimits.Room(use.News!.Gil), expected + 1, without + 1_000);

        // What the player had from the start is no spending: twenty seeds at 100 gil.
        use.Had = new() { [Seed(Krakka)] = 20 };
        Assert.InRange(without - Gil(), 1_000, 3_000);

        // What a new plan would be allowed to cost.
        long Gil()
        {
            var limits = use.Limits;
            use.Limits = null;
            var plan = Course().Work([], Offer, Table).Single().Limits!.Gil;
            use.Limits = limits;
            return plan;
        }
    }

    [Fact]
    public void WhatTheTripsPaidReplacesTheEstimate()
    {
        // The player had nothing. What the first trip bought cost twice as much as it was worked out with.
        var use = Begin();
        Plant(amberdome);
        Plant(frostlantern);
        var before = Spent();
        Assert.True(before > 0);
        var krakkas = use.Plantings.Where(p => p.PlantedAt is not null && p.Crop == Krakka).Sum(p => p.Beds.Count);
        use.Trips.Add(new() { Run = Guid.NewGuid(), At = now, Bought = [new() { Item = Seed(Krakka), Count = krakkas, Gil = krakkas * 200 }] });
        Assert.Equal(before + (krakkas * 100), Spent());

        // Two more are in the bags for its next step. They're paid for once, at what they did cost.
        use.Trips[0].Bought[0] = new() { Item = Seed(Krakka), Count = krakkas + 2, Gil = (krakkas + 2) * 200 };
        Assert.Equal(before + ((krakkas + 2) * 100), Spent());
        Assert.Equal((2, 0), (At().LeftOfTrips(Seed(Krakka)), At().LeftOfTrips(Seed(Cabbage))));

        long Spent() => Course().Spent(use, Offer);
    }

    [Fact]
    public void WhatAPlanBoughtStaysWithIt()
    {
        // The second plan bought four gourd seeds for itself. The first one has to buy its own, though it goes first.
        var first = Begin();
        CrossUse second = new() { Target = Onion, Wanted = 3, StartedAt = now, Strategy = first.Strategy, Plantings = JsonSerializer.Deserialize<List<CrossPlanting>>(JsonSerializer.Serialize(first.Plantings.Where(p => p.Home == amberdome.Id && p.Step == 1)))! };
        uses.Add(second);
        bags[Seed(Krakka)] = 4;
        Assert.Equal((4, 0), (Shares().Of(first, Seed(Krakka)), Shares().Of(second, Seed(Krakka))));
        second.Trips.Add(new() { Run = Guid.NewGuid(), At = now, Bought = [new() { Item = Seed(Krakka), Count = 4, Gil = 400 }] });
        Assert.Equal((0, 4), (Shares().Of(first, Seed(Krakka)), Shares().Of(second, Seed(Krakka))));
        Assert.Equal((0, 4), (Shares().Has(first, Seed(Krakka)), Shares().Has(second, Seed(Krakka))));
    }

    [Fact]
    public void ABareBedOfACropThatStaysIsPlantedWithTheNextStep()
    {
        // Gourds stay in the odd beds for two crosses. One has died, and what was crossed beside them is harvested.
        var use = Begin();
        CrossPlanting Of(int step, int crop, int beside, List<int> beds) => new() { Step = step, Home = amberdome.Id, Patch = 1, Crop = crop, Beside = beside, Gives = Onion, Soil = Soils.Best.Item, Beds = beds };
        use.Plantings = [Of(1, Mimett, Kukuru, [1, 3, 5, 7]), Of(1, Kukuru, Mimett, [2, 4, 6, 8]), Of(2, Kukuru, Mimett, [2, 4, 6, 8])];
        use.Plantings[0].Stays = true;
        use.Plantings[0].PlantedAt = use.Plantings[1].PlantedAt = now;
        var planter = amberdome.Garden!.Planters[0];
        foreach (var number in new[] { 1, 3, 5 })
        {
            planter.Plant(number, Crops.Find(Mimett)!, Soils.Best.Item, now);
        }

        now = now.AddDays(5);
        var (standing, next) = (At().Sowings[0], At().Sowings[1]);
        planter.Beds.Where(b => b.Look == BedLook.Empty).ToList().ForEach(b => b.Clear(now));
        use.Plantings[1].HarvestedAt = now;
        Assert.True(At().Passed(standing));
        Assert.False(At().Passed(next));
        var whole = At().Whole(next);
        Assert.Equal([(Kukuru, "2 4 6 8"), (Mimett, "7")], whole.Parts.Select(p => (p.Crop, string.Join(" ", p.Beds))));

        // Its seed is on the list for that visit.
        Assert.Contains(Today().Next(_ => 0, [])!.Items, i => (i.Item, i.Need) == (Seed(Mimett), 1));
    }

    [Theory]
    [InlineData(900, 599, true)]
    [InlineData(900, 600, false)]
    [InlineData(900, 1_200, false)]
    [InlineData(900, null, false)]
    [InlineData(0, 0, false)]
    public void SeedsAreWorthAnotherLookOnceTheyCostAThirdLess(long then, int? today, bool looks) => Assert.Equal(looks, CrossUse.Cheaper(then, today));

    [Fact]
    public void SaysThatSeedsOnTheWayAreCheapToday()
    {
        var use = Begin();
        use.News = new() { At = now, Home = amberdome.Id, Gives = Mimett, UpTo = 7, Buys = 4, Each = 312, More = -1, LateBefore = use.Late };
        GardenClock clock = new(now, Zone);
        var (title, line) = CrossPage.News(use, HomeOf, Names, clock);
        Assert.Equal("Plan adjusted to today's prices", title);
        Assert.StartsWith("Mimett Gourd Seeds are cheap today, about 312 gil each, so 4 are bought instead of grown.", line, StringComparison.Ordinal);
        Assert.Equal(("4 Mimett Gourd Seeds to buy", "About 312 gil each today"), CrossPage.Changes(use, HomeOf, Names, clock) is [var row, ..] ? (row.Title, row.About) : default);
    }

    /// <summary>What's planted together is only put together again when something about it changes, and then at once.</summary>
    [Fact]
    public void KnowsWhatsPlantedTogetherAsSoonAsItChanges()
    {
        Begin();
        var progress = At();
        var before = progress.Sowings;
        Assert.Same(before, progress.Sowings);
        Same();

        // One more, one less, others in its place, and one that's told apart from what was planted with it.
        CrossPlanting more = new() { Step = 40, Home = hanami.Id, Crop = Krakka, Beside = Cabbage, Gives = Cabbage, Beds = [1, 3] }, other = new() { Step = 40, Home = hanami.Id, Crop = Cabbage, Beside = Krakka, Gives = Cabbage, Beds = [2, 4] };
        Use.Plantings.AddRange([more, other]);
        Assert.Equal(before.Count + 1, Same());
        (more.PlantedAt, other.PlantedAt, more.Pace, other.Pace) = (now, now, CrossPace.Halves, CrossPace.Halves);
        Assert.Equal(before.Count + 2, Same());
        (more.PlantedAt, other.PlantedAt) = (null, null);
        Assert.Equal(before.Count + 1, Same());
        other.Patch = 2;
        Assert.Equal(before.Count + 2, Same());
        Use.Plantings.Remove(more);
        Assert.Equal(before.Count + 1, Same());
        Use.Plantings[^1] = more;
        Assert.Equal(before.Count + 1, Same());
        Assert.Same(more, progress.Sowings[^1].Parts[0]);

        int Same()
        {
            Assert.Equal(At().Sowings.Select(s => s.Parts), progress.Sowings.Select(s => s.Parts));
            return progress.Sowings.Count;
        }
    }

    [Fact]
    public void IsSavedWhole()
    {
        var use = Begin(crops: true);
        Plant(amberdome);
        Plant(frostlantern);
        now = now.AddDays(6);
        use.Limits!.DoneBy = now;
        Harvest(amberdome, Mimett, 1);
        use.Had = new() { [Seed(Krakka)] = 3 };
        var read = JsonSerializer.Deserialize<CrossUse>(JsonSerializer.Serialize(use))!;
        Assert.Equal(JsonSerializer.Serialize(use), JsonSerializer.Serialize(read));
        Assert.NotNull(read.Asks);
        Assert.Equal([Onion, Apricot], read.Strategy.Crosses[Onion].Gives.OrderDescending());
        Assert.Equal(use.Strategy.Key, read.Strategy.Key);
        uses[0] = read;
        Assert.Equal(CrossPage.TitleOf(use, Names), CrossPage.TitleOf(read, Names));
        Assert.Equal("Ten Thavnairian Onions", CrossPage.TitleOf(read, Names));
        Course().Renew([], Offer, Table);
        Assert.Contains(read.Plantings, p => p.PlantedAt is null);
    }

    private string? HomeOf(Guid id) => Homes.FirstOrDefault(h => h.Id == id)?.Nickname;
}
