using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What a plan's page says about today and the next stage, and the planting guide for players who plant themselves.</summary>
public partial class CrossUseTests
{
    private PlanToday Today() => new(Use, At(), Names, new(now, Zone));

    // By hand everything is the player's, so what the plan wants there is what there is to plant.
    private IReadOnlyList<PlanTask> Tasks(bool together = false) => Today().Tasks(
        Homes,
        h => TendPlan.For(h.Garden!, false, TendChoices.ByHand, 0, now),
        h => Shares().Wants(Use, h),
        Held,
        i => Shares().Of(Use, i) + Shares().For(Use).Where(g => g.Item == i).Sum(g => g.Missing),
        log,
        together);

    private string[] Says(bool together = false) => [.. Tasks(together).Select(t => $"{t.Title}, {t.Where}: {t.When.Words}")];

    [Fact]
    public void SaysWhatThereIsToDoTodayAndWhatIsDone()
    {
        Begin(crops: true);
        Assert.Equal(["Plant 8 beds for Mimett Gourd Seeds, Amberdome: now", "Plant 6 beds for Royal Kukuru Seeds, Frostlantern: now"], Says());
        Assert.Equal("8 beds for Mimett Gourd Seeds", Tasks()[0].Brief);
        Plant(amberdome);
        Assert.Equal(["Plant 8 beds for Mimett Gourd Seeds, Amberdome: done", "Plant 6 beds for Royal Kukuru Seeds, Frostlantern: now"], Says());
        Plant(frostlantern);
        Assert.All(Tasks(), t => Assert.True(t.Done));

        // The next day the roots are dry in two hours, and the game shows it an hour later at the latest. The rest has more than a day left.
        now = now.AddDays(1).AddHours(-2);
        Assert.Equal(["Water 4 crops, Amberdome: in 3h"], Says());
        Assert.Equal(Tone.Attention, Tasks()[0].When.Tone);

        // Wilting crops say when they die, and the whole patch gets water with them.
        now = now.AddHours(4);
        Assert.Equal(["Water 8 crops, Amberdome: dies in 21h", "Water 6 crops, Frostlantern: in 23h"], Says());
        Assert.Equal(["Water 14 crops, Amberdome and Frostlantern: dies in 21h"], Says(together: true));
        Assert.Equal(Tone.Lost, Tasks()[0].When.Tone);
        amberdome.Garden!.Planters[0].Beds.ForEach(b => b.Water(now));
        Assert.Equal(["Water 8 crops, Amberdome: done", "Water 6 crops, Frostlantern: in 23h"], Says());
    }

    [Fact]
    public void APatchIsPlantedAfterItsHarvest()
    {
        var use = Begin(wanted: 6, crops: true);
        (bags[Seed(Mimett)], bags[Seed(Kukuru)]) = (4, 4);
        Course().Renew([], Offer, Table);
        Plant(amberdome);
        Plant(frostlantern);

        // Ripe crops first, and then what comes into their beds, with what's missing for it.
        now = now.AddDays(5);
        foreach (var bed in amberdome.Garden!.Planters[0].Beds.Concat(frostlantern.Garden!.Planters[0].Beds))
        {
            bed.Water(now);
        }

        now = now.AddDays(2);
        Assert.Contains("Harvest 8 beds, Amberdome: ready", Says());
        bags[Soils.Potting] = 0;
        Harvest(amberdome, Onion, 7);
        var tasks = Tasks();
        Assert.Equal(("Harvest 8 beds", true), (tasks[0].Title, tasks[0].Done));
        var plant = tasks.First(t => t is { Job: TendJob.Plant, Done: false } && t.Homes[0] == amberdome);
        Assert.Equal("Plant 6 Thavnairian Onions", plant.Title);
        Assert.Equal(("needs supplies", Tone.Attention), (plant.When.Words, plant.When.Tone));
        Assert.Equal([(Soils.Potting, 6)], plant.Guide!.Missing(Held));
        Assert.Equal((0, 0, 6), Today().Parts(6));

        bags[Soils.Potting] = 20;
        Plant(amberdome);
        Assert.Equal((0, 6, 0), Today().Parts(0));
        use.Grown = 3;
        Assert.Equal((3, 3, 0), Today().Parts(0));
    }

    [Fact]
    public void TheGuideSaysWhichSeedAndSoilEachBedGets()
    {
        Begin();
        var guide = Tasks()[0].Guide!;
        Assert.Equal("Plant in this order, 1 to 8", guide.Title);
        Assert.Equal(
            [(Seed(Cabbage), "beds 1, 3, 5, 7", 4), (Seed(Krakka), "beds 2, 4, 6, 8", 4), (Soils.Potting, "bed 1", 1), (Soils.Best.Item, "beds 2 to 8", 7)],
            guide.Lines.Select(l => (l.Item, l.Beds, l.Takes)));
        Assert.Empty(guide.Note);
        Assert.Empty(guide.Missing(Held));

        // Marked as done, the plan goes on as if EstateKeeper had seen it.
        guide.Mark(now);
        Shares().Observe(log);
        Assert.Equal(now, Use.Plantings.First(p => p.Home == amberdome.Id).PlantedAt);
        Assert.Equal("Plant 8 beds for Mimett Gourd Seeds, Amberdome: done", Says()[0]);
        Assert.Equal([Soils.Potting, Soils.Best.Item], amberdome.Garden!.Planters[0].Beds.Take(2).Select(b => b.Soil));
        Assert.Equal(0, amberdome.Garden.Planters[0].Beds[0].Beside);
        Assert.Equal(Cabbage, amberdome.Garden.Planters[0].Beds[1].Beside);
    }

    [Fact]
    public void TheNextStageSaysWhatItTakesAndWhatTheHarvestGives()
    {
        Begin();
        Assert.Equal((now, 6), (Today().Next(Held, [])!.From, Today().Next(_ => 0, [])!.Items.Count));
        Plant(amberdome);
        Plant(frostlantern);

        // Onions come next, from the gourds and kukurus that grow now. Those aren't bought.
        var stage = Today().Next(_ => 0, [])!;
        Assert.True(stage.From > now.AddDays(4));
        Assert.NotNull(stage.Items.Single(i => i.Item == Seed(Mimett)).Comes);
        Assert.Null(stage.Items.Single(i => i.Item == Soils.Best.Item).Comes);
        Assert.All(Today().Next(_ => 99, [])!.Items, i => Assert.Equal((i.Need, null), (i.Have, i.Comes)));

        // Those it buys all the same are on the list, and a harvest gives the rest.
        var need = stage.Items.Single(i => i.Item == Seed(Mimett)).Need;
        var two = Today().Next(_ => 0, [(Seed(Mimett), 2, 2)])!.Items.Single(i => i.Item == Seed(Mimett));
        Assert.Equal((need, 0, need - 2, 2), (two.Need, two.Have, two.Grows, two.Gets));
        Assert.NotNull(two.Comes);
        Assert.Equal(0, stage.Items.Single(i => i.Item == Seed(Mimett)).Gets);
    }

    [Fact]
    public void SeedsOfACrossThatIsStillToBePlantedArentBought()
    {
        // A plan that keeps growing has one list for the week: its crosses, and what comes of them right after.
        var use = Begin(crops: true);
        use.Keeps = true;
        var seed = use.Plantings.First(p => !p.Grows).Gives;
        use.Plantings.Add(new() { Step = 9, Home = amberdome.Id, Crop = seed, Gives = seed, Soil = Soils.Potting, Beds = [1, 2], From = now.AddDays(6), To = now.AddDays(12) });
        var item = Today().Next(_ => 0, [])!.Items.Single(i => i.Item == Seed(seed));
        Assert.Equal((0, item.Need), (item.Gets, item.Grows));
        Assert.True(item.Comes > now.AddDays(3));
    }

    [Fact]
    public void BedsThatWereLeftBareComeBeforeTheNextStage()
    {
        // The seeds ran out in the middle of a patch, so one bed of it is still to be planted, today.
        Begin();
        Plant(amberdome);
        Plant(frostlantern);
        var bare = amberdome.Garden!.Planters[0].Beds[2];
        bare.Clear(Start.AddDays(-1));
        now = now.AddHours(1);
        var stage = Today().Next(_ => 0, [])!;
        Assert.Equal(now, stage.From);
        Assert.Equal([(Soils.Best.Item, 1)], stage.Items.Where(i => Soils.Crossing(i.Item) is not null).Select(i => (i.Item, i.Need)));

        // A round broke off right there, and nobody has looked since. It may have been planted, so nothing is bought for it.
        Assert.True(Today().Next(_ => 0, [], b => b == bare)!.From > now.AddDays(1));
    }

    [Fact]
    public void ABedNobodyHasLookedAtSinceIsntBoughtFor()
    {
        Begin();
        var held = amberdome.Garden!.Planters[0].Beds[1];
        int Best(Func<Bed, bool>? holds) => Today().Next(_ => 0, [], holds)!.Items.Single(i => i.Item == Soils.Best.Item).Need;
        Assert.Equal(1, Best(null) - Best(b => b == held));
    }

    [Fact]
    public void SaysWhatComesUpWhenNothingIsToDo()
    {
        Begin();
        Plant(amberdome);
        Plant(frostlantern);
        GardenClock clock = new(now, Zone);
        var week = GardenWeek.Of([.. Homes.Select(h => new HomeGarden(h, new(h.Garden!, now, Zone, Name)))], clock, TendChoices.ByHand);
        var coming = Today().Coming(week);
        Assert.Equal(TendJob.Water, coming[0].Job);
        Assert.StartsWith("Water ", coming[0].Title, StringComparison.Ordinal);
        Assert.Equal("3 Jan", coming[0].When.Words);
        Assert.Contains(coming, t => t.Job == TendJob.Harvest);
        Assert.All(coming, t => Assert.NotEmpty(t.Where));
        Assert.DoesNotContain(coming, t => t.Job == TendJob.Fertilize);

        // Whoever fertilises three times a day comes for that first.
        Use.Feed(FishMeal.Times(3));
        var beds = Homes.SelectMany(h => h.Garden!.Planters).SelectMany(p => p.Beds).Where(b => b.Growing is not null).ToList();
        beds.ForEach(b => b.Fertilize(now));
        var meal = Today().Coming(week)[0];
        Assert.Equal((TendJob.Fertilize, $"Fertilise {beds.Count} crops", clock.Time(now.AddHours(20.0 / 3))), (meal.Job, meal.Title, meal.When.Words));
        Assert.Equal([amberdome, frostlantern], meal.Homes);
    }

    [Theory]
    [InlineData(0, "On track", Tone.Good)]
    [InlineData(3, "three days behind", Tone.Attention)]
    public void SaysHowItGoes(int late, string words, Tone tone)
    {
        var use = Begin();
        now = now.AddDays(late);
        Assert.Equal((words, tone), (Today().Stands.Words, Today().Stands.Tone));
        use.Paused = true;
        Assert.Equal("Paused", Today().Stands.Words);
        use.DoneAt = now;
        Assert.Equal("Completed", Today().Stands.Words);
    }

    [Fact]
    public void CropsFromElsewhereCountWhenThePlayerSaysSo()
    {
        var item = Crops.Find(Onion)!.Item;
        var use = Begin(wanted: 6, crops: true);
        Assert.Equal(0, At().Elsewhere(Held, log, uses));

        // Two bought ones: it asks, and until the player answers they aren't the plan's.
        bags[item] = 2;
        Assert.Equal(2, At().Elsewhere(Held, log, uses));
        Assert.Equal(("Two more Thavnairian Onions", "You got them another way than from this plan. Count them, and the plan grows four more."), Today().Elsewhere(2));
        Assert.Equal((0, 0, 6), Today().Parts(0));

        // Not counted, it only asks about more of them.
        use.NotCounted = 2;
        Assert.Equal(0, At().Elsewhere(Held, log, uses));
        bags[item] = 3;
        Assert.Equal(1, At().Elsewhere(Held, log, uses));
        Assert.Equal("You got it another way than from this plan. Count it, and the plan grows five more.", Today().Elsewhere(1).Text);

        // Counted ones are wanted no more.
        (use.NotCounted, use.Counted) = (0, 3);
        Assert.Equal(0, At().Elsewhere(Held, log, uses));
        Assert.Equal((3, 0, 3), Today().Parts(0));
        Course().Renew([], Offer, Table);
        Assert.Null(use.DoneAt);

        // Never more than are missing, and with the last ones it's done.
        bags[item] = 9;
        Assert.Equal(3, At().Elsewhere(Held, log, uses));
        Assert.EndsWith("Count them, and the plan is complete.", Today().Elsewhere(3).Text, StringComparison.Ordinal);
        use.Counted = 6;
        Course().Renew([], Offer, Table);
        Assert.Equal(now, use.DoneAt);
        Assert.Equal(0, At().Elsewhere(Held, log, uses));
    }

    [Fact]
    public void CropsOfAnotherPlanOrThatWereThereAreNotFromElsewhere()
    {
        var item = Crops.Find(Onion)!.Item;
        bags[item] = 5;
        var use = Begin(wanted: 6, crops: true);
        use.Had[item] = 5;
        Assert.Equal(0, At().Elsewhere(Held, log, uses));
        bags[item] = 7;
        CrossUse other = new() { Target = Onion, Wanted = 4, Crops = true, Grown = 2 };
        Assert.Equal((2, 0), (At().Elsewhere(Held, log, uses), At().Elsewhere(Held, log, [use, other])));

        // Those the plan buys at its end are its own, and seeds are counted as they come.
        use.Strategy.BuysLast = 2;
        Assert.Equal(0, At().Elsewhere(Held, log, uses));
        (use.Strategy.BuysLast, use.Crops) = (0, false);
        Assert.Equal(0, At().Elsewhere(Held, log, uses));
    }

    [Fact]
    public void AnotherCharactersPlanIsOnlyShown()
    {
        CrossUse theirs = new() { Target = Onion, Wanted = 1, Asks = new(), Paused = true, Away = true };
        CrossProgress progress = new(theirs, Homes, now);
        GardenClock clock = new(now, Zone);
        Assert.Equal(new("Another character's plan", Tone.Plain), new PlanToday(theirs, progress, Names, clock).Stands);
        Assert.EndsWith(" · Another character's plan", CrossPage.Now(theirs, progress, clock), StringComparison.Ordinal);
        theirs.DoneAt = now;
        Assert.Equal("Completed", new PlanToday(theirs, progress, Names, clock).Stands.Words);
    }

    [Fact]
    public void CropsThatNothingWasExpectedOfWerePartners()
    {
        CrossPlanting partner = new() { Crop = 65, Beside = 17, Adopted = true, Beds = [1, 3], Alone = [1, 3], PlantedAt = now.AddDays(-5), HarvestedAt = now, Got = 0 };
        CrossSpan span = new(new(), CrossSpanKind.Harvested, [new([partner])], now.AddDays(-5), now);
        Assert.Equal(["Partner crop", "Partner"], CrossCalendar.WordsOf(span, Names, new(now, Zone)));
        (partner.Alone, partner.Got) = ([], 1);
        Assert.Equal("1 of 2", CrossCalendar.WordsOf(span, Names, new(now, Zone))[0]);
    }

    [Fact]
    public void SaysHowThePlayerComesByWhatsMissing()
    {
        var today = new PlanToday(new() { Target = Onion, Wanted = 1 }, new(new() { Target = Onion, Wanted = 1 }, Homes, now), Names, new(now, Zone));
        StageItem four = new(1, 4, 0), have = new(1, 4, 4);
        SeedOffer board = new(0, 900, true, CanGather: true);
        Assert.Equal("Buy 4, about 3,600 gil", today.Source(four, board, 0, null, "Middle La Noscea"));
        Assert.Equal("Gather 4, Middle La Noscea", today.Source(four, board.For(gathers: true), 0, null, "Middle La Noscea"));
        Assert.Equal("Gather 4", today.Source(four, new(0, null, true, CanGather: true), 0, null));
        Assert.Equal(["Gathered for you, Middle La Noscea", "Gathered for you"], new[] { "Middle La Noscea", null }.Select(area => today.Source(four, board.For(gathers: true), 0, null, area, forMe: true)));
        Assert.Equal("Buy 4, about 3,600 gil", today.Source(four, board, 0, null, "Middle La Noscea", forMe: true));
        Assert.Equal("Buy 4, price unknown", today.Source(four, new(), 0, null));

        // Seals only count where nobody sells it for gil.
        Assert.Equal("Get 4, 15 Allied Seals each", today.Source(four, new() { Trade = "15 Allied Seals" }, 0, null));
        Assert.Equal("Buy 4, about 3,600 gil", today.Source(four, board with { Trade = "500 company seals" }, 0, null));
        Assert.Equal(["In your bags", "Owned", "With your retainer Mimiko"], new[] { today.Source(have, board, 4, null), today.Source(have, board, 1, null), today.Source(have, board, 1, "Mimiko") });
        Assert.Equal(["From the next harvest", "From the harvest on 5 Jan"], new[] { now, now.AddDays(3) }.Select(at => today.Source(four with { Grows = 4, Comes = at }, board, 0, null)));
        Assert.Equal("Buy 1, about 900 gil, 3 from harvests", today.Source(four with { Grows = 3, Comes = now }, board, 0, null));
    }

    [Fact]
    public void NothingIsPlantedTodayThatOnlyAComingHarvestGives()
    {
        // Nobody has Krakka Root Seeds or can buy them. The other garden doesn't need any.
        Begin();
        var tasks = Today().Tasks(Homes, _ => [], h => Shares().Wants(Use, h), Held, i => i == Seed(Krakka) ? 3 : 99, log, false);
        Assert.Equal([frostlantern], tasks.Select(t => t.Homes[0]));
        Assert.Equal(2, Tasks().Count);
    }

    [Fact]
    public void DeadCropsAreRemovedBeforeAPatchIsPlantedAgain()
    {
        Begin();
        Plant(amberdome);
        now = now.AddDays(3);
        amberdome.Garden!.Planters[0].Beds.ForEach(b => b.See(BedLook.Dead, null, now));
        Shares().Observe(log);
        Course().Renew([], Offer, Table);
        Assert.Equal(["Remove 8 dead crops, Amberdome: now", "Plant 6 beds for Royal Kukuru Seeds, Frostlantern: now"], Says());
        Assert.Equal(Tone.Lost, Tasks().First(t => t.Job == TendJob.Clear).When.Tone);
        amberdome.Garden.Planters[0].Beds.ForEach(b => b.Clear(now));
        Shares().Observe(log);
        Course().Renew([], Offer, Table);
        Assert.Contains("Plant 8 beds for Mimett Gourd Seeds, Amberdome: now", Says());
    }

    [Fact]
    public void OnceEverythingIsPlantedOnlyTheLastOnesAreLeftToBuy()
    {
        var item = Crops.Find(Onion)!.Item;
        var use = Begin(crops: true);
        use.Plantings.Clear();
        var stage = Today().Next(Held, [(item, 3, 1)])!;
        Assert.Equal((true, now), (stage.Last, stage.From));
        Assert.Equal((item, 3, 2, null), (stage.Items[0].Item, stage.Items[0].Need, stage.Items[0].Have, stage.Items[0].Comes));
        Assert.Null(Today().Next(Held, []));
    }
}
