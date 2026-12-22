using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

/// <summary>Owned pieces already the design's colour need no dye (Renomaly, 2026-12-21).</summary>
public class AlreadyDyedTests
{
    private const string Layout = """
        {
          "interiorFurniture": [
            { "itemId": 8789, "name": "Armoire", "properties": { "color": "6A4B3700" } },
            { "itemId": 8789, "name": "Armoire", "properties": { "color": "6A4B3700" } },
            { "itemId": 20734, "name": "Hingan Bookshelf", "properties": { "color": "6A4B3700" } },
            { "itemId": 15976, "name": "Combed Wool Rug", "properties": { "color": "3B4D3C00" } },
            { "itemId": 15976, "name": "Combed Wool Rug", "properties": { } },
            { "itemId": 5000, "name": "Table", "attachments": [ { "itemId": 6000, "name": "Vase", "properties": { "color": "3B4D3C00" } } ] }
          ]
        }
        """;

    private const uint Brown = 10;
    private const uint Green = 20;
    private const uint Spectrum = 52255;
    private const uint OtherDye = 52256;

    [Fact]
    public void ReadsWhichPieceTakesWhichColour()
    {
        var pieces = ReMakePlaceLayout.DyedPieces(Layout);
        Assert.Contains(new LayoutDyedPiece(8789, 0x6A4B37, 2), pieces);
        Assert.Contains(new LayoutDyedPiece(20734, 0x6A4B37, 1), pieces);
        Assert.Contains(new LayoutDyedPiece(15976, 0x3B4D3C, 1), pieces);
        Assert.Contains(new LayoutDyedPiece(6000, 0x3B4D3C, 1), pieces);
        Assert.Equal(4, pieces.Count);
    }

    [Fact]
    public void DyeTotalsAreUnchanged()
    {
        var dyes = ReMakePlaceLayout.Dyes(Layout);
        Assert.Equal([new LayoutDye(0x6A4B37, 3), new LayoutDye(0x3B4D3C, 2)], dyes);
    }

    [Fact]
    public void CountsOwnedPiecesOfTheRightColourUpToWhatTheDesignDyes()
    {
        var pieces = new List<DyedPiece>
        {
            new() { ItemId = 8789, Stain = Brown, DyeItemId = Spectrum, Count = 2 },
            new() { ItemId = 20734, Stain = Brown, DyeItemId = Spectrum, Count = 1 },
            new() { ItemId = 15976, Stain = Green, DyeItemId = OtherDye, Count = 1 },
        };
        var stocks = new List<FurnishingStock>
        {
            Stock("bags", (8789, 5, Brown, 3)),            // three brown armoires, the design dyes two
            Stock("retainer", (20734, 1, Green, 1)),        // a bookshelf, but the wrong colour
            Stock("placed", (15976, 1, Green, 1)),          // a rug already green, other dye item
        };

        Assert.Equal(2, FurnishingInventory.AlreadyDyed(stocks, pieces, Spectrum));
        Assert.Equal(1, FurnishingInventory.AlreadyDyed(stocks, pieces, OtherDye));
        Assert.Equal(0, FurnishingInventory.AlreadyDyed(stocks, null, Spectrum));
    }

    [Fact]
    public void ADyeChangeIsAChangeToRemember()
    {
        var stocks = new List<FurnishingStock>();
        Assert.True(FurnishingInventory.Record(stocks, Stock("bags", (8789, 1, 0, 0))));
        Assert.Null(stocks[0].Dyed);
        Assert.True(FurnishingInventory.Record(stocks, Stock("bags", (8789, 1, Brown, 1))));
        Assert.False(FurnishingInventory.Record(stocks, Stock("bags", (8789, 1, Brown, 1))));
        Assert.True(FurnishingInventory.Record(stocks, Stock("bags", (8789, 1, Green, 1))));
        Assert.Equal(1, stocks[0].Dyed![FurnishingInventory.DyedKey(8789, Green)]);
    }

    private static FurnishingStock Stock(string key, params (uint Item, int Count, uint Stain, int DyedCount)[] items) => new()
    {
        Key = key,
        Place = StockPlace.Bags,
        Label = key,
        Items = items.ToDictionary(i => i.Item, i => i.Count),
        Dyed = items.Where(i => i.DyedCount > 0).ToDictionary(i => FurnishingInventory.DyedKey(i.Item, i.Stain), i => i.DyedCount),
    };
}
