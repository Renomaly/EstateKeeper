using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class WardFerryTests
{
    // Plot 14 of the Lavender Beds (DalamudQA's log, 2026-12-23).
    private static readonly Vector3 Plot14 = new(50.254536f, 17.81252f, 43.38225f);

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

    [Theory]
    [InlineData(27, 14, true)]
    [InlineData(27, 15, false)]
    [InlineData(26, 14, false)]
    [InlineData(27, 0, false)]
    [InlineData(27, -1, false)]
    public void Only_on_the_plot_itself_is_there_nothing_for_Lifestream_to_do(int currentWard, int currentPlot, bool expected) =>
        Assert.Equal(expected, WardFerry.IsOnPlot(27, 14, currentWard, currentPlot));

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
    public void APathThatStopsBelowThePlotDoesNotLeadThere()
    {
        Assert.False(WardFerry.LeadsTo([new(92.14821f, 7.25f, 77.11051f), new(92f, 7.25f, 77.25f), Plot14], Plot14));
        Assert.False(WardFerry.LeadsTo([Plot14 with { Y = 7.25f }, Plot14], Plot14));
        Assert.False(WardFerry.LeadsTo([], Plot14));
    }

    [Fact]
    public void APathThatGetsThereOrStopsAFewYalmsShortDoes()
    {
        Assert.True(WardFerry.LeadsTo([new(80f, 17f, 60f), Plot14, Plot14], Plot14));
        Assert.True(WardFerry.LeadsTo([new(80f, 17f, 60f), Plot14 + new Vector3(5f, -2f, 5f), Plot14], Plot14));
    }

    [Fact]
    public void AShardWithNoWayToThePlotMakesRoomForTheNextNearest()
    {
        HousingShardSpot nearest = new(1, "Nearest", new(90, 70)), next = new(2, "Next", new(0, 110)), subdivision = new(3, "Subdivision", new(-750, -650));
        HousingShardSpot[] shards = [subdivision, next, nearest];
        Assert.Equal(nearest, WardFerry.ShardFor(Plot14, shards, new HashSet<uint>()));
        Assert.Equal(next, WardFerry.ShardFor(Plot14, shards, new HashSet<uint> { 1 }));

        // The other part of the ward is no place to walk from.
        Assert.Null(WardFerry.ShardFor(Plot14, shards, new HashSet<uint> { 1, 2 }));
    }

    [Fact]
    public void AmongTheOthersTheShortestWalkWins()
    {
        HousingShardSpot below = new(1, "Below the bank", new(92, 77)), round = new(2, "Right round", new(40, 60)), east = new(3, "East", new(0, 110));
        ShardWay[] ways =
        [
            new(below, Plot14, [new(92f, 7.25f, 77.25f), Plot14]),
            new(round, Plot14, [new(40f, 17f, 60f), new(-150f, 17f, 60f), Plot14, Plot14]),
            new(east, Plot14, [new(0f, 30f, 110f), new(0f, 17f, 110f)]),
            new(east, Plot14, [new(0f, 17f, 110f), Plot14, Plot14]),
        ];
        var best = WardFerry.ShortestWay(ways)!.Value;
        Assert.Equal(east, best.Way.Shard);
        Assert.InRange(best.Length, 80, 90);
        Assert.Null(WardFerry.ShortestWay(ways[..1]));
    }

    [Fact]
    public void AShardToStartFromIsOneThatCanBeReachedOnFoot()
    {
        // Outside plot 14: no way to the nearest shard, but one to the next (DalamudQA, 2026-12-23).
        Vector3 me = new(49.02956f, 18.039835f, 43.491558f), southeastAt = new(92f, 7.25f, 77.25f), eastAt = new(81f, 23.6f, -28f), farAt = new(-40f, 18f, -170f);
        ShardWay southeast = new(new(1, "Southeast", new(92, 77)), southeastAt, [me, new(76.75f, 19.75f, 44.25f), southeastAt]);
        ShardWay east = new(new(2, "East", new(81, -28)), eastAt, [me, new(76.75f, 19.75f, 44.25f), eastAt, eastAt]);
        ShardWay far = new(new(3, "Far", new(-40, -170)), farAt, [me, farAt, farAt]);
        var best = WardFerry.ShortestWay([southeast, far, east], WardFerry.MaxWayToShard)!.Value;
        Assert.Equal((east.Shard, eastAt), (best.Way.Shard, best.Way.To));
        Assert.Null(WardFerry.ShortestWay([southeast, far], WardFerry.MaxWayToShard));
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
