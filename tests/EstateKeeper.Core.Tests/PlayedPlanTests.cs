using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Plans played from the first seed to the last, with all the luck and bad luck that gardens have.</summary>
public class PlayedPlanTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Tomato = 10, Fig = 65, Kukuru = 36, Apricot = 37, Onion = 50, Dragon = 31, Curiel = 44, Glazenut = 42;

    private static readonly CrossTable Table = new(
    [
        (Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Kukuru, Tomato, Fig), (Onion, Mimett, Kukuru), (Apricot, Mimett, Kukuru), (Onion, Dragon, Curiel), (Glazenut, Glazenut, Apricot),
    ]);

    private static readonly CropNames Names = new(Name, c => $"{Name(c)}s", c => $"{Name(c)} Seeds");
    private static readonly CrossAim TenOnions = new(Onion, 10, Crops: true);

    private readonly Dictionary<uint, SeedOffer> prices = new()
    {
        [Seed(Krakka)] = new(0, 900, true),
        [Seed(Cabbage)] = new(0, 50, true),
        [Seed(Apple)] = new(0, 60, true),
        [Seed(Fig)] = new(0, 700, true),
        [Seed(Tomato)] = new(0, 400, true),
        [Seed(Apricot)] = new(0, 300, true),
        [Seed(Glazenut)] = new(0, 20_000),
        [Soils.Best.Item] = new(0, 1_200),
        [Soils.ForCrossing[1].Item] = new(0, 400, true),
        [Soils.ForCrossing[2].Item] = new(0, 200, true),
        [Soils.Potting] = new(0, 20, true),
        [7763] = new(0, 900),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static string Name(Crop crop) => crop.Id switch { Krakka => "Krakka Root", Cabbage => "Midland Cabbage", Mimett => "Mimett Gourd", Kukuru => "Royal Kukuru", Onion => "Thavnairian Onion", Tomato => "Dzemael Tomato", Apple => "Mirror Apple", Fig => "Old World Fig", _ => $"Crop {crop.Id}" };

    private static CrossStrategy Route() => CrossStrategy.Of(new Dictionary<int, CrossPair> { [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[1], [Onion] = Table.For(Onion).Single(p => p.One == Kukuru) });

    private PlayedGarden Garden(int luck, CrossOdds? really = null, Action<CrossUse>? answers = null) =>
        new([PlayedGarden.Home("Amberdome", PlanterKind.Deluxe), PlayedGarden.Home("Frostlantern", PlanterKind.Oblong)], Table, prices, luck) { Really = really, Answers = answers };

    /// <summary>"The underlying planner should be designed to support custom strategies from the beginning" (Renomaly, 2026-12-26).</summary>
    [Theory]
    [InlineData(CrossLayout.ByTurns, false, 0)]
    [InlineData(CrossLayout.ByTurns, true, 0)]
    [InlineData(CrossLayout.OneStays, false, 2)]
    [InlineData(CrossLayout.OtherStays, true, 0)]
    public void ACustomStrategyIsFollowedToTheEndAndNeverChanged(CrossLayout layout, bool temporary, int buys)
    {
        for (var luck = 0; luck < 6; luck++)
        {
            var strategy = Route();
            (strategy.Name, strategy.Custom, strategy.BuysLast) = ("Mine", true, buys);
            foreach (var rule in strategy.Crosses.Values)
            {
                (rule.Layout, rule.Temporary) = (layout, temporary);
            }

            var key = strategy.Key;
            var garden = Garden(luck);
            garden.Begin(TenOnions, strategy, CrossWayKind.Own);
            garden.Play();
            var use = garden.Use;
            Assert.NotNull(use.DoneAt);
            Assert.Equal((key, "Mine", true), (use.Strategy.Key, use.Strategy.Name, use.Strategy.Custom));
            Assert.True(garden.Held(Crops.Find(Onion)!.Item) >= 10, $"Luck {luck}: {garden.Held(Crops.Find(Onion)!.Item)}");

            // The layout and the temporary seeds are as it says, and every partner that stays is harvested in the end.
            Assert.Equal(temporary, garden.Temporary > 0);
            Assert.Equal(layout != CrossLayout.ByTurns, use.Plantings.Exists(p => p.Stays));
            Assert.All(use.Plantings, p => Assert.NotNull(p.HarvestedAt));
            Assert.All(use.Plantings.Where(p => !p.Grows), p => Assert.True(strategy.Crosses[p.Gives].Crosses(p.Crop, p.Beside)));
        }
    }

    [Theory]
    [InlineData(CrossWayKind.Balanced)]
    [InlineData(CrossWayKind.Cheapest)]
    public void ThePlannersOwnWaysGetThereForAboutWhatTheySay(CrossWayKind kind)
    {
        var ways = CrossWays.Of(Garden(0).Course().Asking(Table, TenOnions, CrossPatch.Of(Homes(), PlayedGarden.Start), i => prices.GetValueOrDefault(i) ?? new()));
        var way = ways[kind];
        List<(double Days, double Gil, double Visits)> went = [];
        for (var luck = 0; luck < 12; luck++)
        {
            var garden = Garden(luck);
            garden.Begin(TenOnions, way.Strategy.Copy(), way.Kind, ways.Day);
            garden.Play();
            Assert.NotNull(garden.Use.DoneAt);
            Assert.True(garden.Held(Crops.Find(Onion)!.Item) >= 10);
            went.Add(((garden.Now - PlayedGarden.Start).TotalDays, garden.Spent, garden.Visits));
        }

        // It learns from each harvest, so it may do better than it said at the start, but hardly worse. The average of a dozen plans
        // is off by 8% as often as not: over 80 of them it was 80 days where 78.5 were promised.
        Assert.InRange(went.Average(w => w.Days), way.Dates!.Days * 0.75, way.Dates.Days * 1.15);
        Assert.InRange(went.Average(w => w.Gil), way.Dates.Spend * 0.75, way.Dates.Spend * 1.15);
        Assert.InRange(went.Average(w => w.Visits), way.Visits * 0.75, way.Visits * 1.15);

        IReadOnlyList<Estate> Homes() => [PlayedGarden.Home("Amberdome", PlanterKind.Deluxe), PlayedGarden.Home("Frostlantern", PlanterKind.Oblong)];
    }

    [Fact]
    public void ACrossThatNeverWorksStopsAfterItsSecondHarvest()
    {
        // Gourds never come out, whatever the list says.
        var garden = Garden(3, (pair, soil, gives) => gives == Mimett ? 0 : CrossOutlook.Even(pair, soil, gives), u => CrossLimits.Allow(u));
        prices[Seed(Mimett)] = new(0, 30_000);
        garden.Begin(TenOnions, Route());
        garden.Play(60, () => garden.Use.Fork is { Stops: true });
        var use = garden.Use;
        var fork = use.Fork!;
        Assert.Equal((Mimett, 0), (fork.Gives, fork.Got));
        Assert.True(fork.Tried >= 10);

        // Two harvests are enough. Another patch may have been planted by then.
        var harvests = use.Plantings.Where(p => p.Gives == Mimett && p.HarvestedAt is not null).GroupBy(p => (p.Home, p.PlantedAt)).Select(g => g.Max(p => p.HarvestedAt!.Value)).Order().ToList();
        Assert.All(use.Plantings.Where(p => p.Gives == Mimett && p.PlantedAt is not null), p => Assert.True(p.PlantedAt < harvests[1]));

        // Nothing more is planted or bought for that cross, and everything else goes on.
        Assert.DoesNotContain(garden.Shares().ToGet, g => g.Item == Seed(Krakka));
        Assert.Contains(garden.Shares().Plans[0].Progress.Later, s => s.Gives == Mimett);
        var plantings = use.Plantings.Count(p => p.PlantedAt is not null && p.Gives == Mimett);
        garden.Play(30);
        Assert.Equal(plantings, garden.Use.Plantings.Count(p => p.PlantedAt is not null && p.Gives == Mimett));

        // Only a gourd that stays for the next kukurus still stands. They wait for seeds that only that cross would give.
        Assert.All(garden.Use.Plantings.Where(p => p is { PlantedAt: not null, Stays: false }), p => Assert.NotNull(p.HarvestedAt));

        // There's no other pair and no other route here. Each way on comes with its own cost and dates from here.
        Assert.Equal([CrossOnward.Buy, CrossOnward.Same], fork.Ways.Select(w => w.Kind).Where(k => k != CrossOnward.Route));
        GardenClock clock = new(garden.Now, TimeZoneInfo.Utc);
        var (title, line, text) = CrossPage.Fork(use, Names);
        Assert.Equal("No Mimett Gourd Seeds yet", title);
        Assert.Equal($"0 of {fork.Tried} crosses gave one. Choose how this plan goes on.", line);
        Assert.StartsWith($"0 of {fork.Tried} crosses gave one. Normally about {Math.Round(fork.Tried * 0.445):0} would have. Planting and buying", text, StringComparison.Ordinal);
        Assert.EndsWith(" · Needs your OK", CrossPage.Now(use, garden.Shares().Plans[0].Progress, clock), StringComparison.Ordinal);
        Assert.Contains("Spent so far: ", CrossPage.Foot(use), StringComparison.Ordinal);
    }

    [Fact]
    public void EachWayOnFromAFailedCrossGetsThere()
    {
        prices[Seed(Mimett)] = new(0, 30_000);
        prices[Seed(Dragon)] = prices[Seed(Curiel)] = new(0, 15_000);
        foreach (var kind in new[] { CrossOnward.Route, CrossOnward.Buy })
        {
            var chosen = 0;
            var garden = Garden(5, (pair, soil, gives) => gives == Mimett ? 0 : CrossOutlook.Even(pair, soil, gives), use =>
            {
                if (use.Fork is { Stops: true } fork && fork.Ways.Find(w => w.Kind == kind) is { Lacks: 0 } way)
                {
                    chosen++;
                    CrossFork.Choose(use, way, PlayedGarden.Start);
                }

                CrossLimits.Allow(use);
            });
            garden.Begin(TenOnions, Route());
            garden.Play(300);
            Assert.True(chosen > 0, $"{kind}");
            Assert.NotNull(garden.Use.DoneAt);
            Assert.True(garden.Held(Crops.Find(Onion)!.Item) + garden.Use.Strategy.BuysLast >= 10);
        }
    }

    [Fact]
    public void FewOrdinaryPlansAreStopped()
    {
        // The cross takes as often as it should. Of a hundred such plans at most seven may be asked about it.
        CrossPatch[] patches = [new(new Estate { Nickname = "Amberdome" }, PlanterKind.Deluxe), new(new Estate { Nickname = "Frostlantern" }, PlanterKind.Oblong)];
        CrossOutlook outlook = new(TenOnions, Route(), patches, CrossOutlook.Even);
        CrossStand stand = new(PlayedGarden.Start, _ => 0, []);
        var stopped = 0;
        for (var luck = 0; luck < 4000; luck++)
        {
            var harvests = outlook.Try(stand, luck)!.Harvests;
            stopped += harvests.Select(h => h.Gives).Distinct().Any(gives =>
            {
                var own = harvests.Where(h => h.Gives == gives).ToList();
                var chance = outlook.Chance(Route().Crosses[gives].One, Route().Crosses[gives].Other, gives);
                return Enumerable.Range(1, own.Count).Any(n => new CrossRecord(n, own.Take(n).Sum(h => h.Tried), own.Take(n).Sum(h => h.Got), chance).Fails);
            }) ? 1 : 0;
        }

        Assert.InRange(stopped, 1, 4000 * 7 / 100);
    }

    [Theory]
    [InlineData(7, 2)]
    [InlineData(5, 2)]
    [InlineData(3, 3)]
    public void AFailingCrossIsNoticedAfterTwoHarvestsOrThreeOfARoundPatch(int crosses, int harvests)
    {
        var seen = Enumerable.Range(1, 9).First(n => new CrossRecord(n, n * crosses, 0, 0.445).Fails);
        Assert.Equal(harvests, seen);
        Assert.False(new CrossRecord(1, 8, 0, 0.89).Doubtful);
        Assert.InRange(new CrossRecord(2, 17, 0, 0.445).Tail, 0.00004, 0.0001);
        Assert.Equal(1, new CrossRecord(2, 14, 14, 0.445).Tail, 6);
    }
}
