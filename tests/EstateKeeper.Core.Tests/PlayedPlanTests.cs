using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Plans played from the first seed to the last, with all the luck and bad luck that gardens have.</summary>
public class PlayedPlanTests : PlayedPlans
{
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
    public void AWayThatNeedsNoMoreSeedsGoesOnWithoutTheCross()
    {
        // The cross for kukurus does poorly, and by the time it's doubted there are likely enough of their seeds. That read
        // "Buy the missing seeds: 0 Nymeia Lily Seeds" (DalamudQA on PR 168).
        prices[Seed(Mimett)] = new(0, 30_000);
        prices[Seed(Kukuru)] = new(0, 40_000);
        CrossOption? without = null;
        PlayedGarden? garden = null;
        garden = Garden(2, (pair, soil, gives) => CrossOutlook.Even(pair, soil, gives) * (gives == Kukuru ? 0.25 : 1), use =>
        {
            foreach (var way in use.Fork?.Ways.Where(w => w is { Kind: CrossOnward.Buy, Lacks: 0 }) ?? [])
            {
                var (name, about) = (CrossPage.NameOf(use, way), CrossPage.About(use, way, Names, i => $"{i}", new(garden!.Now, TimeZoneInfo.Utc)));
                Assert.Equal(way.Buys == 0 ? "Go on without this cross" : "Buy the missing seeds", name);
                Assert.StartsWith(way.Buys == 0 ? "You likely have enough Royal Kukuru Seeds. " : $"{way.Buys} Royal Kukuru Seeds. ", about, StringComparison.Ordinal);
                if (way.Buys == 0 && without is null)
                {
                    without = way;
                    var best = use.Fork!.Best;
                    (use.Fork.Best, var stops, use.Fork.Stops) = (CrossOnward.Buy, use.Fork.Stops, false);
                    Assert.EndsWith("Going on without this cross would be better now.", CrossPage.Fork(use, Names).Line, StringComparison.Ordinal);
                    (use.Fork.Best, use.Fork.Stops) = (best, stops);
                    CrossFork.Choose(use, way, garden.Now);
                    break;
                }
            }

            if (use.Fork is { Stops: true } fork)
            {
                CrossFork.Choose(use, fork.Ways.First(w => w.Kind == CrossOnward.Same), garden!.Now);
            }

            CrossLimits.Allow(use);
        });
        garden.Begin(TenOnions, Route());
        garden.Play(300, () => without is not null);
        Assert.NotNull(without);
        Assert.False(garden.Use.Strategy.Crosses.ContainsKey(Kukuru));
        garden.Play(300);
        Assert.NotNull(garden.Use.DoneAt);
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

    [Fact]
    public void APlanThatWaitsForItsLimitAsksForThatBeforeItSuggestsABetterWay()
    {
        // Only the suggestion was shown, with "goes on as before", and the plan waited for weeks (DalamudQA on PR 172).
        var use = new CrossUse { Target = Kukuru, Wanted = 10, Limits = new() { Gil = 360_000 }, Fork = new() { Gives = Mimett, One = Krakka, Other = Kukuru, Tried = 8, Got = 1, Best = CrossOnward.Pair } };
        Assert.False(CrossPage.AsksFirst(use));
        Assert.EndsWith(" The plan goes on as before until you choose.", CrossPage.Fork(use, Names).Text, StringComparison.Ordinal);

        use.Asks = new() { Gil = 463_000 };
        Assert.True(CrossPage.AsksFirst(use));
        Assert.EndsWith(" The plan also needs your OK, and plants nothing new until then.", CrossPage.Fork(use, Names).Text, StringComparison.Ordinal);

        // A cross that has stopped the plan settles both: whichever way is chosen, what it asks for is worked out anew.
        use.Fork.Stops = true;
        Assert.False(CrossPage.AsksFirst(use));
        CrossFork.Choose(use, new CrossOption { Kind = CrossOnward.Same, Strategy = new() }, DateTimeOffset.UnixEpoch);
        Assert.Null(use.Asks);
    }
}
