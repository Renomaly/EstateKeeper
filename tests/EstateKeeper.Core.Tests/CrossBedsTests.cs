using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Where the two crops of a cross go. The pictures are FFXIV Gardening's (www.ffxivgardening.com/cross-diagrams).</summary>
public class CrossBedsTests
{
    private const int Glazenut = 42, Apricot = 37, One = 9, Other = 49;

    private static readonly PlanterKind[] Kinds = [PlanterKind.Deluxe, PlanterKind.Oblong, PlanterKind.Round];

    private static readonly CrossLayout[] Layouts = Enum.GetValues<CrossLayout>();

    // One letter for each bed, clockwise from the first.
    private static string Picture(PlanterKind kind, BedSet one, BedSet other) => string.Concat(Enumerable.Range(1, Garden.BedsIn(kind)).Select(b => one.Has(b) ? 'a' : other.Has(b) ? 'b' : '.'));

    private static string Picture(PlanterKind kind, CrossLayout layout) => CrossBeds.Of(kind, layout) is var (one, other) ? Picture(kind, one, other) : string.Empty;

    [Fact]
    public void FourAndFourOrFiveBesideThree()
    {
        Assert.Equal(["abababab", "ababab", "abab"], Kinds.Select(k => Picture(k, CrossLayout.ByTurns)));

        // Every bed of the five touches one of the three. The five are never beside each other only.
        Assert.Equal(["babbabab", "babbab", "baba"], Kinds.Select(k => Picture(k, CrossLayout.OneStays)));
        Assert.Equal(["abaababa", "abaaba", "abab"], Kinds.Select(k => Picture(k, CrossLayout.OtherStays)));
        Assert.All(Kinds, k => Assert.All(Layouts, l =>
        {
            var (one, other) = CrossBeds.Of(k, l);
            Assert.Equal((BedSet.All(k), 0), (one | other, (one & other).Bits));
            Assert.Equal(one, CrossBeds.Beside(k, other) & one);
            Assert.Equal(other, CrossBeds.Beside(k, one) & other);
        }));
    }

    [Theory]
    [InlineData(PlanterKind.Deluxe, CrossLayout.ByTurns, 1)]
    [InlineData(PlanterKind.Oblong, CrossLayout.ByTurns, 1)]
    [InlineData(PlanterKind.Round, CrossLayout.ByTurns, 1)]

    // Two of the five stand beside each other, so the first time there are two beginnings.
    [InlineData(PlanterKind.Deluxe, CrossLayout.OneStays, 2)]
    [InlineData(PlanterKind.Oblong, CrossLayout.OtherStays, 2)]
    [InlineData(PlanterKind.Round, CrossLayout.OneStays, 1)]
    public void OnlyTheFirstBedDoesntCrossUnlessItsPlantedTwice(PlanterKind kind, CrossLayout layout, int first)
    {
        var all = Garden.BedsIn(kind);
        CrossFill Fill(bool temporary) => CrossBeds.Fill(kind, layout, default, default, BedSet.All(kind), (9, 9), 99, temporary);
        var (plain, twice) = (Fill(false), Fill(true));
        Assert.Equal((all, all - first, first, 0), (plain.Beds, plain.Crosses, plain.Alone.Count, plain.Temporary.Count));
        Assert.Equal((all, all, 0, first), (twice.Beds, twice.Crosses, twice.Alone.Count, twice.Temporary.Count));
        Assert.Equal((all, all + first), (plain.TakesOne + plain.TakesOther, twice.TakesOne + twice.TakesOther));
    }

    [Fact]
    public void ThreeSeedsAndFourFillSevenBeds()
    {
        var fill = CrossBeds.Fill(PlanterKind.Deluxe, CrossLayout.ByTurns, default, default, BedSet.All(PlanterKind.Deluxe), (3, 4), 99, temporary: false);
        Assert.Equal((3, 4, 6), (fill.One.Count, fill.Other.Count, fill.Crosses));

        // No more than are wanted, and none without a partner.
        Assert.Equal((3, 2), CrossBeds.Fill(PlanterKind.Deluxe, CrossLayout.ByTurns, default, default, BedSet.All(PlanterKind.Deluxe), (9, 9), 2, temporary: false) is var few ? (few.Beds, few.Crosses) : default);
        Assert.Equal(0, CrossBeds.Fill(PlanterKind.Deluxe, CrossLayout.ByTurns, default, default, BedSet.All(PlanterKind.Deluxe), (9, 0), 99, temporary: true).Beds);
    }

    [Fact]
    public void WhatStaysCrossesTheNextOnesWithoutABedThatDoesnt()
    {
        var (three, five) = CrossBeds.Of(PlanterKind.Deluxe, CrossLayout.OneStays);
        var again = CrossBeds.Fill(PlanterKind.Deluxe, CrossLayout.OneStays, three, default, five, (0, 5), 99, temporary: false);
        Assert.Equal((five, 5, 0), (again.Other, again.Crosses, again.Alone.Count));
    }

    /// <summary>The game decides a cross the moment a seed is planted, so what stands beside it by then is all that counts.</summary>
    [Fact]
    public void EachBedHasACropBesideItWhenItsPlanted()
    {
        var random = new Random(20261226);
        for (var round = 0; round < 2000; round++)
        {
            var (kind, layout, temporary) = (Kinds[random.Next(3)], Layouts[random.Next(3)], random.Next(2) == 0);
            var free = new BedSet(random.Next(1, 1 << Garden.BedsIn(kind)));
            var (ofOne, ofOther) = CrossBeds.Of(kind, layout);
            var stands = layout == CrossLayout.ByTurns ? (default, default) : ((BedSet One, BedSet Other))(ofOne - free, ofOther - free);
            (int One, int Other) seeds = (random.Next(9), random.Next(9));
            var fill = CrossBeds.Fill(kind, layout, stands.One, stands.Other, free, seeds, random.Next(1, 9), temporary);
            Assert.True(fill.TakesOne <= seeds.One && fill.TakesOther <= seeds.Other && (((fill.One | fill.Other) - free).None), $"Round {round}");
            var crops = new int[Garden.BedsIn(kind) + 1];
            stands.One.Numbers.ToList().ForEach(b => crops[b] = One);
            stands.Other.Numbers.ToList().ForEach(b => crops[b] = Other);
            HashSet<int> crossed = [];
            foreach (var turn in CrossBeds.Order(kind, fill.One, fill.Other, stands, fill.Alone, fill.Temporary))
            {
                // It takes out nothing but its own temporary seed, and plants no bed twice.
                Assert.Equal(turn.Again, crops[turn.Bed] != 0);
                Assert.True(!turn.Again || fill.Temporary.Has(turn.Bed), $"Round {round}");
                crops[turn.Bed] = fill.One.Has(turn.Bed) ? One : Other;
                if (!turn.Temporary && Garden.Beside(kind, turn.Bed).Any(b => crops[b] == One + Other - crops[turn.Bed]))
                {
                    crossed.Add(turn.Bed);
                }
            }

            Assert.Equal(fill.Crosses, crossed.Count);
            Assert.All(fill.Alone.Numbers, b => Assert.DoesNotContain(b, crossed));
        }
    }

    [Fact]
    public void TheOnionFarmAndGlazenutsBesideApricots()
    {
        // The compact onion farm: onions' parents by turns, and what's missing of them in between, in one patch.
        var farm = CrossTable.Known.For(50).First(p => (p.One, p.Other) == (36, 46));
        CrossStrategy onions = new() { Crosses = { [50] = CrossRule.Of(farm), [46] = CrossRule.Of(CrossTable.Known.For(46).First(p => (p.One, p.Other) == (9, 49))), [36] = CrossRule.Of(CrossTable.Known.For(36).First(p => (p.One, p.Other) == (17, 65))) } };
        onions.Crosses[50].Layout = CrossLayout.OtherStays;
        var plan = Play(onions, 50, 5);
        var three = plan.Growths.First(g => g.Crop == 46 && g.Gives == 50);
        Assert.Equal((new BedSet(0b0101_0010), true), (three.Beds, three.Stays));
        Assert.Contains(plan.Growths, g => g.Crop == 36 && g.Gives == 50 && g.Beds.Bits == 0b1010_1101 - 0 && !g.Stays);

        // A Glazenut gives itself back beside an Apricot, from a single seed.
        CrossStrategy glazenuts = new() { Crosses = { [Glazenut] = CrossRule.Of(CrossTable.Known.For(Glazenut).First(p => (p.One, p.Other) == (Apricot, Glazenut))) }, Starts = { [Glazenut] = 1 } };
        var first = Play(glazenuts, Glazenut, 8).Growths.Where(g => g.From == Play(glazenuts, Glazenut, 8).Growths[0].From).ToList();
        Assert.Equal((1, true), (first.Single(g => g.Crop == Glazenut).Beds.Count, first.Single(g => g.Crop == Apricot).Beds.Count >= 2));

        static CrossDates Play(CrossStrategy strategy, int target, int wanted)
        {
            CrossOutlook outlook = new(new(target, wanted), strategy, [new CrossPatch(new Estate { Nickname = "Amberdome" }, PlanterKind.Deluxe)], CrossOutlook.Even);
            return outlook.Dates(new(new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero), c => strategy.Starts.GetValueOrDefault(c, strategy.Crosses.ContainsKey(c) ? 0 : 99), []))!;
        }
    }
}
