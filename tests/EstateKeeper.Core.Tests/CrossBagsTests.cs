using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Plans grow from the seeds that the player has, where that's as good (Renomaly asked why theirs didn't, 2027-01-02).</summary>
public class CrossBagsTests
{
    private const int Popoto = 6, Mandrake = 29, Almonds = 30, Lemon = 14, Kukuru = 36, Apricot = 37, Nymeia = 33, Glazenut = 42, Curiel = 44, Mimett = 46, Apple = 17, Onion = 50, Greens = 57, Fig = 65;

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));

    private readonly CrossPatch deluxe = new(new Estate { Id = Guid.NewGuid(), Nickname = "Amberdome" }, PlanterKind.Deluxe);

    private readonly Dictionary<uint, SeedOffer> offers = new()
    {
        [Seed(Popoto)] = new(0, 60, true, CanGather: true),
        [Seed(Mandrake)] = new(0, 300, true, CanGather: true),
        [Seed(Almonds)] = new(0, 300, true, CanGather: true),
        [Seed(Lemon)] = new(0, 90, true, CanGather: true),
        [Seed(Fig)] = new(0, 4_194, true, CanGather: true),
        [Seed(Apple)] = new(0, 8_400, true, CanGather: true),
        [Seed(Apricot)] = new(0, 42),
        [Seed(Greens)] = new(0, 421),
        [Seed(Onion)] = new(0, 150_000),
        [Soils.Best.Item] = new(200, 1_190),
        [Soils.Potting] = new(95, 120, true),
        [Crops.Find(Onion)!.Item] = new(0, 156_000),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private SeedOffer Offer(uint item) => offers.GetValueOrDefault(item) ?? new();

    private CrossChoice Ways(CrossTable table, CrossAim aim, bool gathers) =>
        CrossWays.Of(new CrossAsking(table, aim, [deluxe], new(Now, c => Offer(Seed(c)).Owned, []), i => Offer(i).For(gathers), CrossOutlook.Even));

    private void Has(int crop, int count) => offers[Seed(crop)] = Offer(Seed(crop)) with { Owned = count };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatTheyHaveComesBeforeWhatTheyWouldGather(bool keeps)
    {
        // Both partners of the Curiel Root are crossed from two gathered seeds, take as long and give as much.
        CrossTable table = new([(Nymeia, Mandrake, Almonds), (Kukuru, Lemon, Fig), (Curiel, Popoto, Greens), (Onion, Nymeia, Curiel), (Onion, Kukuru, Curiel)]);
        CrossAim aim = new(Onion, keeps ? 0 : 8, Crops: true) { Keeps = keeps };
        foreach (var (one, other, partner) in new[] { (Lemon, Fig, Kukuru), (Mandrake, Almonds, Nymeia) })
        {
            Has(one, 20);
            Has(other, 20);
            var ways = Ways(table, aim, gathers: true);
            Assert.All([ways[CrossWayKind.Balanced], ways[CrossWayKind.Cheapest]], w => Assert.Contains(partner, w.Strategy.Crosses.Keys));
            Has(one, 0);
            Has(other, 0);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void TwoCrossesThatShareASeedAreChangedTogether(int figs)
    {
        // Mirror Apples go with Old World Figs and with Gysahl Greens, as Mandrakes do with Almonds and with Greens. Changing
        // only one of the two crosses needs more kinds of seeds, and more beds for them, than changing both.
        CrossTable table = new([(Nymeia, Mandrake, Almonds), (Kukuru, Apple, Fig), (Mimett, Mandrake, Greens), (Curiel, Apple, Greens), (Onion, Nymeia, Mimett), (Onion, Nymeia, Curiel), (Onion, Kukuru, Mimett), (Onion, Kukuru, Curiel)]);
        Has(Mandrake, 2);
        Has(Apple, 5);
        Has(Fig, figs);
        var ways = Ways(table, new CrossAim(Onion, 0, Crops: true) { Keeps = true }, gathers: true);
        Assert.Equal([Kukuru, Curiel, Onion], ways[CrossWayKind.Cheapest].Strategy.Crosses.Keys.Order());
    }

    [Fact]
    public void NoWayTakesWeeksLongerToSaveAFewGil()
    {
        // With all of this in the bags, a detour by Glazenuts saved a few gil and took two weeks more.
        foreach (var crop in new[] { Lemon, Fig, Popoto })
        {
            Has(crop, 60);
        }

        Has(Greens, 20);
        Has(Apricot, 8);
        CrossTable table = new([(Kukuru, Lemon, Fig), (Curiel, Popoto, Greens), (Glazenut, Kukuru, Apricot), (Onion, Kukuru, Curiel), (Onion, Glazenut, Curiel)]);
        var ways = Ways(table, new(Onion, 8, Crops: true), gathers: false);
        Assert.DoesNotContain(Glazenut, ways[CrossWayKind.Cheapest].Strategy.Crosses.Keys);
        Assert.InRange(CrossWays.Cheap(349, 57.6), 0, CrossWays.Cheap(0, 70.2));
        Assert.InRange(CrossWays.Cheap(25_000, 90), CrossWays.Cheap(25_000, 60), CrossWays.Cheap(38_000, 70));
    }
}
