using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// The crossbreeding lookup of Research (specification approved by Renomaly, 2026-12-26: "all 2,795 pairs from both sides",
/// and each result says how sure it is).
/// </summary>
public class ResearchTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Kukuru = 36, Apricot = 37, Onion = 50, FireShard = 71;

    private static readonly CrossTable Table = CrossTable.Known;

    // The list as it's written down, read without the plugin's own reader.
    private static readonly (int Gives, int One, int Other)[] Written = [.. ReadWritten()];

    private static IEnumerable<(int Gives, int One, int Other)> ReadWritten()
    {
        using var reader = new StreamReader(typeof(CrossTable).Assembly.GetManifestResourceStream("Crosses.txt")!);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var gives = int.Parse(line[..line.IndexOf(':', StringComparison.Ordinal)], null);
            foreach (var pair in line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var at = pair.IndexOf('+', StringComparison.Ordinal);
                yield return (gives, int.Parse(pair[..at], null), int.Parse(pair[(at + 1)..], null));
            }
        }
    }

    [Fact]
    public void EveryPairIsFoundFromBothSidesAndFromWhatItGives()
    {
        var pairs = Written.GroupBy(w => (Math.Min(w.One, w.Other), Math.Max(w.One, w.Other))).ToDictionary(g => g.Key, g => g.Select(w => w.Gives).Distinct().Order().ToArray());
        Assert.Equal(2_795, pairs.Count);
        Assert.Equal(2_795, PairAnswer.Find(Table, null, null, null).Count);
        foreach (var ((one, other), gives) in pairs)
        {
            var found = Assert.Single(PairAnswer.Find(Table, one, other, null));
            Assert.Equal(gives, found.Gives.Order());
            Assert.Same(found, Assert.Single(PairAnswer.Find(Table, other, one, null)));
            foreach (var crop in gives)
            {
                Assert.Same(found, Assert.Single(PairAnswer.Find(Table, one, other, crop)));
                Assert.Same(found, Assert.Single(PairAnswer.Find(Table, other, one, crop)));
            }
        }

        // Each list has all of them, and nothing else.
        foreach (var crop in Crops.All)
        {
            var beside = pairs.Keys.Where(p => p.Item1 == crop.Id || p.Item2 == crop.Id).Order().ToList();
            Assert.Equal(beside, PairAnswer.Find(Table, crop.Id, null, null).Select(p => (p.One, p.Other)).Order());
            Assert.Equal(beside, PairAnswer.Find(Table, null, crop.Id, null).Select(p => (p.One, p.Other)).Order());
            Assert.Equal(pairs.Where(p => p.Value.Contains(crop.Id)).Select(p => p.Key).Order(), PairAnswer.Find(Table, null, null, crop.Id).Select(p => (p.One, p.Other)).Order());
        }
    }

    [Fact]
    public void OneSeedAndWhatItIsToGiveLeaveThePairsThatDo()
    {
        foreach (var (gives, one, other) in Written.Where((_, at) => at % 7 == 0))
        {
            Assert.Contains(PairAnswer.Find(Table, one, null, gives), p => (p.One == one ? p.Other : p.One) == other);
            Assert.Contains(PairAnswer.Find(Table, null, one, gives), p => (p.One == one ? p.Other : p.One) == other);
            Assert.All(PairAnswer.Find(Table, one, null, gives), p => Assert.True(p.Gives.Contains(gives) && (p.One == one || p.Other == one)));
        }

        // Two that give nothing, one crop beside itself, and a pair that gives something else.
        Assert.Empty(PairAnswer.Find(Table, FireShard, Onion, null));
        Assert.Empty(PairAnswer.Find(Table, Mimett, Mimett, null));
        Assert.Empty(PairAnswer.Find(Table, Mimett, Kukuru, Cabbage));
        Assert.Empty(PairAnswer.Find(Table, null, null, Krakka));
    }

    [Fact]
    public void EveryChanceIsWhatAPlanCountsOn()
    {
        foreach (var pair in PairAnswer.Find(Table, null, null, null))
        {
            foreach (var soil in Soils.ForCrossing)
            {
                var answer = PairAnswer.Of(pair, soil.Item, null);
                Assert.Equal(pair.Gives.Order(), answer.Gives.Select(g => g.Crop).Order());
                Assert.All(answer.Gives, g => Assert.Equal(new HarvestLog().Odds()(pair, soil.Item, g.Crop), g.Chance));
                Assert.Equal(answer.Gives.OrderByDescending(g => g.Chance).Select(g => g.Chance), answer.Gives.Select(g => g.Chance));
                Assert.Equal(1, answer.Nothing + answer.Gives.Sum(g => g.Chance), 9);
                Assert.InRange(1 - answer.Nothing, 0.0001, (soil.CrossesIn100 / 100.0) + 1e-9);
                Assert.Equal((0, 0), (answer.Tried, answer.ChanceOf(FireShard)));
            }

            // A soil that crosses nothing gives nothing.
            Assert.Equal(1, PairAnswer.Of(pair, Soils.Potting, null).Nothing);
        }
    }

    [Fact]
    public void ItSaysHowSureItIs()
    {
        var halves = Assert.Single(PairAnswer.Find(Table, Mimett, Kukuru, null));
        Assert.Equal([Apricot, Onion], halves.Gives.Order());
        Assert.Equal(PairProof.Assumed, PairAnswer.Of(halves, Soils.Best.Item, null).Proof);

        // Two of one kind give one seed as often as their soil crosses, which players have measured.
        var whole = PairAnswer.Find(Table, null, null, null).First(p => p.Gives.Count == 1 && p.Share(p.Gives[0]) >= 1);
        Assert.Equal(PairProof.Measured, PairAnswer.Of(whole, Soils.Best.Item, null).Proof);
        Assert.Equal(PairProof.Measured, PairAnswer.Of(whole, Soils.Best.Item, new HarvestLog()).Proof);
    }

    [Fact]
    public void OwnHarvestsCountFromEverySoilAndFromBothSides()
    {
        var pair = Assert.Single(PairAnswer.Find(Table, Mimett, Kukuru, null));
        HarvestLog log = new()
        {
            Crosses =
            [
                new() { One = Kukuru, Other = Mimett, Soil = Soils.Best.Item, Tried = 10, Gave = { [Onion] = 5, [Apricot] = 4 } },
                new() { One = Kukuru, Other = Mimett, Soil = Soils.ForCrossing[0].Item, Tried = 4, Gave = { [Onion] = 2, [Apricot] = 1 } },
                new() { One = Kukuru, Other = Krakka, Soil = Soils.Best.Item, Tried = 9, Gave = { [Cabbage] = 9 } },
            ],
        };
        foreach (var asked in new[] { pair, new CrossPair(Mimett, Kukuru, pair.Gives) })
        {
            var answer = PairAnswer.Of(asked, Soils.Best.Item, log);
            Assert.Equal((PairProof.Own, 14, 7, 5, 2), (answer.Proof, answer.Tried, answer.Got[Onion], answer.Got[Apricot], answer.Got.Count));

            // The chance stays the game's own rule. A plan counts the player's results as well.
            Assert.Equal(CrossOutlook.Even(pair, Soils.Best.Item, Onion), answer.ChanceOf(Onion));
        }
    }

    [Fact]
    public void ItIsReadyWithTheSlowerAndWateredWithTheThirstier()
    {
        foreach (var pair in PairAnswer.Find(Table, null, null, null))
        {
            var answer = PairAnswer.Of(pair, Soils.Best.Item, null);
            var (one, other) = (Crops.Find(pair.One)!, Crops.Find(pair.Other)!);
            Assert.Equal(one.Grows > other.Grows ? one.Grows : other.Grows, answer.Grows);
            Assert.Equal(one.WiltHours is null ? other.Wilts : other.WiltHours is null || one.Wilts < other.Wilts ? one.Wilts : other.Wilts, answer.Wilts);
        }
    }

    [Fact]
    public void ASeedComesTheEasiestWay()
    {
        SeedOffer sold = new(0, 900), gathered = sold with { CanGather = true }, traded = new() { Trade = "15 Allied Seals" };
        Assert.Equal(SeedSource.Gathered, SeedSources.Of(gathered, merchant: false, crossed: true));
        Assert.Equal(SeedSource.Merchant, SeedSources.Of(sold, merchant: true, crossed: true));
        Assert.Equal(SeedSource.Crossed, SeedSources.Of(sold, merchant: false, crossed: true));
        Assert.Equal(SeedSource.Traded, SeedSources.Of(traded, merchant: false, crossed: false));
        Assert.Equal(SeedSource.Unknown, SeedSources.Of(sold, merchant: false, crossed: false));
    }
}
