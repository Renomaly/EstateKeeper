#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Plans for crops that no two others give, which grow from bought or gathered seeds alone (specification approved by
/// Renomaly, 2026-12-26: "Create growing plan can be opened from any crop that can be grown"). Whole plans in the pretend
/// world, whose books are looked through at the end.
/// </summary>
public sealed class GardenStraightTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const WorldPatchKind Round = WorldPatchKind.Round, Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe;

    /// <summary>Gets every crop that grows in a garden patch and that no two others give.</summary>
    public static TheoryData<int> Straight => [.. Crops.All.Where(c => !c.PotOnly && CrossTable.Known.For(c.Id).Count == 0).Select(c => c.Id)];

    [Theory]
    [MemberData(nameof(Straight))]
    public void A_crop_that_is_never_crossed_grows_from_its_seeds(int id)
    {
        var crop = Crops.Find(id)!;
        var trial = new WorldTrial([[Deluxe], [Round]]);
        var wanted = Math.Min(CrossAim.MostOf(crop, crops: true), crop.Yields[0] * 20);
        var plan = trial.Start(crop, wanted, CrossWayKind.Balanced);
        Assert.Empty(plan.Strategy.Crosses);
        output.WriteLine($"{id}: {wanted} wanted, {plan.Strategy.Key}, limit {plan.Limits!.Gil}");
        trial.Play(() => plan.DoneAt is not null);

        // Where the crops are cheap, the way that grows them still has some of them bought.
        var bought = trial.World.Books.Count(crop.Item, WorldDeed.Bought).In;
        Assert.InRange(bought, 0, wanted / 2);
        trial.Fine(new(crop.Item, wanted - bought, plan.Limits!.Gil, SpareAtMost: Math.Max(2, bought)));
        output.WriteLine($"done in {trial.Days:0.0} days, {trial.World.Books.Spent} spent");
        Assert.True(trial.Days >= crop.Grows.TotalDays);
    }

    // Shards from seeds the player gathers, and Han Lemons from seeds that only come for Allied Seals. Shopping has the soil alone.
    [Theory]
    [InlineData(71, false, WorldDeed.Gathered)]
    [InlineData(71, true, WorldDeed.Gathered)]
    [InlineData(64, false, WorldDeed.Traded)]
    [InlineData(64, true, WorldDeed.Traded)]
    public void Shopping_leaves_to_the_player_what_they_gather_or_trade_for(int id, bool shops, WorldDeed got)
    {
        var crop = Crops.Find(id)!;
        var trial = new WorldTrial([[Oblong]]) { Gathers = got == WorldDeed.Gathered, Buys = shops ? Buying.ForThem : Buying.WhatsNext };
        var wanted = crop.Yields[0] * 9;
        var plan = trial.Start(crop, wanted, CrossWayKind.Balanced);
        trial.Play(() => plan.DoneAt is not null);
        trial.Fine(new(crop.Item, wanted, plan.Limits!.Gil, SpareAtMost: 2));
        Assert.Equal(0, trial.World.Books.Count(crop.Seed, WorldDeed.Bought).In);
        Assert.True(trial.World.Books.Count(crop.Seed, got).In > 0);
    }
}
#endif
