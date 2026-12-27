using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The Guide: what the player's own gardens could do better, how to garden, and every choice (mock-ups approved by Renomaly, 2026-12-26).</summary>
public class GuideTests
{
    private const int Orange = 11, Cabbage = 9, Fig = 65, Apple = 17, Kukuru = 36, Mimett = 46, Krakka = 49, Onion = 50, Oldrose = 70;

    private static readonly DateTimeOffset Now = PlayedGarden.Start;
    private static readonly CropNames Names = new(NameOf, c => $"{NameOf(c)}s", c => $"{NameOf(c)} Seeds");

    private static string NameOf(Crop crop) => crop.Id switch { Onion => "Thavnairian Onion", Orange => "La Noscean Orange", Krakka => "Krakka Root", _ => $"Crop {crop.Id}" };

    private static string ItemName(uint item) => item switch { GrowPage.DeluxePatch => "Deluxe Garden Patch", TendPlan.Fertilizer => "Fish Meal", _ => $"Item {item}" };

    private static Crop Of(int crop) => Crops.Find(crop)!;

    private static Estate Home(string name, params PlanterKind[] kinds) => PlayedGarden.Home(name, kinds);

    private static IEnumerable<Bed> Beds(Estate home) => home.Garden!.Planters.SelectMany(p => p.Beds);

    private static AdviceFacts Facts(IReadOnlyCollection<Estate> homes, IReadOnlyCollection<CrossUse>? uses = null, HarvestLog? log = null, DateTimeOffset? at = null) =>
        new(homes, new CrossShares([.. uses ?? []], homes, _ => 0, at ?? Now, log), GardenSpace.Of(homes, log, at ?? Now), at ?? Now) { PatchGil = 48_000, MealGil = 21, RemindsOfHarvest = true };

    private static IReadOnlyList<GardenAdvice> Weighed(AdviceFacts facts, Func<CrossUse, IReadOnlyList<CrossPatch>, CrossGain?>? gain = null) =>
        GardenAdvices.Weigh(GardenAdvices.Find(facts), gain ?? ((_, _) => null), facts.Space.Share);

    // Plants a bed and waters it, some days ago.
    private static void Plant(Bed bed, int crop, double daysAgo, double wateredDaysAgo = 0)
    {
        bed.Plant(Of(crop), Soils.Potting, Now.AddDays(-daysAgo));
        bed.Water(Now.AddDays(-wateredDaysAgo));
    }

    // Harvests a bed over and over for a month. Each crop waits that long once it's ripe.
    private static HarvestLog Harvested(Estate home, int crop, double waits, double days = 32)
    {
        HarvestLog log = new();
        foreach (var planter in home.Garden!.Planters)
        {
            foreach (var bed in planter.Beds)
            {
                var planted = Now.AddDays(-days);
                bed.Clear(planted.AddHours(-1));
                while (planted.AddHours(Of(crop).GrowHours).AddDays(waits) is var at && at < Now)
                {
                    bed.Plant(Of(crop), Soils.Potting, planted);
                    bed.Water(planted.AddHours(Of(crop).GrowHours - 1));
                    log.Add(home.Id, planter, bed, 9, 0, at);
                    bed.Clear(at);
                    planted = at;
                }

                bed.Plant(Of(crop), Soils.Potting, planted);
                bed.Water(planted < Now.AddHours(-1) ? Now.AddHours(-1) : planted);
            }
        }

        return log;
    }

    [Fact]
    public void ABedThatNothingGrewInCountsAsUnused()
    {
        var home = Home("Hanami House", PlanterKind.Round);
        foreach (var bed in Beds(home))
        {
            bed.Clear(Now.AddDays(-40));
        }

        var space = Assert.Single(GardenSpace.Of([home], null, Now).Homes);
        Assert.Equal((4, 0, 0.0), (space.Beds, space.Pots, space.Share));
        Assert.Equal(GardenSpace.DaysAtMost, GardenSpace.Of([home], null, Now).Days);
        Assert.Equal("4 beds", GuidePage.Has(space));
        Assert.Equal("0%", GuidePage.Percent(space.Share));
    }

    [Fact]
    public void AHomeSaysNothingBeforeItsBedsWereKnownForAFewDays()
    {
        var home = Home("Hanami House", PlanterKind.Round);
        foreach (var bed in Beds(home))
        {
            bed.Clear(Now.AddDays(-2));
        }

        Assert.Empty(GardenSpace.Of([home], null, Now).Homes);
        Assert.Equal(0, GardenSpace.Of([home], null, Now).Share);
    }

    [Theory]
    [InlineData(0, 0.97, 1)]
    [InlineData(2, 0.59, 0.61)]
    public void ACropThatWaitsRipeLeavesItsBedUnused(double waits, double least, double most)
    {
        var home = Home("Amberdome", PlanterKind.Deluxe);
        var log = Harvested(home, Krakka, waits);
        var space = Assert.Single(GardenSpace.Of([home], log, Now).Homes);
        Assert.InRange(space.Share, least, most);
        Assert.InRange(space.Wait.TotalDays, waits - 0.4, waits + 0.1);
    }

    [Fact]
    public void OneThatWasRemovedOrDiedCountsForAsLongAsItGrew()
    {
        var home = Home("Kai", PlanterKind.Flowerpot);
        var bed = Beds(home).Single();
        bed.Clear(Now.AddDays(-20));
        bed.Plant(Of(Krakka), Soils.Potting, Now.AddDays(-20));
        bed.Clear(Now.AddDays(-18));
        var space = Assert.Single(GardenSpace.Of([home], null, Now).Homes);
        Assert.Equal(0.1, space.Share, 2);
        Assert.Equal("1 flowerpot", GuidePage.Has(space));
    }

    [Fact]
    public void EmptyBedsAreSuggestedAfterTwoDays()
    {
        // Two of them were in use until now.
        var home = Home("Hanami House", PlanterKind.Round);
        var used = Beds(home).Take(2).ToList();
        used.ForEach(b => Plant(b, Orange, 1));
        Assert.Empty(Weighed(Facts([home])));
        Assert.Equal(2, Assert.Single(Weighed(Facts([home], at: Now.AddDays(1.5)))).Count);

        used.ForEach(b => b.Clear(Now.AddDays(-1)));
        var later = Now.AddDays(1.5);
        var advice = Assert.Single(Weighed(Facts([home], at: later)));
        Assert.Equal((AdviceKind.Beds, 4, 2, true), (advice.Kind, advice.Count, advice.Days, advice.Whole));
        var says = GuidePage.Says(advice, Names, ItemName);
        Assert.Equal("Use the four empty beds in Hanami House", says.Title);
        Assert.Equal("Nothing has grown there for two days. A growing plan finds a crop for them, with its seeds and soil.", says.Why);
        Assert.Equal(("4 more beds", "Create growing plan"), (says.Gain, says.Does));
    }

    [Fact]
    public void AGardenWhereNothingGrowsIsSuggestedAtOnce()
    {
        var home = Home("Hanami House", PlanterKind.Deluxe);
        foreach (var bed in Beds(home))
        {
            bed.EmptySince = Now;
        }

        var advice = Assert.Single(Weighed(Facts([home])));
        Assert.Equal((AdviceKind.Beds, 8, 0, true), (advice.Kind, advice.Count, advice.Days, advice.Whole));
        Assert.StartsWith("Nothing grows there now. A growing plan", GuidePage.Says(advice, Names, ItemName).Why, StringComparison.Ordinal);

        // A flowerpot in use doesn't change that for the patch.
        home.Garden!.Planter(PlanterKind.Flowerpot, 1);
        Plant(Beds(home).Last(), Orange, 1);
        Assert.StartsWith("They're empty. A growing plan", GuidePage.Says(Assert.Single(Weighed(Facts([home]))), Names, ItemName).Why, StringComparison.Ordinal);
    }

    [Fact]
    public void WhoeverHasJustBegunIsHelpedOnAtOnce()
    {
        // Seven of eight beds are still empty (DalamudQA on PR 165), and so it stays while most of them are.
        var home = Home("Hanami House", PlanterKind.Deluxe);
        foreach (var bed in Beds(home))
        {
            bed.EmptySince = Now;
        }

        for (var planted = 1; planted <= 3; planted++)
        {
            Plant(Beds(home).ElementAt(planted - 1), Orange, 0);
            var advice = Assert.Single(Weighed(Facts([home])));
            Assert.Equal((AdviceKind.Beds, 8 - planted, 0, false), (advice.Kind, advice.Count, advice.Days, advice.Whole));
        }

        var says = GuidePage.Says(Assert.Single(Weighed(Facts([home]))), Names, ItemName);
        Assert.Equal(("Use the five empty beds in Hanami House", "They're empty. A growing plan finds a crop for them, with its seeds and soil."), (says.Title, says.Why));

        // With half of them in use, the others have their two days.
        Plant(Beds(home).ElementAt(3), Orange, 0);
        Assert.Empty(Weighed(Facts([home])));
        Assert.Equal(4, Assert.Single(Weighed(Facts([home], at: Now.AddDays(2)))).Count);
    }

    [Fact]
    public void BedsThatGetACropAnywayAreNotSuggested()
    {
        var home = Home("Hanami House", PlanterKind.Round);
        home.Garden!.FreeBedsGet = Orange;
        Assert.Empty(Weighed(Facts([home], at: Now.AddDays(10))));
    }

    [Fact]
    public void BedsThatEstateKeeperMayNotPlantAreNotSuggested()
    {
        var home = Home("Hanami House", PlanterKind.Round);
        Assert.Empty(Weighed(Facts([home], at: Now.AddDays(10)) with { Plants = _ => false }));
    }

    [Fact]
    public void AnEmptyFlowerpotIsSuggestedByItself()
    {
        var home = Home("Kai", PlanterKind.Flowerpot, PlanterKind.Flowerpot);
        Plant(Beds(home).First(), Orange, 1);
        var advice = Assert.Single(Weighed(Facts([home], at: Now.AddDays(4))));
        var says = GuidePage.Says(advice, Names, ItemName);
        Assert.Equal((AdviceKind.Pots, 1), (advice.Kind, advice.Count));
        Assert.Equal("Use the empty flowerpot in Kai", says.Title);
        Assert.StartsWith("It's been empty for five days.", says.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherGardenHelpsAPlanThatHasFewBeds()
    {
        var (first, spare) = (Home("Amberdome", PlanterKind.Round), Home("Hanami House", PlanterKind.Deluxe));
        CrossTable table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru)]);
        PlayedGarden garden = new([first, spare], table, [], 1);
        CrossAim aim = new(Onion, 10, Crops: true);
        var way = CrossWays.Of(garden.Course().Asking(table, aim, CrossPatch.Of([first], Now), i => i == Of(Onion).Seed || i == Of(Onion).Item ? new(0, 120_000) : new(0, 1_000, true))).Best!;
        var use = garden.Begin(aim, way.Strategy.Copy(), more: u => u.Limits = new() { Gil = long.MaxValue, Each = long.MaxValue, Homes = [first.Id], DoneBy = Now.AddDays(400) });
        use.Strategy.Homes = [first.Id];
        Assert.DoesNotContain(spare.Id, use.Limits!.Homes);
        Assert.True(use.Limits.Known);
        var course = garden.Course();
        var at = Now.AddDays(3);
        var facts = Facts([first, spare], garden.Uses, at: at) with { PatchesAt = course.PatchesAt };
        var advice = Weighed(facts, course.GainOf).First(a => a.Kind == AdviceKind.Beds && a.Home == spare);
        Assert.Equal(use, advice.Use);
        Assert.True(advice.Gain!.Days > 10, $"{advice.Gain.Days:0.0} days");
        var says = GuidePage.Says(advice, Names, ItemName);
        Assert.Contains("Your plan for ten Thavnairian Onions can cross seeds in them too.", says.Why, StringComparison.Ordinal);
        Assert.Equal(("Add them to the plan", "for your onions"), (says.Does, says.Of[^1]));
        Assert.EndsWith(" days sooner", says.Gain, StringComparison.Ordinal);

        // It does what the button says.
        use.AlsoIn(spare.Id);
        Assert.Contains(spare.Id, use.Limits.Homes);
        Assert.Contains(spare.Id, use.Strategy.Homes);
        Assert.DoesNotContain(Weighed(Facts([first, spare], garden.Uses, at: at) with { PatchesAt = garden.Course().PatchesAt }, garden.Course().GainOf), a => a.Use is not null && a.Home == spare);
    }

    [Fact]
    public void AYardWithRoomForAPatchIsSuggestedToSomeoneWhoUsesTheirBeds()
    {
        var home = Home("Violet Rest", PlanterKind.Round);
        var log = Harvested(home, Krakka, 0);
        home.Garden!.YardSeenAt = Now;
        var facts = Facts([home], log: log) with { SizeOf = _ => PlotSize.Medium };
        var advice = Assert.Single(Weighed(facts));
        var says = GuidePage.Says(advice, Names, ItemName);
        Assert.Equal("Place another garden patch at Violet Rest", says.Title);
        Assert.Equal("A medium house has room for two, and yours has one. A Deluxe Garden Patch adds eight beds for 48,000 gil.", says.Why);
        Assert.Equal(("8 more beds", "Add one to Shopping"), (says.Gain, says.Does));
        Assert.Equal(2, Assert.Single(advice.Patches).Number);

        // When the house is full, a larger patch can still take the place of the one that's there.
        Assert.Equal(AdviceKind.Larger, Assert.Single(Weighed(facts with { SizeOf = _ => PlotSize.Small })).Kind);

        // Not when nobody saw the whole yard, one is stored or on its way, or it belongs to the Free Company.
        Assert.Empty(Weighed(facts with { SizeOf = _ => null }));
        Assert.Empty(Weighed(facts with { PatchComes = true }));
        home.Kind = EstateKind.FreeCompanyHouse;
        Assert.Empty(Weighed(facts));
        home.Kind = EstateKind.PersonalHouse;
        home.Garden.YardSeenAt = null;
        Assert.Empty(Weighed(facts));
    }

    [Theory]
    [InlineData(PlanterKind.Round, 4, "round", 20)]
    [InlineData(PlanterKind.Oblong, 6, "oblong", 4)]
    public void AFullYardWithASmallPatchGetsALargerOne(PlanterKind kind, int beds, string called, int sooner)
    {
        var home = Home("Violet Rest", kind);
        home.Garden!.YardSeenAt = Now;
        CrossTable table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru)]);
        PlayedGarden garden = new([home], table, [], 1);
        CrossAim aim = new(Onion, 10, Crops: true);
        var way = CrossWays.Of(garden.Course().Asking(table, aim, CrossPatch.Of([home], Now), i => i == Of(Onion).Seed || i == Of(Onion).Item ? new(0, 120_000) : new(0, 1_000, true))).Best!;
        var use = garden.Begin(aim, way.Strategy.Copy(), more: u => u.Limits = new() { Gil = long.MaxValue, Each = long.MaxValue, Homes = [home.Id], DoneBy = Now.AddDays(400) });
        use.DayWorth = 5_000;
        foreach (var bed in Beds(home))
        {
            Plant(bed, bed.Number % 2 == 0 ? Krakka : Cabbage, 1);
        }

        var facts = Facts([home], garden.Uses) with { SizeOf = _ => PlotSize.Small };
        var advice = Assert.Single(Weighed(facts, garden.Course().GainOf));
        Assert.Equal((AdviceKind.Larger, use, 8 - beds), (advice.Kind, advice.Use, advice.Count));
        Assert.True(advice.Gain!.Days >= sooner, $"{advice.Gain.Days:0.0} days");
        var says = GuidePage.Says(advice, Names, ItemName);
        Assert.Equal(($"Replace the {called} patch at Violet Rest", "Add one to Shopping"), (says.Title, says.Does));
        Assert.StartsWith($"A small house has room for one patch. A Deluxe Garden Patch has eight beds instead of {Core.Dashboard.HeaderWords.Spelled(beds)} and costs 48,000 gil. Swap them once the crops there are harvested, in about", says.Why, StringComparison.Ordinal);
        Assert.EndsWith(" days sooner", says.Gain, StringComparison.Ordinal);

        // A plan that's in no hurry doesn't gain what it costs. Once the player has the patch, that's no question any more.
        use.DayWorth = 500;
        Assert.DoesNotContain(Weighed(facts, garden.Course().GainOf), a => a.Use is not null);
        var has = facts with { PatchComes = true, PatchFor = _ => true };
        advice = Assert.Single(Weighed(has, garden.Course().GainOf));
        says = GuidePage.Says(advice, Names, ItemName);
        Assert.Equal(($"Swap the {called} patch at Violet Rest", "How to swap it", true), (says.Title, says.Does, says.Gain.EndsWith(" days sooner", StringComparison.Ordinal)));
        Assert.StartsWith($"Your Deluxe Garden Patch is in your bags, with eight beds instead of {Core.Dashboard.HeaderWords.Spelled(beds)}. Swap them once", says.Why, StringComparison.Ordinal);

        // Not while it's still on a shopping list, in the storeroom, or when there's room for both.
        Assert.Empty(Weighed(facts with { PatchComes = true }, garden.Course().GainOf));
        Assert.Null(GardenAdvices.LargerFor(has with { SizeOf = _ => PlotSize.Medium }, home));
        Assert.Null(GardenAdvices.LargerFor(has with { SizeOf = _ => null }, home));
        home.Garden.Stored.Add(new() { Kind = PlanterKind.Deluxe, Number = 2 });
        Assert.Null(GardenAdvices.LargerFor(has, home));
        home.Garden.Stored.Clear();
        home.Kind = EstateKind.FreeCompanyHouse;
        Assert.Null(GardenAdvices.LargerFor(has, home));
    }

    [Fact]
    public void WithoutAPlanOnlyARoundPatchIsReplaced()
    {
        var home = Home("Violet Rest", PlanterKind.Oblong);
        home.Garden!.YardSeenAt = Now;
        var facts = Facts([home], log: Harvested(home, Krakka, 0)) with { SizeOf = _ => PlotSize.Small };
        Assert.Empty(Weighed(facts));
        var round = Home("Violet Rest", PlanterKind.Round);
        round.Garden!.YardSeenAt = Now;
        facts = Facts([round], log: Harvested(round, Krakka, 0)) with { SizeOf = _ => PlotSize.Small };
        var says = GuidePage.Says(Assert.Single(Weighed(facts)), Names, ItemName);
        Assert.Equal(("Replace the round patch at Violet Rest", "4 more beds"), (says.Title, says.Gain));
        Assert.Equal("A Deluxe Garden Patch has eight beds instead of four and costs 48,000 gil.", says.Brief);
    }

    [Fact]
    public void TheGardensPageSaysWhenToSwapThePatch()
    {
        var home = Home("Violet Rest", PlanterKind.Round);
        home.Garden!.YardSeenAt = Now;
        GardenClock clock = new(Now, TimeZoneInfo.Utc);
        (string Title, string Text) Swap() => GuidePage.Swap(GardenAdvices.LargerFor(Facts([home]) with { SizeOf = _ => PlotSize.Small, PatchFor = _ => true }, home)!, clock, ItemName);
        Assert.Equal(("Time to swap the patch", "Your Deluxe Garden Patch is in your bags. Nothing grows in the round one."), Swap());
        foreach (var bed in Beds(home))
        {
            Plant(bed, Krakka, 1);
        }

        var ready = Beds(home).Max(b => b.ReadyAt)!.Value;
        Assert.Equal(($"Swap the patch on {clock.Date(ready)}", "Your Deluxe Garden Patch is in your bags. All crops in the round one are ready then, so none are lost."), Swap());
        foreach (var bed in Beds(home))
        {
            bed.See(BedLook.Ready, Of(Krakka), Now);
        }

        Assert.Equal(("Time to swap the patch", "Your Deluxe Garden Patch is in your bags. Harvest the round one first."), Swap());
        Beds(home).First().ReadyAt = null;
        Assert.Equal("Swap the patch after the next harvest", Swap().Title);
    }

    [Fact]
    public void APatchIsNoHelpToSomeoneWhoLeavesTheirBedsEmpty()
    {
        var home = Home("Violet Rest", PlanterKind.Round);
        home.Garden!.YardSeenAt = Now;
        var facts = Facts([home], at: Now.AddDays(10)) with { SizeOf = _ => PlotSize.Large };
        Assert.Equal(AdviceKind.Beds, Assert.Single(Weighed(facts)).Kind);
    }

    [Fact]
    public void RipeCropsThatWaitAreSuggestedOnlyWithoutAReminder()
    {
        var home = Home("Amberdome", PlanterKind.Deluxe);
        var log = Harvested(home, Krakka, 2);
        Assert.Empty(Weighed(Facts([home], log: log)));
        var advice = Assert.Single(Weighed(Facts([home], log: log) with { RemindsOfHarvest = false }));
        var says = GuidePage.Says(advice, Names, ItemName);
        Assert.Equal(("Harvest sooner", "Turn on the reminder"), (says.Title, says.Does));
        Assert.StartsWith("Ripe crops in Amberdome waited two days on average", says.Why, StringComparison.Ordinal);
        Assert.EndsWith("more harvests", says.Gain, StringComparison.Ordinal);

        // One garden's own switch counts as well.
        home.Garden!.NoReminders = true;
        Assert.Single(Weighed(Facts([home], log: log)));

        // Someone who comes by every day doesn't need it.
        Assert.Empty(Weighed(Facts([home], log: Harvested(home, Krakka, 0.4)) with { RemindsOfHarvest = false }));
    }

    [Fact]
    public void FlowersThatWaitAreNoHarvestsLost()
    {
        var home = Home("Kai", PlanterKind.Flowerpot, PlanterKind.Flowerpot);
        Assert.Empty(Weighed(Facts([home], log: Harvested(home, Oldrose, 3)) with { RemindsOfHarvest = false }));
    }

    [Fact]
    public void FertilisingIsSuggestedWhileAutomaticGardeningLeavesItOut()
    {
        var home = Home("Frostlantern", PlanterKind.Oblong);
        foreach (var bed in Beds(home))
        {
            Plant(bed, Onion, 1);
        }

        Assert.Empty(Weighed(Facts([home])));
        var facts = Facts([home]) with { SkipsFertiliser = true };
        var says = GuidePage.Says(Assert.Single(Weighed(facts)), Names, ItemName);
        Assert.Equal(("Fertilise when you water", "12 hours sooner", "Turn on Fertilise"), (says.Title, says.Gain, says.Does));
        Assert.Equal("Six crops are growing. One Fish Meal for each, once a day, costs about 130 gil a day at the Material Supplier in your district.", says.Why);
        Assert.Equal("for your onions", says.Of[^1]);

        // One that EstateKeeper leaves alone gets none.
        home.Garden!.Rule = TendRule.OnlyWater;
        Assert.Empty(Weighed(facts));
    }

    [Fact]
    public void EachSuggestionIsRememberedByItsKindAndHome()
    {
        var (one, other) = (Home("Hanami House", PlanterKind.Round), Home("Kai", PlanterKind.Round));
        var keys = Weighed(Facts([one, other], at: Now.AddDays(4))).Select(a => a.Key).ToList();
        Assert.Equal(2, keys.Distinct().Count());
        Assert.All(keys, k => Assert.StartsWith("Beds-", k, StringComparison.Ordinal));
    }

    [Fact]
    public void AChoiceSaysWhatItMeansForTheGardensThereAre()
    {
        var home = Home("Frostlantern", PlanterKind.Oblong);
        foreach (var (bed, n) in Beds(home).Select((b, n) => (b, n)))
        {
            Plant(bed, n % 2 == 0 ? Onion : Orange, 1);
        }

        var facts = Facts([home]);
        Assert.Equal("Six crops are growing. Each round would use 6 Fish Meal, about 130 gil. With one round a day Thavnairian Onions are ready about 12 hours sooner, and La Noscean Oranges about 3 hours.",
            GuidePage.ForYou(GardenChoice.Fertilise, facts, on: false, Names, ItemName)!.Value.Words);
        Assert.Equal("Suggested for you: on", GuidePage.ForYou(GardenChoice.Fertilise, facts, on: false, Names, ItemName)!.Value.Title);
        Assert.Equal("For your gardens", GuidePage.ForYou(GardenChoice.Fertilise, facts, on: true, Names, ItemName)!.Value.Title);
        Assert.Equal("Thavnairian Onions grow in your gardens. They need water every 24 hours.", GuidePage.ForYou(GardenChoice.BeforeWilting, facts, on: false, Names, ItemName)!.Value.Words);
        Assert.Equal("Your largest garden holds six crops. Without this, each of them has a reminder of its own.", GuidePage.ForYou(GardenChoice.OnePerGarden, facts, on: true, Names, ItemName)!.Value.Words);
        Assert.Null(GuidePage.ForYou(GardenChoice.EmptyBeds, facts, on: false, Names, ItemName));
        Assert.Null(GuidePage.ForYou(GardenChoice.Ready, facts, on: false, Names, ItemName));
        Assert.Null(GuidePage.ForYou(GardenChoice.Limit, facts, on: false, Names, ItemName));

        var log = Harvested(home, Krakka, 2);
        Assert.Equal(("Suggested for you: on", "Your ripe crops waited two days on average in the last 30 days."), GuidePage.ForYou(GardenChoice.Ready, Facts([home], log: log), on: false, Names, ItemName));
    }

    [Fact]
    public void EveryChoiceIsExplainedOnce()
    {
        Assert.Equal(Enum.GetValues<GardenChoice>(), GuideChoices.All.Select(c => c.Id).Order());
        Assert.Equal(GuideChoices.All.Count, GuideChoices.All.Select(c => c.Id).Distinct().Count());

        // They're shown part by part.
        Assert.Equal(GuideChoices.All.Select(c => c.Part), GuideChoices.All.Select(c => c.Part).Order());
        Assert.All(GuideChoices.All, c =>
        {
            Assert.NotEmpty(c.Name);
            Assert.NotEmpty(c.Brief);
            Assert.NotEmpty(c.Does);
            Assert.True(c.Options.Count > 0 || c.Worth.Length > 0, $"{c.Name} says neither when it helps nor what there is to choose");
            Assert.All(c.Says, s => Assert.EndsWith(".", s.Words, StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("", 30)]
    [InlineData("soil", 4)]
    [InlineData("FISH meal", 2)]
    [InlineData("nonsense", 0)]
    public void ChoicesAreFoundByTheirWords(string search, int least)
    {
        var found = GuideChoices.Find(search);
        Assert.True(least == 0 ? found.Count == 0 : found.Count >= least, $"{found.Count} found");
    }

    [Fact]
    public void TheTopicsStartWithTheFirstGarden()
    {
        var topics = GuideTopics.All(Names, 127_000);
        Assert.Equal(["first", "patches", "watering", "soils", "flowerpots", "fertiliser", "crossbreeding", "growing"], topics.Select(t => t.Name));
        Assert.All(topics, t => Assert.NotEmpty(t.Blocks));
        Assert.All(topics.SelectMany(t => t.Blocks).OfType<GuideTable>(), t =>
        {
            Assert.Equal(1, t.Shares.Sum(), 3);
            Assert.True(t.Columns.Count == 0 || t.Columns.Count == t.Shares.Count);
            Assert.All(t.Rows, r => Assert.Equal(t.Shares.Count, r.Cells.Length));
        });
    }

    [Fact]
    public void WhatTheTopicsSayFitsTheCrops()
    {
        var topics = GuideTopics.All(Names, null).ToDictionary(t => t.Name);
        var patch = Assert.Single(topics["crossbreeding"].Blocks.OfType<GuidePatch>());
        Assert.Contains(patch.Gives.Id, CrossTable.Known.Of(patch.One.Id, patch.Other.Id)!.Gives);
        Assert.Equal(7, patch.Beds);
        Assert.InRange(patch.Chance, 0.44, 0.45);

        // The amounts of the watering table are those of the crops themselves: 15, 10 and 40.
        var water = string.Join(" ", topics["watering"].Blocks.OfType<GuideTable>().SelectMany(t => t.Rows).SelectMany(r => r.Cells));
        Assert.Equal((15, 10, 40), (Crops.All.Count(c => c.WiltHours == 24), Crops.All.Count(c => c.WiltHours == 36), Crops.All.Count(c => c.WiltHours == 48)));
        Assert.Contains("11 others", water, StringComparison.Ordinal);
        Assert.Contains("7 others", water, StringComparison.Ordinal);
        Assert.Contains("40 crops", water, StringComparison.Ordinal);

        // How much sooner a crop is ready comes from the same sum as the plans'.
        Assert.Equal(3.5, GardenAdvices.SoonerBy(Of(Orange), CrossFeeding.Daily), 0.3);
        Assert.Equal(12, GardenAdvices.SoonerBy(Of(Onion), CrossFeeding.Daily), 0.5);
    }

    [Fact]
    public void OnlyBedsThatWereLookedAtAreInGoodUse()
    {
        Assert.Contains("doesn't know a garden of yours", GuidePage.Nothing([new Estate()]), StringComparison.Ordinal);
        var used = Home("Known", PlanterKind.Round);
        Assert.Equal("Nothing to suggest right now.", GuidePage.Nothing([used]));
        foreach (var bed in Beds(used))
        {
            Plant(bed, Orange, 1);
        }

        Assert.Equal("Nothing to suggest. Your gardens are in good use.", GuidePage.Nothing([used]));

        // Nobody has seen its beds.
        var unseen = new Estate { Garden = new() };
        var patch = unseen.Garden.Planter(PlanterKind.Round, 1);
        Assert.StartsWith("EstateKeeper hasn't seen what grows in your garden yet.", GuidePage.Nothing([unseen]), StringComparison.Ordinal);

        // The game has shown a crop, but not how it's doing.
        patch.Beds[0].Crop = Onion;
        Assert.Contains("how your crops are doing", GuidePage.Nothing([unseen]), StringComparison.Ordinal);

        // The yard was seen, but which crops they are isn't known yet.
        (patch.Beds[0].Crop, unseen.Garden.YardSeenAt) = (0, Now);
        Assert.Contains("how your crops are doing", GuidePage.Nothing([unseen]), StringComparison.Ordinal);

        // Some of them are known.
        patch.Beds[1].Clear(Now);
        Assert.StartsWith("Nothing to suggest so far.", GuidePage.Nothing([unseen]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(0.002, "1%")]
    [InlineData(0.445, "45%")]
    [InlineData(0.736, "74%")]
    [InlineData(0.999, "99%")]
    [InlineData(1, "100%")]
    public void AShareIsNeverRoundedToNothingOrToAll(double share, string says) => Assert.Equal(says, GuidePage.Percent(share));
}
