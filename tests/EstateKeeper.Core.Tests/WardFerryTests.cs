using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class WardFerryTests
{
    private static FerryStart Start(
        ResidentialDistrict? here = ResidentialDistrict.LavenderBeds,
        int ward = 3,
        ResidentialDistrict to = ResidentialDistrict.LavenderBeds,
        int toWard = 12,
        float? skipper = null,
        float? shard = 50f,
        bool dock = false,
        bool sameWorld = true) =>
        new(sameWorld, here, ward, to, toWard, skipper, shard, dock);

    [Fact]
    public void OtherWorldsAndDistrictsGoToLifestream()
    {
        Assert.Equal(FerryRoute.Lifestream, WardFerry.Plan(Start(sameWorld: false)));
        Assert.Equal(FerryRoute.Lifestream, WardFerry.Plan(Start(here: ResidentialDistrict.Mist)));
        Assert.Equal(FerryRoute.Lifestream, WardFerry.Plan(Start(here: null, ward: 0)));
    }

    [Fact]
    public void SameWardNeverChangesWard()
    {
        Assert.Equal(FerryRoute.SameWard, WardFerry.Plan(Start(ward: 12)));
        Assert.Equal(FerryRoute.SameWard, WardFerry.Plan(Start(ResidentialDistrict.Mist, 12, ResidentialDistrict.Mist, 12)));
    }

    [Theory]
    [InlineData(ResidentialDistrict.Mist)]
    [InlineData(ResidentialDistrict.Goblet)]
    [InlineData(ResidentialDistrict.Empyreum)]
    public void DistrictsWithoutASkipperGoToLifestream(ResidentialDistrict district) =>
        Assert.Equal(FerryRoute.Lifestream, WardFerry.Plan(Start(district, 3, district, 12, skipper: 5f)));

    [Fact]
    public void WalksToASkipperInSight()
    {
        Assert.Equal(FerryRoute.WalkToSkipper, WardFerry.Plan(Start(skipper: 30f, shard: 10f)));
        Assert.Equal(FerryRoute.WalkToSkipper, WardFerry.Plan(Start(to: ResidentialDistrict.Shirogane, here: ResidentialDistrict.Shirogane, skipper: 20f, shard: null)));
    }

    [Fact]
    public void TakesTheShardWhenThatIsQuicker()
    {
        // Renomaly: "Use shard to skipper if its closest".
        Assert.Equal(FerryRoute.ShardToSkipper, WardFerry.Plan(Start(skipper: 120f, shard: 10f)));
        Assert.Equal(FerryRoute.ShardToSkipper, WardFerry.Plan(Start(skipper: null, shard: 60f)));
    }

    [Fact]
    public void ByTheDockShardItWalksToTheSkipper()
    {
        Assert.Equal(FerryRoute.WalkToSkipper, WardFerry.Plan(Start(skipper: null, shard: 15f, dock: true)));
        Assert.Equal(FerryRoute.WalkToSkipper, WardFerry.Plan(Start(skipper: 120f, shard: 10f, dock: true)));
    }

    [Fact]
    public void NothingInReachGoesToLifestream() =>
        Assert.Equal(FerryRoute.Lifestream, WardFerry.Plan(Start(skipper: null, shard: 150f)));

    [Fact]
    public void DockShardsAreTheSkippersOwn()
    {
        Assert.Equal(1966103u, WardFerry.DockShard(ResidentialDistrict.LavenderBeds, false));
        Assert.Equal(1966111u, WardFerry.DockShard(ResidentialDistrict.LavenderBeds, true));
        Assert.Equal(1966129u, WardFerry.DockShard(ResidentialDistrict.Shirogane, false));
        Assert.Equal(1966139u, WardFerry.DockShard(ResidentialDistrict.Shirogane, true));
        Assert.Null(WardFerry.DockShard(ResidentialDistrict.Mist, false));
    }

    [Fact]
    public void HopsToThePlotShardOnlyWhenItSavesAWalk()
    {
        Assert.False(WardFerry.HopToPlotShard(60f, 30f, false));
        Assert.True(WardFerry.HopToPlotShard(200f, 30f, false));
        Assert.False(WardFerry.HopToPlotShard(200f, 30f, true));
    }

    [Fact]
    public void MountsForLongerWalksOnly()
    {
        Assert.True(WardFerry.ShouldMount(60f, mounted: false, alreadyTried: false));
        Assert.False(WardFerry.ShouldMount(20f, mounted: false, alreadyTried: false));
        Assert.False(WardFerry.ShouldMount(60f, mounted: true, alreadyTried: false));
        Assert.False(WardFerry.ShouldMount(60f, mounted: false, alreadyTried: true));
    }
}
