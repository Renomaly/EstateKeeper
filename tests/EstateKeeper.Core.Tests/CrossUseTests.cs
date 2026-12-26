using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A plan in use: what Tend the garden plants for it, what becomes of it after each harvest, and what it says.</summary>
public class CrossUseTests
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

    // Onions in two gardens, as in the mock-up. All seeds that can be bought are in the bags.
    private CrossUse Begin(int wanted = 10, bool crops = false)
    {
        CrossUse use = new()
        {
            Target = Onion,
            Wanted = wanted,
            Crops = crops,
            StartedAt = now,
            Route = new() { [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[0], [Onion] = Table.For(Onion)[0] },
            Limits = new() { Gil = 1_000_000, Each = 9_999, Homes = [amberdome.Id, frostlantern.Id], DoneBy = now.AddDays(400) },
        };
        uses.Add(use);
        foreach (var item in new[] { Seed(Krakka), Seed(Cabbage), Seed(Apple), Seed(Fig), Soils.Best.Item, Soils.Potting })
        {
            bags[item] = 200;
        }

        Course().Renew([], Offer);
        return use;
    }

    private int Held(uint item) => bags.GetValueOrDefault(item);

    private SeedOffer Offer(uint item) => new(Held(item), item == Seed(Apricot) ? 9 : 100, true);

    private CrossCourse Course() => new(uses, Homes, Held, log, now);

    private CrossProgress At() => new(Use, Homes, now);

    private CrossShares Shares() => new(uses, Homes, Held, now);

    // Plants what there is to plant in a garden. Returns how many beds of what.
    private string Plant(Estate home)
    {
        var steps = Shares().In(home, false).Steps;
        foreach (var step in steps)
        {
            now = now.AddSeconds(5);
            bags[step.Crop!.Seed]--;
            bags[step.Soil]--;
            step.Bed.Plant(step.Crop, step.Soil, now);
            Shares().Observe(log);
        }

        Course().Renew([], Offer);
        return Say(steps);
    }

    // Harvests a garden, and so many seeds of a crop come out of its first beds that crossed.
    private void Harvest(Estate home, int seed, int count)
    {
        var planter = home.Garden!.Planters[0];
        foreach (var bed in planter.Beds.Where(b => b.Look != BedLook.Empty))
        {
            now = now.AddSeconds(5);
            var gives = bed.Number > 1 && count-- > 0 ? seed : 0;
            log.Add(home.Id, planter, bed, 1, gives, now);
            bags[Seed(seed)] = Held(Seed(seed)) + (gives == 0 ? 0 : 1);
            bed.Clear(now);
        }

        var (_, harvested) = Shares().Observe(log);
        Assert.Single(harvested);
        Course().Renew(harvested, Offer);
    }

    private static string Say(IReadOnlyList<TendStep> steps) => steps.Count == 0 ? "nothing" : $"{steps.Count} beds of {string.Join(" and ", steps.Select(s => Name(s.Crop!)).Distinct())}";

    [Fact]
    public void EachHarvestDecidesWhatComesNext()
    {
        var use = Begin();
        Assert.Equal([(1, amberdome.Id, Mimett), (1, frostlantern.Id, Kukuru)], use.Plantings.Take(2).Select(p => (p.Step, p.Home, p.Gives)));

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
        Assert.Equal((1, 7), (use.Plantings[0].Got, use.Plantings[0].UpTo(PlanterKind.Deluxe)));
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
        Course().Renew([], Offer);
        Assert.Equal("8 beds of Royal Kukuru and Mimett Gourd", Plant(amberdome));
        now = now.AddDays(7);
        Harvest(amberdome, Onion, 3);
        Assert.True(At().Done);
        Assert.All(use.Plantings, p => Assert.NotNull(p.PlantedAt));
        Assert.Empty(Shares().In(amberdome, false).Patches);

        // The seeds aren't kept any more, and using them up doesn't bring the plan back.
        Assert.Equal(3, Shares().Free(Seed(Onion)));
        bags[Seed(Onion)] = 0;
        Course().Renew([], Offer);
        Assert.True(At().Done);
        Assert.Equal("Completed 9 Jan", CrossPage.Now(use, At(), new(now, Zone)));
    }

    [Fact]
    public void TheCropsThemselvesGrowOnceMore()
    {
        var use = Begin(wanted: 10, crops: true);
        bags[Seed(Onion)] = 10;
        Course().Renew([], Offer);
        Assert.Equal([(amberdome.Id, 8, true), (frostlantern.Id, 2, true)], use.Plantings.Select(p => (p.Home, p.BedsOf(p.Home == amberdome.Id ? PlanterKind.Deluxe : PlanterKind.Oblong), p.Grows)));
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
        Course().Renew([], Offer);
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
        string[] Says(CrossCalendar calendar, Estate home) => [.. calendar.Lanes.First(l => l.Home == home).Spans.Select(s => $"{s.Kind}: {CrossCalendar.WordsOf(s, home.Garden!.Planters[0].Kind, Names, new(now, Zone))[0]}")];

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

        // Without the past it begins today, with what grows. No two stretches lie on each other.
        Assert.DoesNotContain(Of(past: false).Lanes.SelectMany(l => l.Spans), s => s.Kind == CrossSpanKind.Harvested || s.From < now);
        Assert.All(calendar.Lanes, l => Assert.All(l.Spans.Zip(l.Spans.Skip(1)), p => Assert.True(p.First.To <= p.Second.From)));

        // Of a completed plan it shows all that was, and today isn't in it any more.
        var later = now.AddDays(90);
        CrossUse done = new() { Target = Onion, DoneAt = now, Plantings = [.. use.Plantings.Where(p => p.HarvestedAt is not null)] };
        var was = CrossCalendar.Of([(done, new CrossProgress(done, Homes, later))], Homes, later, past: true);
        Assert.Equal(CrossSpanKind.Harvested, Assert.Single(Assert.Single(was.Lanes).Spans).Kind);
        Assert.Equal((done.Plantings[0].PlantedAt, true), (was.From, was.To < later));
        Assert.DoesNotContain(was.Ticks(new(later, Zone), 8), t => t.Words == "Today" || t.At < was.From || t.At > was.To);

        // Steps that follow each other can be shown as one, and the crops at the end apart from them.
        var together = CrossCalendar.Together(Of(past: false).Lanes[0], TimeSpan.Zero, whole: true);
        Assert.Matches("^Steps 2 to [0-9]+$", CrossCalendar.WordsOf(together[0], PlanterKind.Deluxe, Names, new(now, Zone))[0]);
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
        Course().Renew([], Offer);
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
        var planting = use.Plantings.Single(p => p.Home == amberdome.Id && p.PlantedAt is not null);
        var beds = amberdome.Garden!.Planters[0].Beds;
        now = now.AddDays(3).AddHours(1);
        Assert.False(At().Halved(planting));
        Gather(b => b.Crop == Krakka, 0);
        Assert.Equal(4, beds.Count(b => b.Look == BedLook.Empty));
        Assert.True(At().Halved(planting));
        Assert.Empty(Shares().Observe(log).Harvested);
        var later = use.Plantings.Where(p => p.PlantedAt is null).Select(p => (p.Home, p.Gives, p.From)).ToList();
        Course().Renew([], Offer);
        Assert.Null(use.Asks);
        Assert.Equal(later, use.Plantings.Where(p => p.PlantedAt is null).Select(p => (p.Home, p.Gives, p.From)));

        // The rest brings two seeds, and none of the first half's is forgotten.
        now = now.AddDays(2);
        Gather(_ => true, 2);
        var harvested = Shares().Observe(log).Harvested;
        Assert.Same(planting, Assert.Single(harvested).Planting);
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
    public void AnyChangeBeyondWhatWasAllowedIsAsked()
    {
        var use = Begin();
        use.Limits!.DoneBy = use.Late!.Value.AddDays(1);
        now = now.AddDays(9);
        foreach (var bed in amberdome.Garden!.Planters[0].Beds.Concat(frostlantern.Garden!.Planters[0].Beds))
        {
            bed.Plant(Crops.Find(Onion)!, Soils.Potting, now);
        }

        Course().Renew([], Offer);
        Assert.Contains(CrossAsk.Date, use.Limits.Beyond(use.Asks!));
        Assert.Empty(Shares().In(amberdome, false).Steps);
    }

    [Fact]
    public void WhatItTakesFromAnotherPlanIsAsked()
    {
        var use = Begin();
        CrossUse glazenuts = new() { Target = Glazenut, Wanted = 6, StartedAt = now, Paused = true, Route = new() { [Glazenut] = new(Krakka, Cabbage, [Glazenut]) }, Plantings = [new() { Step = 1, Home = hanami.Id, One = Krakka, Other = Cabbage, Gives = Glazenut }] };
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
        var use = Begin();
        var offers = (uint item) => new SeedOffer(0, 100);
        var before = Course().Change(use, Course().Dates()[0]!, offers);
        Assert.Equal(100, before.Dearest);
        Plant(amberdome);
        Plant(frostlantern);
        now = now.AddDays(6);
        Harvest(amberdome, Mimett, 0);
        var after = Course().Change(use, Course().Dates()[0]!, offers);
        Assert.True(after.Gil > before.Gil);

        // What the player had from the start is no spending.
        use.Had = new() { [Seed(Krakka)] = 4 };
        Assert.Equal(400, after.Gil - Course().Change(use, Course().Dates()[0]!, offers).Gil);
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
        Assert.Equal([Onion, Apricot], read.Route[Onion].Gives.OrderDescending());
        uses[0] = read;
        Assert.Equal(CrossPage.TitleOf(use, Names), CrossPage.TitleOf(read, Names));
        Assert.Equal("Ten Thavnairian Onions", CrossPage.TitleOf(read, Names));
        Course().Renew([], Offer);
        Assert.Contains(read.Plantings, p => p.PlantedAt is null);
    }

    private string? HomeOf(Guid id) => Homes.FirstOrDefault(h => h.Id == id)?.Nickname;
}
