using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>How a crossbreeding plan is likely to go, with harvests that don't always give what's wanted. The crosses here are made up.</summary>
public class CrossOutlookTests
{
    private const int Cabbage = 9, Apple = 17, Kukuru = 36, Apricot = 37, Mimett = 46, Krakka = 49, Onion = 50, Fig = 65;

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));
    private static readonly Estate Amberdome = new() { Nickname = "Amberdome" }, Frostlantern = new() { Nickname = "Frostlantern" };
    private static readonly CrossPatch Deluxe = new(Amberdome, PlanterKind.Deluxe), Oblong = new(Frostlantern, PlanterKind.Oblong);

    private static readonly CrossTable Table = new(
    [
        (Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Kukuru, Mimett), (Apricot, Kukuru, Mimett),
    ]);

    private static readonly Dictionary<int, CrossPair> Route = new() { [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[0], [Onion] = Table.For(Onion)[0] };

    private static CrossOutlook Outlook(int wanted, bool crops, params CrossPatch[] patches) => new(new(Onion, wanted, crops), CrossStrategy.Of(Route), patches, CrossOutlook.Even);

    private static CrossStand Stand(params (int Crop, int Seeds)[] seeds) => new(Now, c => seeds.Where(s => s.Crop == c).Sum(s => s.Seeds), []);

    private static double Days(DateTimeOffset at) => (at - Now).TotalDays;

    // What's planted in a patch on one visit: both crops of a cross together, and "crop" for the wanted ones themselves.
    private static IReadOnlyList<string> Say(IEnumerable<CrossGrowth> growths) =>
        [.. growths.GroupBy(g => (g.Patch, g.From, g.Gives, g.Grows)).Select(g => $"{g.Key.Patch.Home!.Nickname} {g.Sum(p => p.Beds.Count)} of {(g.Key.Grows ? "crop " : string.Empty)}{g.Key.Gives} until {Days(g.Max(p => p.To)):0.#}")];

    private static CrossGrowth Growing(CrossPatch patch, int crop, int beside, int gives, int[] beds, double since, double until) =>
        new(patch, crop, beside, gives, BedSet.Of(beds), Now.AddDays(-since), Now.AddDays(until), 0);

    [Fact]
    public void ACrossGivesHalfOfEachUntilTheHarvestsSayMore()
    {
        static double Chance(int route, int gives, int grade = 3) => CrossOutlook.Even(Route[route], (uint)(7763 + grade), gives);
        Assert.Equal((0.89, 0.445, 0.445, 0), (Chance(Kukuru, Kukuru), Chance(Onion, Onion), Chance(Onion, Apricot), Chance(Onion, Krakka)));
        Assert.Equal((0.71, 0.5, 0), (Chance(Kukuru, Kukuru, 2), Chance(Kukuru, Kukuru, 1), CrossOutlook.Even(Route[Kukuru], Soils.Potting, Kukuru)));
    }

    [Fact]
    public void ThePartsComeBeforeTheOnions()
    {
        var first = Outlook(10, false, Deluxe, Oblong).Next(Stand());
        Assert.Equal(["Amberdome 8 of 46 until 5.5", "Frostlantern 6 of 36 until 5.5"], Say(first));
        Assert.Equal((7, 5), (first.Where(g => g.Gives == Mimett).Sum(g => g.Crosses), first.Where(g => g.Gives == Kukuru).Sum(g => g.Crosses)));
        Assert.Equal((3.115, 4.45), (Math.Round(first.Where(g => g.Gives == Mimett).Sum(g => g.Likely), 3), Math.Round(first.Where(g => g.Gives == Kukuru).Sum(g => g.Likely), 3)));

        // With enough of both in the bags the onions come first, and the other patch grows what runs out.
        Assert.Equal(["Amberdome 8 of 50 until 6.5", "Frostlantern 6 of 46 until 5.5"], Say(Outlook(10, false, Deluxe, Oblong).Next(Stand((Mimett, 4), (Kukuru, 5)))));
    }

    [Fact]
    public void ThreeSeedsAndFourFillSevenBeds()
    {
        var onions = Outlook(10, false, Deluxe).Next(Stand((Mimett, 3), (Kukuru, 4)));
        Assert.Equal([(Kukuru, Mimett, 4, 1), (Mimett, Kukuru, 3, 0)], onions.Select(g => (g.Crop, g.Beside, g.Beds.Count, g.Alone.Count)));
        Assert.All(onions, g => Assert.Equal(Onion, g.Gives));

        // Two and four would leave three beds bare, so it grows more of the one that's missing.
        Assert.All(Outlook(10, false, Deluxe).Next(Stand((Mimett, 2), (Kukuru, 4))), g => Assert.Equal(Mimett, g.Gives));
    }

    [Fact]
    public void APoorHarvestChangesWhatComesNext()
    {
        var outlook = Outlook(10, false, Deluxe, Oblong);
        var good = outlook.Dates(Stand((Mimett, 6), (Kukuru, 6)))!;
        var poor = outlook.Dates(Stand((Mimett, 0), (Kukuru, 6)))!;
        Assert.Equal(Onion, good.Growths[0].Gives);
        Assert.Equal(Mimett, poor.Growths[0].Gives);
        Assert.True(poor.Middle > good.Middle);
    }

    [Fact]
    public void WhatGrowsAlreadyCounts()
    {
        var outlook = Outlook(3, false, Deluxe, Oblong);
        CrossGrowth[] onions = [Growing(Deluxe, Kukuru, Mimett, Onion, [1, 3, 5, 7], 3, 3) with { Alone = BedSet.Of([1]) }, Growing(Deluxe, Mimett, Kukuru, Onion, [2, 4, 6, 8], 3, 3)];

        // Enough is on the way, so the other patch stays free for the player.
        Assert.Empty(outlook.Next(Stand() with { Growing = onions }));
        Assert.Equal(Mimett, Outlook(10, false, Deluxe, Oblong).Next(Stand() with { Growing = onions }).Select(g => g.Gives).Distinct().Single());
        Assert.False(outlook.Done(Stand((Onion, 2))));
        Assert.True(outlook.Done(Stand((Onion, 3))));
    }

    [Fact]
    public void TheDatesAreARange()
    {
        var seeds = Outlook(10, false, Deluxe, Oblong).Dates(Stand())!;
        var crops = Outlook(10, true, Deluxe, Oblong).Dates(Stand())!;
        Assert.InRange(Days(seeds.Early), 30, 38);
        Assert.InRange(Days(seeds.Middle), 38, 45);
        Assert.InRange(Days(seeds.Late), 45, 55);

        // The onions themselves take ten more days, and what's planted until then isn't more than they take.
        Assert.InRange(Days(crops.Middle) - Days(seeds.Middle), 8, 16);
        Assert.Equal(10, crops.Growths.Where(g => g.Grows).Sum(g => g.Beds.Count));
        Assert.Equal((seeds.Early, seeds.Middle, seeds.Late), (Again().Early, Again().Middle, Again().Late));

        // One patch takes longer than two, and three are faster still.
        Assert.True(Outlook(10, false, Deluxe).Dates(Stand())!.Middle > seeds.Middle);
        Assert.True(Outlook(10, false, Deluxe, Oblong, Deluxe with { Number = 2 }).Dates(Stand())!.Middle < seeds.Middle);

        static CrossDates Again() => Outlook(10, false, Deluxe, Oblong).Dates(Stand())!;
    }

    [Fact]
    public void WaitsForAPatchThatStillGrowsSomething()
    {
        var late = Deluxe with { FreeAt = Now.AddDays(4) };
        Assert.Empty(Outlook(1, false, late).Next(Stand()));
        Assert.Equal(Now.AddDays(4), Outlook(1, false, late).Dates(Stand())!.Growths[0].From);
    }

    [Fact]
    public void WithSeedsInTheBagsOnlyTheCropsAreLeft()
    {
        var dates = Outlook(10, true, Deluxe, Oblong).Dates(Stand((Onion, 10)))!;
        Assert.Equal(["Amberdome 8 of crop 50 until 10.5", "Frostlantern 2 of crop 50 until 10.5"], Say(dates.Growths));
        Assert.Equal((dates.Early, dates.Early), (dates.Middle, dates.Late));

        // Eight have been harvested before.
        Assert.Equal(["Amberdome 2 of crop 50 until 10.5"], Say(Outlook(10, true, Deluxe, Oblong).Next(Stand((Onion, 5)) with { Grown = 8 })));
    }

    [Fact]
    public void ABedThatGivesMoreTakesFewerOfThem()
    {
        // Nine gourds from a bed in plain soil, and eighteen in the best one for that.
        CrossStrategy bought = new(), rich = new() { LastSoil = 7763 };
        Assert.Equal(["Amberdome 3 of crop 46 until 5.5"], Say(Of(bought).Next(new(Now, _ => 9, []))));
        Assert.Equal(["Amberdome 2 of crop 46 until 5.5"], Say(Of(rich).Next(new(Now, _ => 9, []))));
        Assert.Equal([(Soils.Potting, 3)], Of(bought).Takes(Of(bought).Next(new(Now, _ => 9, []))).Soils.Select(s => (s.Key, s.Value)));

        static CrossOutlook Of(CrossStrategy strategy) => new(new(Mimett, 20, Crops: true), strategy, [Deluxe], CrossOutlook.Even);
    }

    [Fact]
    public void ATemporarySeedLetsEveryBedCross()
    {
        var strategy = CrossStrategy.Of(Route);
        strategy.Crosses[Kukuru].Temporary = true;
        var first = new CrossOutlook(new(Kukuru, 8), strategy, [Deluxe], CrossOutlook.Even).Next(Stand());
        Assert.Equal((8, 8, 9), (first.Sum(g => g.Beds.Count), first.Sum(g => g.Crosses), first.Sum(g => g.Seeds)));
        Assert.Equal((1, 0), (first.Sum(g => g.Temporary.Count), first.Sum(g => g.Alone.Count)));

        // The one that's pulled out again stands in plain soil.
        Assert.Equal([(Soils.Best.Item, 8), (Soils.Potting, 1)], new CrossOutlook(new(Kukuru, 8), strategy, [Deluxe], CrossOutlook.Even).Takes(first).Soils.Select(s => (s.Key, s.Value)));
    }

    [Fact]
    public void PartnersThatStayArePlantedOnce()
    {
        // The figs stand for as many rounds of apples as it takes.
        var strategy = CrossStrategy.Of(Route);
        strategy.Crosses[Kukuru].Layout = CrossLayout.OtherStays;
        var plan = new CrossOutlook(new(Kukuru, 12), strategy, [Deluxe], CrossOutlook.Even).Dates(Stand())!;
        var figs = plan.Growths.Single(g => g.Crop == Fig);
        var apples = plan.Growths.Where(g => g.Crop == Apple).ToList();
        Assert.Equal((3, true), (figs.Beds.Count, figs.Stays));
        Assert.True(apples.Count >= 2);
        Assert.All(apples, a => Assert.Equal((5, false), (a.Beds.Count, a.Stays)));
        Assert.True(figs.To >= apples[^1].To);

        // Only the first time some beds stand alone.
        Assert.Equal((2, 0), (apples[0].Alone.Count + figs.Alone.Count, apples.Skip(1).Sum(a => a.Alone.Count)));
    }

    [Fact]
    public void ASeedCanGiveItselfBack()
    {
        // One Glazenut seed beside Apricots, until there are ten.
        const int Glazenut = 42;
        CrossStrategy strategy = new() { Crosses = { [Glazenut] = CrossRule.Of(CrossTable.Known.For(Glazenut).First(p => (p.One, p.Other) == (Apricot, Glazenut))) }, Starts = { [Glazenut] = 1 } };
        CrossOutlook outlook = new(new(Glazenut, 10), strategy, [Deluxe, Oblong], CrossOutlook.Even);
        CrossStand one = new(Now, c => c == Glazenut ? 1 : 99, []);
        Assert.InRange(outlook.Dates(one)!.Days, 20, 60);
        Assert.Null(outlook.Dates(one with { Seeds = c => c == Glazenut ? 0 : 99 }));

        // Once in a hundred plans the only seed is lost, and then the player gets another one.
        var tries = Enumerable.Range(0, 1000).Select(n => outlook.Try(one, n)).ToList();
        Assert.All(tries, t => Assert.NotNull(t));
        Assert.InRange(tries.Count(t => t!.Takes.Lost.Count > 0), 1, 40);
    }

    [Fact]
    public void GoesOnlyToTheGardensOfItsStrategy()
    {
        Estate one = new() { Id = Guid.NewGuid(), Nickname = "Amberdome" }, other = new() { Id = Guid.NewGuid(), Nickname = "Frostlantern" };
        CrossPatch[] patches = [new(one, PlanterKind.Deluxe), new(other, PlanterKind.Oblong)];
        var strategy = CrossStrategy.Of(Route);
        strategy.Homes = [other.Id];
        CrossOutlook outlook = new(new(Onion, 10), strategy, patches, CrossOutlook.Even), all = new(new(Onion, 10), CrossStrategy.Of(Route), patches, CrossOutlook.Even);
        Assert.Equal(["Frostlantern"], outlook.Dates(Stand())!.Growths.Select(g => g.Patch.Home!.Nickname).Distinct());

        // Twice the days, and fewer visits for each of them.
        var (alone, both) = (outlook.Dates(Stand())!, all.Dates(Stand())!);
        Assert.True(alone.Days > both.Days);
        Assert.True(alone.Visits / alone.Days < both.Visits / both.Days);
    }

    [Fact]
    public void SaysWhatItTakes()
    {
        var outlook = Outlook(1, true, Deluxe);
        var dates = outlook.Dates(Stand((Mimett, 4), (Kukuru, 4)))!;
        Assert.All(dates.Growths, g => Assert.Equal(Onion, g.Gives));

        // The crossed seeds are the plan's own, and the onion itself grows in the plain soil.
        var needs = outlook.Needs(dates.Growths, _ => new(), i => new(i == Soils.Best.Item ? 2 : 0));
        var crosses = dates.Growths.Where(g => !g.Grows).Sum(g => g.Crosses);
        Assert.Equal([(Soils.Best.Item, crosses, 2), (Soils.Potting, 2, 0)], needs.Select(n => (n.Item, n.Need, n.Have)));
        var first = outlook.Next(Stand());
        Assert.Equal(first.Sum(g => g.Beds.Count), outlook.Needs(first, _ => new(), _ => new()).Where(n => n.Crop is not null).Sum(n => n.Need));

        // Of what it crosses it only buys the seeds it starts with, even when some are there.
        var starts = outlook.Needs(first, _ => new(5), _ => new(), new Dictionary<int, int> { [Mimett] = 2, [Kukuru] = 0 });
        Assert.Equal((Mimett, 2, 2), (starts[0].Crop!.Id, starts[0].Need, starts[0].ToGet));
        Assert.DoesNotContain(starts, n => n.Crop?.Id == Kukuru);
    }

    [Fact]
    public void SaysNothingWithoutAPatchOrAWay()
    {
        Assert.Null(Outlook(1, false).Dates(Stand()));
        Assert.Null(Outlook(1, false, new CrossPatch(Amberdome, PlanterKind.Flowerpot)).Dates(Stand()));
        Assert.Null(new CrossOutlook(new(Onion, 1), CrossStrategy.Of(Route), [Deluxe], (_, _, _) => 0).Dates(Stand()));
        Assert.Null(new CrossOutlook(new(Krakka, 1), CrossStrategy.Of(Route), [Deluxe], CrossOutlook.Even).Dates(Stand()));
    }

    [Fact]
    public void CropsCanAlsoGrowFromBoughtSeeds()
    {
        CrossOutlook outlook = new(new(Onion, 10, Crops: true), new(), [Deluxe, Oblong], CrossOutlook.Even);
        var dates = outlook.Dates(new(Now, _ => 10, []))!;
        Assert.Equal(["Amberdome 8 of crop 50 until 10.5", "Frostlantern 2 of crop 50 until 10.5"], Say(dates.Growths));
        Assert.Equal([(Crops.Find(Onion)!.Seed, 10), (Soils.Potting, 10)], outlook.Needs(dates.Growths, _ => new(), _ => new()).Select(n => (n.Item, n.Need)));

        // Three of them bought are three fewer to grow.
        Assert.Equal(7, new CrossOutlook(new(Onion, 10, Crops: true), new() { BuysLast = 3 }, [Deluxe, Oblong], CrossOutlook.Even).Dates(new(Now, _ => 10, []))!.Growths.Sum(g => g.Beds.Count));

        // Without trying out the luck the plantings are the same, and there's one date.
        var plain = Outlook(10, false, Deluxe, Oblong).Dates(Stand(), 0)!;
        Assert.Equal(Say(Outlook(10, false, Deluxe, Oblong).Dates(Stand())!.Growths), Say(plain.Growths));
        Assert.Equal((plain.Early, plain.Growths.Max(g => g.To)), (plain.Late, plain.Late));
    }

    /// <summary>Whatever the strategy, no go at it uses a seed that isn't there or a bed twice.</summary>
    [Fact]
    public void PlansFromAnyStrategyHoldTogether()
    {
        var random = new Random(20261226);
        int[] kinds = [0, 0];
        for (var round = 0; round < 400; round++)
        {
            CrossStrategy strategy = new() { Crosses = Route.ToDictionary(c => c.Key, c => CrossRule.Of(c.Value)), LastSoil = random.Next(2) == 0 ? Soils.Potting : 7763u, BuysLast = random.Next(3) };
            foreach (var rule in strategy.Crosses.Values)
            {
                (rule.Layout, rule.Temporary, rule.Soil) = ((CrossLayout)random.Next(3), random.Next(2) == 0, Soils.ForCrossing[random.Next(3)].Item);
            }

            CrossPatch[] patches = [.. Enumerable.Range(1, random.Next(1, 4)).Select(n => new CrossPatch(Amberdome, (PlanterKind)random.Next(3), n, random.Next(2) == 0 ? Now.AddDays(random.Next(9)) : null))];
            CrossAim aim = new(Onion, random.Next(3, 15), random.Next(2) == 0);
            var (mimetts, kukurus) = (random.Next(6), random.Next(6));
            var stand = Stand((Mimett, mimetts), (Kukuru, kukurus));
            var plan = new CrossOutlook(aim, strategy, patches, CrossOutlook.Even).Dates(stand, 0);
            Assert.NotNull(plan);
            Dictionary<int, double> bags = new() { [Mimett] = mimetts, [Kukuru] = kukurus, [Onion] = 0 };
            foreach (var at in plan.Growths.SelectMany(g => new[] { g.From, g.To }).Distinct().Order())
            {
                foreach (var growth in plan.Growths.Where(g => !g.Grows && g.To == at && g.From < at))
                {
                    bags[growth.Gives] += growth.Likely;
                }

                foreach (var growth in plan.Growths.Where(g => g.From == at))
                {
                    kinds[growth.Stays ? 1 : 0]++;
                    Assert.True(growth.Patch.FreeAt is not { } free || growth.From >= free);
                    Assert.All(plan.Growths.Where(o => o != growth && o.Patch == growth.Patch && o.From <= at && o.To > at), o => Assert.True((o.Beds & growth.Beds).None, $"Round {round}"));
                    if (bags.TryGetValue(growth.Crop, out var left))
                    {
                        bags[growth.Crop] = left - growth.Seeds;
                        Assert.True(bags[growth.Crop] > -1e-6, $"Round {round} has no seed of {growth.Crop} left");
                    }
                }
            }

            Assert.True((aim.Crops ? plan.Growths.Where(g => g.Grows).Sum(g => g.Likely) : bags[Onion]) + 1e-6 >= aim.Wanted - strategy.BuysLast, $"Round {round}");
        }

        Assert.All(kinds, k => Assert.True(k > 500));
    }
}
