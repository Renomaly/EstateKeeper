using System.Numerics;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Real places in the Goblet and Mist, and where vnavmesh's paths to them end (Renomaly's stuck run, 2026-12-22).
/// </summary>
public class MerchantApproachTests
{
    private static readonly Vector3 Main = new(11.06f, 0f, -87.25f);
    private static readonly Vector3 Subdivision = new(-616.75f, 0f, -692.94f);
    private static readonly HousingShardSpot Exchange = new(1966113, "Goblet Exchange", new Vector2(7f, -128f));
    private static readonly HousingShardSpot ExchangeSubdivision = new(1966121, "Goblet Exchange Subdivision", new Vector2(-576f, -711f));

    [Fact]
    public void A_path_that_ends_a_floor_below_the_merchant_does_not_reach_them() =>
        Assert.False(MerchantApproach.Reaches([new(-576f, -8f, -711f), new(-621f, -7.25f, -692.96f), Subdivision], Subdivision));

    [Fact]
    public void Right_below_the_merchant_is_not_there_either() =>
        Assert.False(MerchantApproach.Reaches([new(0f, -4f, 0f), new(0f, -4f, 1f), Vector3.Zero], Vector3.Zero));

    [Fact]
    public void A_merchant_behind_a_counter_is_reached()
    {
        Assert.True(MerchantApproach.Reaches([new(7f, -8f, -128f), new(13.2f, 0f, -87.5f), Main], Main));
        Assert.True(MerchantApproach.Reaches([Vector3.Zero, new(0f, 0.2f, 5.4f), new(0f, 0f, 10f)], new Vector3(0f, 0f, 10f)));
    }

    [Fact]
    public void A_path_all_the_way_reaches_and_no_path_does_not()
    {
        Assert.True(MerchantApproach.Reaches([new(1f, 0f, 1f), Main, Main], Main));
        Assert.False(MerchantApproach.Reaches([], Main));
    }

    [Fact]
    public void The_shard_nearest_any_of_the_merchants_spots_is_best_until_it_is_a_dead_end()
    {
        HousingShardSpot[] shards = [ExchangeSubdivision, Exchange];

        Assert.Equal(Exchange, MerchantApproach.Best(shards, [Main, Subdivision], new HashSet<uint>())!.Value.Shard);
        Assert.Equal(ExchangeSubdivision, MerchantApproach.Best(shards, [Main, Subdivision], new HashSet<uint> { Exchange.Row })!.Value.Shard);
        Assert.Null(MerchantApproach.Best(shards, [Main, Subdivision], new HashSet<uint> { Exchange.Row, ExchangeSubdivision.Row }));
    }
}
