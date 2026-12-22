using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Pieces in a house's yard are remembered apart from the inside, and count as placed.</summary>
public class YardStockTests
{
    private const uint FlowerBed = 100;
    private const uint Chair = 5;
    private static readonly Guid House = Guid.NewGuid();
    private static readonly string Indoor = $"estate:{House}:storeroom";

    private static FurnishingStock Stock(string key, StockPlace place, Guid estate, Dictionary<uint, int> items) =>
        new() { Key = key, Place = place, Label = "your house", EstateId = estate, Items = items };

    private static ItemAvailability FlowerBeds(List<FurnishingStock> stocks) =>
        Availability.For(FlowerBed, 3, stocks, 1, Guid.NewGuid(), House, [], new AvailabilityOptions());

    [Fact]
    public void PlacedYardPiecesHaveNothingToRetrieve()
    {
        // What the owner saw: three beds remembered in the storeroom, already placed in the yard.
        var stocks = new List<FurnishingStock> { Stock(Indoor, StockPlace.Storeroom, House, new() { [FlowerBed] = 3, [Chair] = 1 }) };
        Assert.Equal(3, FlowerBeds(stocks).ToRetrieve);

        Assert.True(YardStock.Separate(stocks, House, Indoor, "your yard", id => id == FlowerBed));
        FurnishingInventory.Record(stocks, Stock(YardStock.PlacedKey(House), StockPlace.PlacedOutdoors, House, new() { [FlowerBed] = 3 }));
        FurnishingInventory.Record(stocks, Stock(YardStock.StoreroomKey(House), StockPlace.Storeroom, House, []));

        var after = FlowerBeds(stocks);
        Assert.Equal(3, after.Counted);
        Assert.Equal(0, after.ToRetrieve);
        Assert.Equal(3, FurnishingInventory.Owned(stocks, FlowerBed));
        Assert.Equal(1, FurnishingInventory.Owned(stocks, Chair));
    }

    [Fact]
    public void SeparatingKeepsPiecesOnceAndRunsOnce()
    {
        var stocks = new List<FurnishingStock> { Stock(Indoor, StockPlace.Storeroom, House, new() { [FlowerBed] = 3, [Chair] = 1 }) };

        Assert.True(YardStock.Separate(stocks, House, Indoor, "your yard", id => id == FlowerBed));
        Assert.False(YardStock.Separate(stocks, House, Indoor, "your yard", id => id == FlowerBed));
        Assert.Equal(3, FurnishingInventory.Owned(stocks, FlowerBed));
        Assert.Equal(3, stocks.Single(s => s.Key == YardStock.StoreroomKey(House)).Items[FlowerBed]);
    }

    [Fact]
    public void SeparatingKeepsANewerOutdoorStoreroom()
    {
        var stocks = new List<FurnishingStock>
        {
            Stock(Indoor, StockPlace.Storeroom, House, new() { [FlowerBed] = 3 }),
            Stock(YardStock.StoreroomKey(House), StockPlace.Storeroom, House, new() { [FlowerBed] = 1 }),
        };

        Assert.True(YardStock.Separate(stocks, House, Indoor, "your yard", id => id == FlowerBed));
        Assert.Equal(1, FurnishingInventory.Owned(stocks, FlowerBed));
    }

    [Fact]
    public void ALeftoverReadOfAnotherYardIsNotRecorded()
    {
        var other = Guid.NewGuid();
        var stocks = new List<FurnishingStock> { Stock(YardStock.PlacedKey(other), StockPlace.PlacedOutdoors, other, new() { [FlowerBed] = 3 }) };
        var same = new Dictionary<uint, int> { [FlowerBed] = 3 };

        Assert.True(YardStock.IsAnotherYard(stocks, House, StockPlace.PlacedOutdoors, same));
        Assert.False(YardStock.IsAnotherYard(stocks, other, StockPlace.PlacedOutdoors, same));
        Assert.False(YardStock.IsAnotherYard(stocks, House, StockPlace.PlacedOutdoors, new Dictionary<uint, int> { [FlowerBed] = 2 }));
        Assert.False(YardStock.IsAnotherYard(stocks, House, StockPlace.PlacedOutdoors, new Dictionary<uint, int>()));
    }
}
