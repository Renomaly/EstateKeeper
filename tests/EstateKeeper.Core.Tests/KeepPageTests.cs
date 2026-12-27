using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What the pages say about a plan that keeps growing (mock-ups approved by Renomaly, 2026-12-26), held against gardens that are played.</summary>
public class KeepPageTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Apricot = 37, Onion = 50;

    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru), (Apricot, Mimett, Kukuru)]);
    private static readonly CrossAim Onions = new(Onion, 0, Crops: true) { Keeps = true };
    private static readonly Dictionary<int, string> Called = new() { [Krakka] = "Krakka Root", [Cabbage] = "Midland Cabbage", [Mimett] = "Mimett Gourd", [Apple] = "Mirror Apple", [Fig] = "Old World Fig", [Kukuru] = "Royal Kukuru", [Apricot] = "Apricot", [Onion] = "Thavnairian Onion" };
    private static readonly CropNames Names = new(c => Called[c.Id], c => $"{Called[c.Id]}s", c => $"{Called[c.Id]} Seeds");

    private readonly Dictionary<uint, SeedOffer> prices = new()
    {
        [Seed(Krakka)] = new(0, 3_480, true),
        [Seed(Cabbage)] = new(0, 900, true),
        [Seed(Apple)] = new(0, 700, true),
        [Seed(Fig)] = new(0, 1_500, true),
        [Seed(Onion)] = new(0, 122_000),
        [Soils.Best.Item] = new(0, 1_190),
        [Soils.ForCrossing[1].Item] = new(0, 400, true),
        [Soils.ForCrossing[2].Item] = new(0, 200, true),
        [Soils.Potting] = new(0, 120, true),
        [TendPlan.Fertilizer] = new(0, 21, true),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static GardenClock Clock(DateTimeOffset now) => new(now, TimeZoneInfo.Utc);

    private static IReadOnlyList<Estate> Homes(int pots) =>
        [PlayedGarden.Home("Amberdome", [PlanterKind.Deluxe, .. Enumerable.Repeat(PlanterKind.Flowerpot, pots)]), PlayedGarden.Home("Frostlantern", PlanterKind.Oblong)];

    private (PlayedGarden Garden, CrossChoice Ways, CrossAsking Asked) Garden(int luck = 1, int pots = 2, CrossFeeding feeds = CrossFeeding.None, long purse = long.MaxValue, long? limit = null)
    {
        PlayedGarden garden = new(Homes(pots), Table, prices, luck);
        var asked = garden.Course().Asking(Table, Onions, CrossPatch.Of(garden.Homes, PlayedGarden.Start, pots: pots > 0), i => prices.GetValueOrDefault(i) ?? new(), purse, limit) with { Feeds = feeds };
        return (garden, CrossWays.Of(asked), asked);
    }

    [Theory]
    [InlineData(2.4, "2 to 3 a week")]
    [InlineData(2.95, "3 a week")]
    [InlineData(3.05, "3 a week")]
    [InlineData(1.0, "1 a week")]
    [InlineData(0.6, "2 to 3 a month")]
    [InlineData(0.24, "1 a month")]
    [InlineData(0.1, "5 to 6 a year")]
    [InlineData(0.001, "1 a year")]
    [InlineData(37.6, "38 a week")]
    [InlineData(143, "140 a week")]
    public void ThePaceIsSaidAsAPlayerWouldSayIt(double weekly, string says) => Assert.Equal(says, KeepPage.Pace(weekly));

    // What two months give, as a round number.
    [Theory]
    [InlineData(2.4, 20)]
    [InlineData(0.2, 5)]
    [InlineData(6, 50)]
    [InlineData(400, 999)]
    public void ItOffersToPauseWithWhatTwoMonthsGive(double weekly, int enough) => Assert.Equal(enough, KeepPage.Enough(weekly));

    [Fact]
    public void ANewOneSaysWhenItBeginsToGiveHowManyAndWhatEachCosts()
    {
        var (_, ways, _) = Garden();
        var (way, clock) = (ways.Best!, Clock(PlayedGarden.Start));
        var flow = way.Dates!.Flow!;
        Assert.Equal(("Recommended", "Balances harvest, cost and visits"), (KeepPage.Stands(ways, way).Title, KeepPage.Stands(ways, way).About[0]));
        var figures = KeepPage.Figures(way, clock);
        Assert.Equal(["First harvest", "After that, about", "Cost of each, about"], figures.Select(f => f.Label));
        Assert.Equal(CrossPage.Range(way.Dates, clock), figures[0].Words);
        Assert.Equal(KeepPage.Pace(flow.Weekly), figures[1].Words);
        Assert.Equal(CrossPage.Nearly((long)Math.Round(flow.Each)), figures[2].Words);
        Assert.Matches("^One costs about 127,000 gil on the market board, so each one you grow saves about 1[12]\\d,000\\.$", KeepPage.Why(ways, way, 127_000));
        Assert.Equal("One costs only about 100 gil on the market board. Buying them would be cheaper.", KeepPage.Why(ways, way, 100));
        Assert.Equal("There are none on the market board right now.", KeepPage.Why(ways, way, null));
        Assert.Matches("^Two gardens, a visit (a day|every other day|every \\w+ days)$", KeepPage.About(way));
    }

    [Fact]
    public void EachGardenSaysWhatItsFor()
    {
        var (garden, ways, _) = Garden();
        var way = ways.Best!;
        var jobs = KeepPage.Jobs(way, Names);
        Assert.Equal(garden.Homes.Select(h => h.Id).Order(), jobs.Select(j => j.Home.Id).Order());
        Assert.Equal(14, jobs.Sum(j => j.Beds));
        Assert.All(jobs, j =>
        {
            // What it says there is what mostly grows there. Flowerpots have a line of their own.
            var here = way.Dates!.Growths.Where(g => g.Patch.Home == j.Home && g.Patch.Kind != PlanterKind.Flowerpot).ToList();
            var most = here.GroupBy(g => (g.Gives, g.Grows)).MaxBy(g => g.Sum(p => p.Beds.Count * (p.To - p.From).TotalHours))!.Key;
            Assert.Equal(most.Gives, j.Crop.Id);
            Assert.StartsWith("Crosses for ", j.Says[0], StringComparison.Ordinal);
            Assert.Equal(here.Any(g => g.Grows), j.Says[0].EndsWith(", and grows Thavnairian Onions", StringComparison.Ordinal) || here.Where(g => g.Grows).Sum(g => g.Beds.Count * (g.To - g.From).TotalHours) < 0.15 * here.Sum(g => g.Beds.Count * (g.To - g.From).TotalHours) && here.Any(g => g.Grows));
            Assert.Equal(j.Says.OrderByDescending(s => s.Length), j.Says);
        });
        Assert.Equal("Grow Thavnairian Onions too", KeepPage.Pots(Onions, Names)[0]);
    }

    [Fact]
    public void TheOtherWaysAreHeldAgainstTheRecommendedOne()
    {
        var (_, ways, _) = Garden();
        var clock = Clock(PlayedGarden.Start);
        var others = ways.Shown.Select(s => s.Way).Where(w => !CrossChoice.Same(w, ways.Best)).ToList();
        Assert.NotEmpty(others);
        Assert.All(others, w =>
        {
            Assert.Contains(KeepPage.Stands(ways, w).Title, new[] { "Cheapest", "Most a week" });
            Assert.Matches("^(About as many as with the recommended plan, and |[\\w ]+ a (week|month|year) instead of [\\w ]+, and )each costs about ([\\d,]+ gil (less|more)|the same)\\.$", KeepPage.Why(ways, w, 127_000));
            Assert.Contains("ecommended", Assert.Single(KeepPage.Others(ways, w)), StringComparison.Ordinal);
            Assert.Equal(["First harvest", "Cost of each", "Cost a month"], KeepPage.Compares(w, clock).Select(c => c.Label));
        });
        Assert.Matches("^(Cheaper|More a week)(, or (cheaper|more a week))?$", Assert.Single(KeepPage.Others(ways, ways.Best!)));
    }

    [Fact]
    public void WithoutARecommendationItSaysWhatWouldHelp()
    {
        var (_, limited, _) = Garden(limit: 5_000);
        Assert.Null(limited.Best);
        var way = limited.Shown[0].Way;
        Assert.Equal("None recommended", KeepPage.Stands(limited, way).Title);
        Assert.Matches("^It takes about [\\d,]+ gil a month, and your limit is 5,000\\. It helps to raise the limit\\.$", KeepPage.Why(limited, way, 127_000));
        var (_, poor, _) = Garden(purse: 4_000);
        Assert.Matches("^It takes about [\\d,]+ gil a month, and you have 4,000\\.$", KeepPage.Why(poor, poor.Shown[0].Way, 127_000));
    }

    [Theory]
    [InlineData(9_000, 40_000, 100_000, "Likely about 40,000 in the first month, then about 39,000. The plan asks you before it goes over.", Tone.Plain)]
    public void WhatAMonthTakesIsHeldAgainstTheLimit(double gil, double first, long limit, string says, Tone tone)
    {
        CrossFlow flow = new(2.4, gil, 9) { First = first };
        Assert.Equal(new StatusText(first > flow.Monthly * 1.15 ? says : "Likely about 39,000. The plan asks you before it goes over.", tone), KeepPage.Spends(flow, limit));
        Assert.Equal(new StatusText("Likely about 39,000. That's over the limit, so the plan will soon need your OK.", Tone.Attention), KeepPage.Spends(flow, 30_000));
        flow = flow with { First = 80_000 };
        Assert.Equal(new StatusText("Likely about 80,000 in the first month, then about 39,000. The plan asks you before it goes over.", Tone.Plain), KeepPage.Spends(flow, 90_000));
        Assert.Equal(new StatusText("Likely about 80,000 in the first month, then about 39,000. The first month is over the limit, so the plan will need your OK.", Tone.Attention), KeepPage.Spends(flow, 60_000));
    }

    [Fact]
    public void FertiliserSaysHowManyMoreItGives()
    {
        var (_, none, plain) = Garden();
        var (_, fed, daily) = Garden(feeds: CrossFeeding.Daily);
        Assert.Matches("^With one Fish Meal for each crop at every visit, the plan gives about (as many|\\d+% (more|fewer))(, and each costs about [\\d,]+ gil (more|less))?\\.$", KeepPage.Feeding(none.Best!, CrossWays.Other(plain, none.Best!)!, "Fish Meal"));
        Assert.True(fed.Best!.Meals > 0);
        Assert.Matches("^About [\\d,]+ Fish Meal a week, one for each crop at every visit\\. Without it the plan gives about (as many|\\d+% (more|fewer))(, and each costs about [\\d,]+ gil (more|less))?\\.$", KeepPage.Feeding(fed.Best, CrossWays.Other(daily, fed.Best)!, "Fish Meal"));
    }

    [Fact]
    public void ARunningOneSaysHowItGoesInEveryState()
    {
        CrossUse use = new() { Target = Onion, Crops = true, Keeps = true, Enough = 20, Late = PlayedGarden.Start, StartedAt = PlayedGarden.Start };
        (string, Tone) Says() => (KeepPage.HowItGoes(use).Words, KeepPage.HowItGoes(use).Tone);
        Assert.Equal(("Keeps growing", Tone.Good), Says());
        Assert.Empty(KeepPage.RestsBecause(use, Names));
        use.Full = true;
        Assert.Equal(("Paused at 20", Tone.Plain), Says());
        Assert.Equal("You have 20 Thavnairian Onions or more. The plan goes on once you have fewer.", KeepPage.RestsBecause(use, Names));
        use.Ends = true;
        Assert.Equal(("Finishing", Tone.Plain), Says());
        Assert.Equal("Nothing new is planted. The plan ends once everything is harvested.", KeepPage.RestsBecause(use, Names));
        use.Paused = true;
        Assert.Equal(("Paused", Tone.Plain), Says());
        Assert.Empty(KeepPage.RestsBecause(use, Names));
        use.Asks = new() { Gil = 90_000 };
        Assert.Equal(("Needs your OK", Tone.Attention), Says());
        use.DoneAt = PlayedGarden.Start.AddDays(3);
        Assert.Equal(("Finished", Tone.Good), Says());
        Assert.Empty(KeepPage.RestsBecause(use, Names));
        Assert.Equal("Finished 5 Jan", KeepPage.Now(use, new(use, [], PlayedGarden.Start), after: true, Clock(PlayedGarden.Start)));
        Assert.Equal("Thavnairian Onions", CrossPage.TitleOf(use, Names));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void ItsPageSaysWhatStandsInTheGardensDayByDay(int luck)
    {
        var (garden, ways, _) = Garden(luck);
        garden.Begin(Onions, ways.Best!.Strategy.Copy(), more: u => u.Pots = true);
        DateTimeOffset? promised = null;
        garden.Play(130, () =>
        {
            var (use, clock, progress) = (garden.Use, Clock(garden.Now), garden.Shares().Plans[0].Progress);
            var item = Crops.Find(Onion)!.Item;

            // Each patch and the flowerpots have a line, with the crop that stands there.
            var rows = KeepPage.Patches(use, progress, Names, clock);
            var pots = use.Plantings.Exists(p => p.Patch < 0);
            Assert.Equal(pots ? ["Amberdome", "Frostlantern", "Flowerpots"] : ["Amberdome", "Frostlantern"], rows.Select(r => r.Name));
            var growing = garden.Homes.SelectMany(h => h.Garden!.Planters).SelectMany(p => p.Beds).Count(b => b.Growing?.Id == Onion);
            Assert.Equal(growing, KeepPage.Growing(use, progress));
            var potted = garden.Homes[0].Garden!.Planters.Where(p => p.Kind == PlanterKind.Flowerpot).Count(p => p.Beds[0].Growing is not null);
            Assert.Equal(potted > 0, pots && rows[2].Says == (potted == 1 ? "1 Thavnairian Onion" : $"{potted} Thavnairian Onions"));

            // The weeks add up to what was harvested in them and what's in the ground.
            var weeks = KeepPage.ByWeek(use, progress, clock);
            Assert.Equal(KeepPage.Weeks, weeks.Count);
            Assert.Equal(growing, weeks.Sum(w => w.Growing));
            Assert.True(weeks.Sum(w => w.Harvested) <= use.Grown);
            if (garden.Now < PlayedGarden.Start.AddDays(70))
            {
                Assert.Equal(use.Grown, weeks.Sum(w => w.Harvested));
            }

            Assert.All(weeks.Where(w => w.Later), w => Assert.Equal(0, w.Harvested));

            // The next harvest is the day the first of them is ripe.
            var next = KeepPage.NextHarvest(use, progress, clock);
            var first = garden.Homes.SelectMany(h => h.Garden!.Planters).SelectMany(p => p.Beds).Where(b => b.Growing?.Id == Onion).Min(b => b.ReadyAt);
            Assert.Equal(first is { } at ? at <= garden.Now ? "Now" : clock.Date(clock.Ripe(at)) : CrossPage.Range(use.Early!.Value + progress.Behind, use.Late!.Value + progress.Behind, clock), next.Words);
            Assert.Equal($"Keeps growing · Next harvest {next.Words}", KeepPage.Now(use, progress, after: false, clock));
            Assert.Equal("Keeps growing · Uses the beds that are left", KeepPage.Now(use, progress, after: true, clock));
            promised ??= use.Late;
            Assert.True(garden.Held(item) >= use.Grown);
            return false;
        });
        Assert.True(garden.Use.Grown > 10);
        Assert.InRange(garden.Log.Latest.Where(h => h.Crops.ContainsKey(Onion)).Min(h => h.At), PlayedGarden.Start.AddDays(15), promised!.Value.AddDays(14));
    }

    // Its steps have no end, so nobody counts them.
    [Fact]
    public void TheWeekAndTheScheduleDoNotCountItsSteps()
    {
        var (garden, ways, _) = Garden();
        garden.Begin(Onions, ways.Best!.Strategy.Copy(), more: u => u.Pots = true);
        var seen = 0;
        garden.Play(40, () =>
        {
            var (use, clock) = (garden.Use, Clock(garden.Now));
            var progress = garden.Shares().Plans[0].Progress;
            var week = GardenWeek.Of([.. garden.Homes.Select(h => new HomeGarden(h, new(h.Garden!, garden.Now, TimeZoneInfo.Utc, Names.One)))], clock, TendChoices.ByHand, progress.Ahead);
            Assert.All(week, d => Assert.Equal(0, d.Step));
            seen += week.Count(d => d.Planned);
            Assert.All(week.SelectMany(d => d.Visits).Where(v => v.Planned), v => Assert.EndsWith("lant", v.Jobs, StringComparison.Ordinal));
            foreach (var span in CrossCalendar.Of([(use, progress)], garden.Homes, garden.Now, past: true).Lanes.SelectMany(l => CrossCalendar.Together(l, TimeSpan.FromDays(30))))
            {
                Assert.DoesNotContain("Step", CrossCalendar.WordsOf(span, Names, clock)[0], StringComparison.Ordinal);
                Assert.NotEqual(CrossSpanKind.IfNeeded, span.Kind);
            }

            return false;
        });
        Assert.True(seen > 10);
    }
}
