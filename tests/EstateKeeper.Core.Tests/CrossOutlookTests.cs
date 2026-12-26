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

    private static CrossOutlook Outlook(int wanted, bool crops, params CrossPatch[] patches) => new(new(Onion, wanted, crops), Route, patches, CrossOutlook.Even(Soils.Best));

    private static CrossStand Stand(params (int Crop, int Seeds)[] seeds) => new(Now, c => seeds.Where(s => s.Crop == c).Sum(s => s.Seeds), []);

    private static double Days(DateTimeOffset at) => (at - Now).TotalDays;

    private static string Say(CrossGrowth g) => $"{g.Patch.Home!.Nickname} {g.Beds} of {(g.Pair is null ? "crop " : string.Empty)}{g.Gives} until {Days(g.To):0.#}";

    [Fact]
    public void ACrossGivesHalfOfEachUntilTheHarvestsSayMore()
    {
        var chance = CrossOutlook.Even(Soils.Best);
        Assert.Equal((0.89, 0.445, 0.445, 0), (chance(Route[Kukuru], Kukuru), chance(Route[Onion], Onion), chance(Route[Onion], Apricot), chance(Route[Onion], Krakka)));
    }

    [Fact]
    public void ThePartsComeBeforeTheOnions()
    {
        var first = Outlook(10, false, Deluxe, Oblong).Next(Stand());
        Assert.Equal(["Amberdome 8 of 46 until 5.5", "Frostlantern 6 of 36 until 5.5"], first.Select(Say));
        Assert.Equal((7, 5), (first[0].UpTo, first[1].UpTo));
        Assert.Equal((3.115, 4.45), (Math.Round(first[0].Likely, 3), Math.Round(first[1].Likely, 3)));

        // With enough of both in the bags the onions come first, and the other patch grows what runs out.
        Assert.Equal(["Amberdome 8 of 50 until 6.5", "Frostlantern 6 of 46 until 5.5"], Outlook(10, false, Deluxe, Oblong).Next(Stand((Mimett, 4), (Kukuru, 5))).Select(Say));
    }

    [Fact]
    public void ThreeSeedsAndFourFillSevenBeds()
    {
        var onions = Outlook(10, false, Deluxe).Next(Stand((Mimett, 3), (Kukuru, 4))).Single();
        Assert.Equal((7, 6, Kukuru, Mimett), (onions.Beds, onions.UpTo, onions.Pair!.One, onions.Pair.Other));

        // Two and four would leave three beds bare, so it grows more of the one that's missing.
        Assert.Equal(Mimett, Outlook(10, false, Deluxe).Next(Stand((Mimett, 2), (Kukuru, 4))).Single().Gives);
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
        CrossGrowth onions = new(Deluxe, Route[Onion], Onion, 8, Now.AddDays(-3), Now.AddDays(3), 3.1);

        // Enough is on the way, so the other patch stays free for the player.
        Assert.Empty(outlook.Next(Stand() with { Growing = [onions] }));
        Assert.Equal(Mimett, Outlook(10, false, Deluxe, Oblong).Next(Stand() with { Growing = [onions] }).Single().Gives);
        Assert.False(outlook.Done(Stand((Onion, 2))));
        Assert.True(outlook.Done(Stand((Onion, 3))));
    }

    [Fact]
    public void OnlyTheFirstBedIsNeverCrossed()
    {
        // Its second half still stands, and every bed of that had a neighbour.
        CrossGrowth half = new(Deluxe, Route[Onion], Onion, 4, Now.AddDays(-5), Now.AddDays(1), 0) { First = false };
        Assert.Equal((4, 3), (half.UpTo, (half with { First = true }).UpTo));
        Assert.Equal(4, new CrossGrowth(Deluxe, null, Onion, 4, Now, Now.AddDays(1), 0).UpTo);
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
        Assert.Equal(10, crops.Growths.Where(g => g.Pair is null).Sum(g => g.Beds));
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
        Assert.Equal(["Amberdome 8 of crop 50 until 10.5", "Frostlantern 2 of crop 50 until 10.5"], dates.Growths.Select(Say));
        Assert.Equal((dates.Early, dates.Early), (dates.Middle, dates.Late));

        // Eight have been harvested before.
        Assert.Equal(["Amberdome 2 of crop 50 until 10.5"], Outlook(10, true, Deluxe, Oblong).Next(Stand((Onion, 5)) with { Grown = 8 }).Select(Say));
    }

    [Fact]
    public void SaysWhatItTakes()
    {
        var outlook = Outlook(1, true, Deluxe);
        var dates = outlook.Dates(Stand((Mimett, 4), (Kukuru, 4)))!;
        Assert.Equal([Onion, Onion], dates.Growths.Select(g => g.Gives));

        // The crossed seeds are the plan's own, and the onion itself grows in the plain soil.
        var needs = outlook.Needs(dates.Growths, _ => new(), i => new(i == Soils.Best.Item ? 2 : 0), Soils.Best);
        Assert.Equal([(Soils.Best.Item, dates.Growths[0].UpTo, 2), (Soils.Potting, 2, 0)], needs.Select(n => (n.Item, n.Need, n.Have)));
        var all = outlook.Needs(outlook.Next(Stand()), _ => new(), _ => new(), Soils.Best);
        Assert.Equal(outlook.Next(Stand())[0].Beds, all.Where(n => n.Crop is not null).Sum(n => n.Need));
    }

    [Fact]
    public void SaysNothingWithoutAPatchOrAWay()
    {
        Assert.Null(Outlook(1, false).Dates(Stand()));
        Assert.Null(Outlook(1, false, new CrossPatch(Amberdome, PlanterKind.Flowerpot)).Dates(Stand()));
        Assert.Null(new CrossOutlook(new(Onion, 1), Route, [Deluxe], (_, _) => 0).Dates(Stand()));
        Assert.Throws<ArgumentException>(() => new CrossOutlook(new(Krakka, 1), Route, [Deluxe], CrossOutlook.Even(Soils.Best)));
    }

    [Fact]
    public void CropsCanAlsoGrowFromBoughtSeeds()
    {
        CrossOutlook outlook = new(new(Onion, 10, Crops: true), new Dictionary<int, CrossPair>(), [Deluxe, Oblong], CrossOutlook.Even(Soils.Best));
        var dates = outlook.Dates(Stand())!;
        Assert.Equal(["Amberdome 8 of crop 50 until 10.5", "Frostlantern 2 of crop 50 until 10.5"], dates.Growths.Select(Say));
        Assert.Equal([(Crops.Find(Onion)!.Seed, 10), (Soils.Potting, 10)], outlook.Needs(dates.Growths, _ => new(), _ => new(), Soils.Best).Select(n => (n.Item, n.Need)));

        // Without trying out the luck the plantings are the same, and there's one date.
        var plain = Outlook(10, false, Deluxe, Oblong).Dates(Stand(), luck: false)!;
        Assert.Equal(Outlook(10, false, Deluxe, Oblong).Dates(Stand())!.Growths.Select(Say), plain.Growths.Select(Say));
        Assert.Equal((plain.Early, plain.Growths.Max(g => g.To)), (plain.Late, plain.Late));
    }

    [Fact]
    public void TheRouteAlsoCrossesWhatIsInTheBags()
    {
        CrossRequest request = new(Onion, 10, CrossGoal.FewestDays, [Deluxe, Oblong], c => c is Mimett ? new(50) : c is Kukuru or Onion ? new() : new(0, 10, true), _ => new(0, 10, true), Now);
        Assert.DoesNotContain(CrossPlanner.Plan(Table, request)!.Steps.SelectMany(s => s.Beds), b => b.Gives.Id == Mimett);
        Assert.Equal([Kukuru, Mimett, Onion], CrossPlanner.Route(Table, request)!.Keys.Order());
        Assert.Null(CrossPlanner.Route(CrossTable.Empty, request));
    }
}
