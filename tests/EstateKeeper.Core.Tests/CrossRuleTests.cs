using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// The game works out what two crops give from their kinds and ranks: the ranks of two crops of one kind are added up, and
/// of two kinds it takes either and adds half of the other's rank. Each kind has at most one seed for each sum. The ranks are
/// from the game's official guide of 2016, passed on at cer.mods.jp/ff14/tane.html. Players of FFXIV Gardening found out the
/// pairs one by one without them, so where the two agree, both are right.
/// </summary>
public class CrossRuleTests
{
    private static readonly Dictionary<int, int> Ranks = new[]
    {
        (0, new[] { 71, 72, 73, 74, 75, 76 }),
        (2, [2, 4, 5, 11, 12, 13, 21, 22, 23, 49, 50, 57, 58, 59, 60, 61, 62, 63, 64, 77, 78, 81, 94]),
        (4, [1, 3, 14, 15, 24, 25]),
        (6, [6, 16, 17, 26]),
        (8, [7, 18, 27]),
        (10, [8, 19, 28, 44, 45, 46, 47, 48]),
        (12, [9, 20, 29, 32]),
        (14, [10, 30, 37, 38, 39, 66, 67, 68, 84]),
        (16, [34, 35, 51, 52, 53, 54, 55]),
        (18, [31, 33, 36, 40, 41, 42, 43, 56, 69, 85]),
        (20, [65]),
    }.SelectMany(r => r.Item2.Select(crop => (Crop: crop, Rank: r.Item1))).ToDictionary(r => r.Crop, r => r.Rank);

    // Pairs that give a seed of their own, whatever their ranks.
    private static readonly Dictionary<(int, int), int> Own = new() { [(26, 32)] = 31, [(29, 33)] = 55, [(42, 66)] = 69, [(10, 68)] = 84, [(65, 69)] = 85 };

    private static CrossPair[] All => [.. CrossTable.Known.Crossed.SelectMany(CrossTable.Known.For).DistinctBy(p => (p.One, p.Other))];

    [Fact]
    public void EveryCropThatCrossesHasARank()
    {
        Assert.Equal(Crops.All.Where(c => !c.PotOnly).Select(c => c.Id), Ranks.Keys.Order());
        Assert.Equal(2_795, All.Length);
    }

    [Fact]
    public void AllKnownPairsKeepToTheGamesRule()
    {
        Dictionary<(CropKind Kind, int Sum), int> seeds = [];
        foreach (var pair in All)
        {
            if (Own.TryGetValue((pair.One, pair.Other), out var own))
            {
                Assert.Equal([own], pair.Gives);
                continue;
            }

            var sums = Sums(pair.One, pair.Other);
            foreach (var crop in pair.Gives)
            {
                // It's of one of the two kinds, and the same crop as for every other pair with that sum.
                var sum = Assert.Single(sums, s => s.Kind == Crops.Find(crop)!.Kind);
                Assert.True(seeds.TryAdd(sum, crop) || seeds[sum] == crop, $"{pair.One}+{pair.Other} gives {crop}, and others with {sum} give {seeds[sum]}");
            }
        }

        // The list has every pair and every seed that this gives.
        var known = All.ToDictionary(p => (p.One, p.Other), p => p.Gives);
        Assert.All(Ranks.Keys.SelectMany(a => Ranks.Keys.Where(b => a < b).Select(b => (a, b))).Where(p => !Own.ContainsKey(p)), p =>
            Assert.Equal(Sums(p.a, p.b).Where(seeds.ContainsKey).Select(s => seeds[s]).Distinct().Order(), (known.GetValueOrDefault(p) ?? []).Order()));
    }

    // "The real chance is 45% and not 90%" when one of the two kinds has nothing.
    [Fact]
    public void APairOfTwoKindsGivesASeedHalfOfTheTime()
    {
        static double Chance(CrossPair pair, int gives) => CrossOutlook.Even(pair, Soils.Best.Item, gives);
        CrossPair Of(int one, int other) => All.Single(p => (p.One, p.Other) == (one, other));

        // Mirror Apple and Old World Fig are both fruit. Krakka Root and Midland Cabbage give one of two seeds.
        Assert.Equal(0.89, Chance(Of(17, 65), 36), 1e-9);
        Assert.Equal([0.445, 0.445], Of(9, 49).Gives.Select(g => Math.Round(Chance(Of(9, 49), g), 4)));

        // Mimett Gourd and Old World Fig only ever give Royal Kukuru Beans, and half of the time nothing.
        Assert.Equal([36], Of(46, 65).Gives);
        Assert.Equal(0.445, Chance(Of(46, 65), 36), 1e-9);
        Assert.Equal(0, Chance(Of(46, 65), 50));

        // Blood Peppers have a pair of their own.
        Assert.Equal(0.89, Chance(Of(42, 66), 69), 1e-9);

        // So many pairs give one seed that comes only half as often as the soil promises.
        Assert.Equal(673, All.Count(p => p.Gives.Count == 1 && p.Share(p.Gives[0]) < 1));
    }

    // FFXIV Gardening's topsoil analysis: 600 crosses of shards with Old World Figs in each Thanalan soil.
    [Theory]
    [InlineData(7766, 256)]
    [InlineData(7765, 214)]
    [InlineData(7764, 131)]
    public void MeasuredCrossesOfShardsAgree(uint soil, int seeds)
    {
        var pair = All.Single(p => (p.One, p.Other) == (65, 71));
        Assert.Equal([37], pair.Gives);
        var chance = CrossOutlook.Even(pair, soil, 37);

        // Within three standard deviations.
        Assert.InRange(seeds, (600 * chance) - (3 * Math.Sqrt(600 * chance * (1 - chance))), (600 * chance) + (3 * Math.Sqrt(600 * chance * (1 - chance))));
    }

    [Fact]
    public void OnlyChocoboFoodBesideOneOfTenRareCropsGivesOnions()
    {
        // The most anything gives them is 45 in 100, so what the two cost and how long they grow is all that counts.
        var pairs = CrossTable.Known.For(50);
        Assert.Equal(50, pairs.Count);
        Assert.All(pairs, p => Assert.Equal(0.5, p.Share(50)));
        Assert.Equal([44, 45, 46, 47, 48], pairs.SelectMany(p => new[] { p.One, p.Other }).Where(c => Ranks[c] == 10).Distinct().Order());
        Assert.Equal(10, pairs.SelectMany(p => new[] { p.One, p.Other }).Where(c => Ranks[c] == 18).Distinct().Count());
    }

    private static (CropKind Kind, int Sum)[] Sums(int one, int other)
    {
        var (a, b) = (Crops.Find(one)!.Kind, Crops.Find(other)!.Kind);
        return a == b ? [(a, Ranks[one] + Ranks[other])] : [(a, Ranks[one] + (Ranks[other] / 2)), (b, Ranks[other] + (Ranks[one] / 2))];
    }
}
