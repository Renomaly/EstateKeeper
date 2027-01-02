using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>"If Grade 3 gives better odds then always go for grade 3" (Renomaly, 2027-01-02).</summary>
public class CrossSoilTests
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Onion = 50;

    private static readonly uint Second = Soils.ForCrossing[1].Item, Third = Soils.ForCrossing[2].Item;
    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru)]);

    // The lower grades are so cheap that every plan would save with them.
    private readonly Dictionary<uint, SeedOffer> prices = new()
    {
        [Seed(Krakka)] = new(0, 3_480, true),
        [Seed(Cabbage)] = new(0, 900, true),
        [Seed(Apple)] = new(0, 700, true),
        [Seed(Fig)] = new(0, 1_500, true),
        [Seed(Onion)] = new(0, 122_000),
        [Soils.Best.Item] = new(0, 2_100),
        [Second] = new(0, 20),
        [Third] = new(0, 10),
        [Soils.Potting] = new(0, 120, true),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static CrossAim Aim(bool keeps) => new(Onion, keeps ? 0 : 8, Crops: true) { Keeps = keeps };

    private static IEnumerable<uint> SoilsOf(CrossStrategy strategy) => strategy.Crosses.Values.Select(r => r.Soil).Distinct();

    private SeedOffer Offer(uint item) => prices.GetValueOrDefault(item) ?? new();

    private CrossChoice Ways(bool keeps, IReadOnlyList<Estate> homes) =>
        CrossWays.Of(new CrossAsking(Table, Aim(keeps), CrossPatch.Of(homes, PlayedGarden.Start), new(PlayedGarden.Start, c => Offer(Seed(c)).Owned, []), Offer, CrossOutlook.Even));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryWayCrossesInTheBestSoil(bool keeps)
    {
        var homes = new[] { PlayedGarden.Home("Amberdome", PlanterKind.Deluxe) };

        // With plenty of a lower grade in the bags too.
        foreach (var owned in new[] { 0, 200 })
        {
            prices[Second] = Offer(Second) with { Owned = owned };
            var ways = Ways(keeps, homes).All.Where(w => w.Strategy.Crosses.Count > 0).ToList();
            Assert.NotEmpty(ways);
            Assert.All(ways, w => Assert.Equal([Soils.Best.Item], SoilsOf(w.Strategy)));
        }

        // A lower grade is still better than no plan when nobody sells it.
        prices.Remove(Soils.Best.Item);
        var others = Ways(keeps, homes).All.Where(w => w.Strategy.Crosses.Count > 0).ToList();
        Assert.NotEmpty(others);
        Assert.All(others, w => Assert.DoesNotContain(Soils.Best.Item, SoilsOf(w.Strategy)));
    }

    [Theory]
    [InlineData(true, 60, true)]
    [InlineData(true, 9_000, false)]
    [InlineData(false, 60, true)]
    [InlineData(false, 9_000, false)]
    public void APlanUnderWayChangesToItWithinItsLimits(bool keeps, long price, bool changes)
    {
        // It began when only the lower grades were used.
        prices.Remove(Soils.Best.Item);
        var homes = new[] { PlayedGarden.Home("Amberdome", PlanterKind.Deluxe) };
        PlayedGarden garden = new(homes, Table, prices, 1);
        var ways = Ways(keeps, homes);
        var way = ways[CrossWayKind.Cheapest];
        garden.Begin(Aim(keeps), way.Strategy.Copy(), way.Kind, ways.Day);
        garden.Play(8);
        var use = garden.Use;
        Assert.DoesNotContain(Soils.Best.Item, SoilsOf(use.Strategy));
        var (limit, pairs) = (use.Limits!.Gil, string.Join(" ", use.Strategy.Crosses.OrderBy(c => c.Key).Select(c => $"{c.Key}:{c.Value.One}+{c.Value.Other}")));

        prices[Soils.Best.Item] = new(0, price);
        garden.Play(10);
        use = garden.Use;
        Assert.Equal(changes, SoilsOf(use.Strategy).SequenceEqual([Soils.Best.Item]));
        Assert.Equal(changes, use.Plantings.Exists(p => p.Soil == Soils.Best.Item));
        Assert.Equal(limit, use.Limits!.Gil);
        Assert.Null(use.Asks);

        // It still crosses what the player chose.
        Assert.Equal(pairs, string.Join(" ", use.Strategy.Crosses.OrderBy(c => c.Key).Select(c => $"{c.Key}:{c.Value.One}+{c.Value.Other}")));
    }
}
