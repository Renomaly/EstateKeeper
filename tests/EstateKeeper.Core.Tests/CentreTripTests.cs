using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Tests;

/// <summary>Whether shopping on another data centre is worth the trip.</summary>
public class CentreTripTests
{
    private const uint Home = 1, East = 2, West = 3;

    private static string? CentreOf(uint world) => world switch { East => "East", West => "West", _ => null };

    private static AggregatedPrice Price(long? here, long? there, uint world = East) => new()
    {
        ItemId = 7,
        MinDataCentre = here is { } h ? new(h, Home) : null,
        MinRegion = there is { } t ? new(t, world) : null,
    };

    [Fact]
    public void ItGoesWhereItSavesTheMost()
    {
        var trip = CentreTrip.Of([(Price(10_000, 4_000), 2), (Price(50_000, 20_000, West), 1), (Price(3_000, 3_000, Home), 5)], CentreOf);

        Assert.Equal(("West", 3, 0), (trip.Centre, trip.Known, trip.OnlyThere));
        Assert.Equal((MarketRun.WithTax(10_000) * 2) + MarketRun.WithTax(50_000) + (MarketRun.WithTax(3_000) * 5), trip.Here);
        Assert.Equal(MarketRun.WithTax(50_000) - MarketRun.WithTax(20_000), trip.Saves);
    }

    [Fact]
    public void WithNothingCheaperElsewhereThePlayerStays()
    {
        var trip = CentreTrip.Of([(Price(10_000, 10_000, Home), 1), (Price(500, 500, East), 1), (Price(900, null), 0)], CentreOf);

        Assert.Null(trip.Centre);
        Assert.Equal((0, 2), (trip.Saves, trip.Known));
    }

    [Fact]
    public void WhatNobodySellsAtHomeIsCounted()
    {
        var trip = CentreTrip.Of([(Price(null, 4_000), 1), (Price(null, null), 1)], CentreOf);

        Assert.Equal((0L, 1, 1), (trip.Here, trip.OnlyThere, trip.Known));
    }

    /// <summary>An item in high quality only has a price too.</summary>
    [Fact]
    public void HighQualityCountsWhenItIsCheaper()
    {
        var trip = CentreTrip.Of([(new AggregatedPrice { ItemId = 7, MinDataCentreHq = new(8_000, Home), MinRegion = new(9_000, East), MinRegionHq = new(2_000, West) }, 1)], CentreOf);

        Assert.Equal(("West", MarketRun.WithTax(8_000) - MarketRun.WithTax(2_000)), (trip.Centre, trip.Saves));
    }
}
