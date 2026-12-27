using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Crosses for empty beds beside crops that already grow (Renomaly, 2026-12-26: "Old World Figs already planted in cross plant
/// positions. Other spots empty."), for any crop, and how such beds are harvested and planted without losing a cross.
/// </summary>
public class CrossBesideTests
{
    private const int Fig = 65, SunLemon = 14, Kukuru = 36, Glazenut = 42;

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);
    private static readonly CrossTable Table = CrossTable.Known;
    private static readonly TendChoices All = new(Water: false, Harvest: true, Plant: true, Fertilize: false);

    // How the beds lie: the bed's number in each place, and 0 for none.
    private static readonly Dictionary<PlanterKind, int[][]> Lies = new()
    {
        [PlanterKind.Round] = [[1, 2], [4, 3]],
        [PlanterKind.Oblong] = [[1, 2, 3], [6, 5, 4]],
        [PlanterKind.Deluxe] = [[1, 2, 3], [8, 0, 4], [7, 6, 5]],
    };

    public static TheoryData<PlanterKind> Kinds => [PlanterKind.Round, PlanterKind.Oblong, PlanterKind.Deluxe];

    private static Garden Patch(PlanterKind kind, params (int Bed, int Crop, bool Ripe)[] crops)
    {
        var garden = new Garden();
        var patch = garden.Planter(kind, 1);
        patch.Beds.ForEach(b => b.Clear(Now.AddDays(-9)));
        foreach (var (bed, crop, ripe) in crops)
        {
            var grown = Crops.Find(crop)!;
            patch.Plant(bed, grown, Soils.Best.Item, ripe ? Now - grown.Grows - TimeSpan.FromHours(1) : Now.AddHours(-2));
            patch.Beds[bed - 1].Water(Now.AddHours(-2));
        }

        return garden;
    }

    private static Bed BedOf(Garden garden, int number) => garden.Planters[0].Beds[number - 1];

    private static string Order(IEnumerable<TendStep> steps) => string.Join(" ", steps.Select(s => $"{s.Job.ToString()[0]}{s.Bed.Number}"));

    private static IReadOnlyList<TendStep> Steps(Garden garden, int each = 99) => TendPlan.For(garden, false, All, 0, Now, held: _ => each);

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TheGameLooksRightThenDownThenUpThenLeft(PlanterKind kind)
    {
        var lies = Lies[kind];
        for (var y = 0; y < lies.Length; y++)
        {
            for (var x = 0; x < lies[y].Length; x++)
            {
                if (lies[y][x] == 0)
                {
                    Assert.Empty(CrossBeside.Order(kind, 0));
                    continue;
                }

                int[] beside = [At(x + 1, y), At(x, y + 1), At(x, y - 1), At(x - 1, y)];
                Assert.Equal(beside.Where(b => b != 0), CrossBeside.Order(kind, lies[y][x]));
                Assert.Equal(Garden.Beside(kind, lies[y][x]).Order(), CrossBeside.Order(kind, lies[y][x]).Order());
            }
        }

        Assert.Empty(CrossBeside.Order(PlanterKind.Flowerpot, 1));
        Assert.Empty(CrossBeside.Order(kind, 9));

        int At(int x, int y) => y >= 0 && y < lies.Length && x >= 0 && x < lies[y].Length ? lies[y][x] : 0;
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryKnownPairIsShownFromBothSidesInEveryBed(PlanterKind kind)
    {
        var pairs = Crops.All.SelectMany(one => Crops.All.Where(other => other.Id > one.Id).Select(other => Table.Of(one.Id, other.Id))).OfType<CrossPair>().ToList();
        Assert.Equal(2_795, pairs.Count);
        foreach (var pair in pairs)
        {
            foreach (var (stands, seed) in new[] { (pair.One, pair.Other), (pair.Other, pair.One) })
            {
                for (var bed = 1; bed <= Garden.BedsIn(kind); bed++)
                {
                    foreach (var beside in Garden.Beside(kind, bed))
                    {
                        Assert.Equal((beside, pair), CrossBeside.With(kind, bed, seed, n => n == beside ? stands : 0, Table));
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void OneCropBesideEmptyBedsShowsEverySeedAndEveryResult(PlanterKind kind)
    {
        foreach (var crop in Crops.All.Where(c => !c.PotOnly))
        {
            var garden = Patch(kind, (1, crop.Id, false));
            var results = CrossIdeas.Of(Free(garden), Table, CrossOutlook.Even, _ => new());
            var seeds = Crops.All.Where(c => !c.PotOnly && Table.Of(crop.Id, c.Id) is not null).ToList();
            Assert.Equal(seeds.SelectMany(s => Table.Of(crop.Id, s.Id)!.Gives).Distinct().Order(), results.Select(r => r.Gives.Id).Order());
            foreach (var result in results)
            {
                Assert.Equal(seeds.Where(s => Table.Of(crop.Id, s.Id)!.Gives.Contains(result.Gives.Id)).Select(s => s.Id), result.Seeds.Select(s => s.Crop.Id).Order());

                // Each in the beds beside it, and in no other.
                Assert.All(result.Seeds, s => Assert.Equal(Garden.Beside(kind, 1).Order(), s.Spots.Select(p => p.Bed.Number).Order()));
                Assert.All(result.Seeds, s => Assert.Equal(result.Gives.Id, result.With(s)[0].Id));
                Assert.All(result.Seeds, s => Assert.Equal(Table.Of(crop.Id, s.Crop.Id)!.Gives.Order(), result.With(s).Select(g => g.Id).Order()));
            }
        }
    }

    [Fact]
    public void OldWorldFigsCrossWith76SeedsAndHave19Results()
    {
        var garden = Patch(PlanterKind.Deluxe, (1, Fig, false), (3, Fig, true), (5, Fig, false), (7, Fig, false));
        var results = CrossIdeas.Of(Free(garden), Table, CrossOutlook.Even, _ => new());
        Assert.Equal((19, 76), (results.Count, results.SelectMany(r => r.Seeds).Select(s => s.Crop.Id).Distinct().Count()));
        Assert.All(results.SelectMany(r => r.Seeds), s => Assert.Equal([2, 4, 6, 8], s.Spots.Select(p => p.Bed.Number)));
        Assert.Contains(results.Single(r => r.Gives.Id == Kukuru).Seeds, s => s.Crop.Id == SunLemon);
    }

    [Fact]
    public void OfTwoCropsTheGamesOrderDecides()
    {
        // Bed 2 of a deluxe patch has bed 3 on its right and bed 1 on its left. Both crops give something with the seed.
        var (seed, right, left) = (
            from s in Crops.All
            from r in Crops.All
            from l in Crops.All
            where Table.Of(s.Id, r.Id) is { } one && Table.Of(s.Id, l.Id) is { } other && r != l && !one.Gives.Intersect(other.Gives).Any()
            select (s, r, l)).First();
        var garden = Patch(PlanterKind.Deluxe, (1, left.Id, false), (3, right.Id, true));
        Assert.Equal(right.Id, CrossBeside.Of(garden.Planters[0], BedOf(garden, 2), seed.Id, Table)!.Partner);
        Assert.Equal(left.Id, CrossBeside.Of(garden.Planters[0], BedOf(garden, 8), seed.Id, Table)!.Partner);

        // Each bed counts for its own result.
        var results = CrossIdeas.Of(Free(garden), Table, CrossOutlook.Even, _ => new());
        Assert.Equal([2, 4], results.Single(r => r.Gives.Id == Table.Of(seed.Id, right.Id)!.Gives[0]).Seeds.Single(s => s.Crop == seed).Spots.Select(s => s.Bed.Number));

        // A withered crop is passed over, and so is one that gives nothing with the seed.
        BedOf(garden, 3).See(BedLook.Dead, right, Now);
        Assert.Equal(left.Id, CrossBeside.Of(garden.Planters[0], BedOf(garden, 2), seed.Id, Table)!.Partner);
        var none = Crops.All.First(c => !c.PotOnly && Table.Of(seed.Id, c.Id) is null);
        garden = Patch(PlanterKind.Deluxe, (1, left.Id, false), (3, none.Id, false));
        Assert.Equal(left.Id, CrossBeside.Of(garden.Planters[0], BedOf(garden, 2), seed.Id, Table)!.Partner);
    }

    [Fact]
    public void WhatAPlanNeedsComesFirstAndThenWhatIsWorthTheMost()
    {
        var garden = Patch(PlanterKind.Round, (1, Fig, false));
        var seeds = Crops.All.Where(c => !c.PotOnly && Table.Of(Fig, c.Id)?.Gives.Contains(Kukuru) == true).Take(3).ToList();
        Dictionary<uint, SeedOffer> offers = new()
        {
            [Crops.Find(Kukuru)!.Seed] = new(0, 60_000),
            [seeds[0].Seed] = new(0, 900),
            [seeds[1].Seed] = new(0, 90),
            [seeds[2].Seed] = new(1, 200),
            [Soils.Best.Item] = new(0, 1_100),
        };
        var results = Of();
        Assert.Equal(Kukuru, results[0].Gives.Id);

        // Two beds: one of the third seed is in the bags already, so it costs the least of those that give as many.
        double Sum(Crop crop) => results[0].Seeds.Single(s => s.Crop == crop).Sum;
        double Worth(Crop crop) => 2 * CrossOutlook.Even(Table.Of(Fig, crop.Id)!, Soils.Best.Item, Kukuru) * 60_000;
        Assert.Equal(Worth(seeds[0]) - 1_800 - 2_200, Sum(seeds[0]), 3);
        Assert.Equal(Worth(seeds[1]) - 180 - 2_200, Sum(seeds[1]), 3);
        Assert.Equal(Worth(seeds[2]) - 200 - 2_200, Sum(seeds[2]), 3);
        Assert.Equal(results[0].Seeds.Select(s => s.Sum).OrderDescending(), results[0].Seeds.Select(s => s.Sum));

        // A plan that lacks Glazenut Seeds has them in front.
        Assert.Equal((Glazenut, true), (Of(needed: [Glazenut])[0].Gives.Id, Of(needed: [Glazenut])[0].Needed));
        Assert.Equal([seeds[2].Id], Of(owned: true).SelectMany(r => r.Seeds).Select(s => s.Crop.Id).Distinct());

        // A search finds a result by its name, or by a seed that gives it.
        var found = CrossIdeas.Find(results, $"CROP <{seeds[1].Id}>", c => $"Crop <{c.Id}>");
        Assert.All(found.Where(r => r.Gives.Id != seeds[1].Id), r => Assert.Equal([seeds[1]], r.Seeds.Select(s => s.Crop)));
        Assert.Equal(results[0].Seeds.Count, CrossIdeas.Find(results, "KUKURU", c => c.Id == Kukuru ? "Royal Kukuru Bean" : "x").Single().Seeds.Count);
        Assert.Same(results, CrossIdeas.Find(results, "  ", c => "x"));

        IReadOnlyList<CrossResult> Of(int[]? needed = null, bool owned = false) => CrossIdeas.Of(Free(garden), Table, CrossOutlook.Even, i => offers.GetValueOrDefault(i) ?? new(), needed?.ToHashSet(), owned);
    }

    [Fact]
    public void AnEmptyBedIsOnlyPlantedBesideItsPartner()
    {
        var garden = Patch(PlanterKind.Deluxe, (1, Fig, false), (3, Fig, true), (5, Fig, false), (7, Fig, false));
        foreach (var bed in new[] { 2, 4, 6, 8 })
        {
            BedOf(garden, bed).Choose(SunLemon, Soils.Best.Item, Kukuru, once: true);
        }

        // The ripe figs stay until the lemons beside them are in.
        Assert.Equal("P2 P4 P6 P8 H3", Order(Steps(garden)));
        Assert.True(Steps(garden)[^1].Awaits);

        // With seeds for one bed only that one is planted, and with none nothing holds the ripe figs back.
        Assert.Equal("P2 H3", Order(Steps(garden, 1)));
        Assert.Equal("H3", Order(Steps(garden, 0)));

        // Without the figs the lemons wait: they'd give nothing.
        foreach (var bed in new[] { 1, 3, 5, 7 })
        {
            BedOf(garden, bed).Clear(Now);
        }

        Assert.Empty(Steps(garden));

        // What was chosen once is done with the planting.
        garden.Planters[0].Plant(2, Crops.Find(SunLemon)!, Soils.Best.Item, Now);
        Assert.Equal((null, 0, false), (BedOf(garden, 2).Then, BedOf(garden, 2).ThenGives, BedOf(garden, 2).ThenOnce));
        Assert.Equal(default, garden.NextIn(BedOf(garden, 2)));
    }

    [Fact]
    public void OfTwoRipeCropsOneIsReplantedBeforeTheOtherIsHarvested()
    {
        var garden = Alternating(ripe: true);
        var steps = Steps(garden);
        Assert.Equal("H1 H3 H5 H7 P1 P3 P5 P7 H2 H4 H6 H8 P2 P4 P6 P8", Order(steps));
        Assert.Equal(Enumerable.Repeat(false, 8).Concat(Enumerable.Repeat(true, 8)), steps.Select(s => s.Awaits));

        // Played in that order every bed gets its cross, also when it's interrupted after any step.
        for (var stop = 0; stop <= 16; stop++)
        {
            garden = Alternating(ripe: true);
            Assert.Equal(16, Play(stop) + Play(99));
            Assert.Empty(Steps(garden));
        }

        int Play(int most)
        {
            var did = 0;
            while (did < most && Steps(garden) is { Count: > 0 } next)
            {
                var bed = next[0].Bed;
                if (next[0].Job == TendJob.Harvest)
                {
                    bed.Clear(Now);
                }
                else
                {
                    Assert.Contains(Kukuru, CrossBeside.Of(garden.Planters[0], bed, next[0].Crop!.Id, Table)!.Pair.Gives);
                    garden.Planters[0].Plant(bed.Number, next[0].Crop!, next[0].Soil, Now);
                }

                did++;
            }

            return did;
        }
    }

    [Fact]
    public void WhoHarvestsEverythingAtOnceStillGetsMostOfTheCrosses()
    {
        // Nothing stands beside the first bed then. Every one after it has a partner.
        var garden = Alternating(ripe: true);
        garden.Planters[0].Beds.ForEach(b => b.Clear(Now));
        var steps = Steps(garden);
        Assert.Equal((8, Soils.Potting), (steps.Count, steps[0].Soil));
        foreach (var step in steps)
        {
            Assert.Equal(step != steps[0], CrossBeside.Of(garden.Planters[0], step.Bed, step.Crop!.Id, Table) is not null);
            garden.Planters[0].Plant(step.Bed.Number, step.Crop!, step.Soil, Now);
        }
    }

    [Fact]
    public void ARipeCropCanBeReplantedKeptOrOnlyHarvested()
    {
        // The figs are ready, and the lemons beside them grow for some days more.
        var garden = Alternating(ripe: false);
        Assert.Equal("H1 H3 H5 H7 P1 P3 P5 P7", Order(Steps(garden)));

        // Kept, they stay for the next lemons.
        foreach (var bed in new[] { 1, 3, 5, 7 })
        {
            BedOf(garden, bed).Choose(null);
            BedOf(garden, bed).Kept = true;
        }

        Assert.Empty(Steps(garden));
        Assert.Equal(BedState.Stays, BedReading.Of(BedOf(garden, 1), Now).State);
        foreach (var bed in new[] { 2, 4, 6, 8 })
        {
            BedOf(garden, bed).See(BedLook.Ready, Crops.Find(SunLemon), Now);
        }

        Assert.Equal("H2 H4 H6 H8 P2 P4 P6 P8", Order(Steps(garden)));
        Assert.All(Steps(garden).Where(s => s.Job == TendJob.Plant), s => Assert.Equal(Fig, CrossBeside.Of(garden.Planters[0], s.Bed, SunLemon, Table)!.Partner));

        // A new crop isn't kept.
        BedOf(garden, 1).Clear(Now);
        Assert.False(BedOf(garden, 1).Stays);

        // Only harvested, the beds stay empty.
        garden = Alternating(ripe: false);
        foreach (var bed in new[] { 1, 3, 5, 7 })
        {
            BedOf(garden, bed).Choose(0);
        }

        Assert.Equal("H1 H3 H5 H7", Order(Steps(garden)));
    }

    // Old World Figs and Sun Lemons by turns, each to be planted again beside the other. The figs are ripe.
    private static Garden Alternating(bool ripe)
    {
        var garden = Patch(PlanterKind.Deluxe, [.. Enumerable.Range(1, 8).Select(n => (n, n % 2 == 1 ? Fig : SunLemon, n % 2 == 1 || ripe))]);
        garden.Planters[0].Beds.ForEach(b => b.Choose(b.Crop, Soils.Best.Item, Kukuru));
        return garden;
    }

    private static List<(Planter Planter, Bed Bed)> Free(Garden garden) => [.. garden.Planters[0].Beds.Where(b => b.Look == BedLook.Empty).Select(b => (garden.Planters[0], b))];
}
