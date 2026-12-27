using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Growing a crop that no two others give (specification approved by Renomaly, 2026-12-26: "Create growing plan can be opened from any crop that can be grown").</summary>
public partial class CrossWaysTests
{
    /// <summary>Gets every crop that grows in a garden patch and that no two others give.</summary>
    public static TheoryData<int> Plain => [.. Crops.All.Where(c => !c.PotOnly && CrossTable.Known.For(c.Id).Count == 0).Select(c => c.Id)];

    private CrossAsking Straight(int crop, int wanted, bool gathers = false) =>
        new CrossCourse([], [deluxe.Home!, oblong.Home!], Held, null, Now).Asking(CrossTable.Known, new(crop, wanted, Crops: true), [deluxe, oblong], i => Offer(i).For(gathers), long.MaxValue);

    [Fact]
    public void AFlowerIsForFlowerpotsAndEveryOtherCropForPatches()
    {
        Assert.Equal((81, 27), (Crops.All.Count(c => !c.PotOnly), Crops.All.Count(c => c.PotOnly)));
        Assert.Equal(32, Plain.Count);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void ACropThatIsNeverCrossedGrowsFromItsSeeds(int crop)
    {
        var (wanted, one) = (40, Crops.Find(crop)!);
        offers[one.Seed] = new(0, 500, true, CanGather: true);
        offers[one.Item] = new(0, 5_000);
        var asking = Straight(crop, wanted);
        var ways = CrossWays.Of(asking);
        var best = ways.Best!;
        Assert.Empty(best.Strategy.Crosses);
        Assert.Equal("From bought seeds", CrossPage.About(best, asking.Aim, ways));
        Assert.True(best.Spend < ways[CrossWayKind.Buy].Spend, $"{best.Spend} isn't less than {ways[CrossWayKind.Buy].Spend}");

        // As many seeds as the soil it stands in needs for the crops that aren't bought, and no more.
        var (seeds, soil) = (best.Needs.Single(n => n.Item == one.Seed).Need, best.Strategy.LastSoil);
        Assert.Equal((int)Math.Ceiling((wanted - best.Strategy.BuysLast) / (double)one.YieldIn(soil)), seeds);
        Assert.True(best.Dates!.Days >= one.Grows.TotalDays, $"{best.Dates.Days} days for a crop that takes {one.Grows.TotalDays}");

        // Whoever gathers the seeds spends nothing on them.
        asking = Straight(crop, wanted, gathers: true);
        ways = CrossWays.Of(asking);
        Assert.Equal("From gathered seeds", CrossPage.About(ways.Best!, asking.Aim, ways));
        Assert.Equal(0, ways.Best!.Needs.Single(n => n.Item == one.Seed).Offer.Costs);

        // And with seeds in the bags there's nothing to buy.
        offers[one.Seed] = new(40, 500, true, CanGather: true);
        asking = Straight(crop, wanted);
        ways = CrossWays.Of(asking);
        Assert.Equal("From your own seeds", CrossPage.About(ways[CrossWayKind.Balanced], asking.Aim, ways));
    }

    [Fact]
    public void ACropThatIsCheaperToBuyIsBought()
    {
        var cheap = Crops.Find(Krakka)!;
        offers[cheap.Item] = new(0, 40);
        var ways = CrossWays.Of(Straight(Krakka, 10));
        Assert.Equal((CrossWayKind.Buy, 400), (ways.Best!.Kind, ways.Best.Spend));
    }

    [Fact]
    public void ACropWhoseSeedsNobodyHasIsBoughtOrCantBeHad()
    {
        var crop = Crops.All.First(c => !c.PotOnly && CrossTable.Known.For(c.Id).Count == 0 && !offers.ContainsKey(c.Seed));
        offers[crop.Item] = new(0, 5_000);
        Assert.Equal((CrossWayKind.Buy, 1), (CrossWays.Of(Straight(crop.Id, 10)).Best!.Kind, CrossWays.Of(Straight(crop.Id, 10)).All.Count));
        offers.Remove(crop.Item);
        Assert.Null(CrossWays.Of(Straight(crop.Id, 10)).Best);
    }

    [Theory]
    [InlineData(Onion, true, 99)]
    [InlineData(Mimett, true, 891)]
    [InlineData(71, true, 999)]
    [InlineData(71, false, 99)]
    public void APlanIsForWhatNinetyNineBedsGive(int crop, bool crops, int most) => Assert.Equal(most, CrossAim.MostOf(Crops.Find(crop)!, crops));

    // Whoever wants something else isn't sent for Allied Seals.
    [Fact]
    public void SeedsForSealsAreForThoseWhoWantThatCrop()
    {
        const int Lemon = 64;
        var seals = new SeedOffer { Trade = "15 Allied Seals" };
        offers[Seed(Lemon)] = seals;
        offers[Crops.Find(Lemon)!.Item] = new(0, 5_000);
        var asking = Straight(Lemon, 10);
        var ways = CrossWays.Of(asking);
        Assert.Equal((CrossWayKind.Balanced, "From traded seeds"), (ways.Best!.Kind, CrossPage.About(ways.Best, asking.Aim, ways)));
        Assert.Equal(seals, ways.Best.Needs.Single(n => n.Item == Seed(Lemon)).Offer);

        // Every parent of the crop for seals, and no seeds of its own to buy.
        foreach (var parent in CrossTable.Known.For(Mimett).SelectMany(p => new[] { p.One, p.Other }).Distinct())
        {
            offers[Seed(parent)] = seals;
        }

        Assert.DoesNotContain(CrossWays.Of(Straight(Mimett, 10)).All, w => w.Kind != CrossWayKind.Buy);
    }
}
