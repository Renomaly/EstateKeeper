using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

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
    public void AFinishedHouseSetsNoDyesAside()
    {
        // DalamudQA on PR 79, 2026-12-22: 85 pieces already dyed and 456 dyes in the bags still set 85 dyes aside.
        var a = DyeLine(85, alreadyDyed: 85, bags: 456);

        Assert.Equal((85, 85, 0), (a.Required, a.Counted, a.Missing));
        Assert.Equal((85, 0), (a.AlreadyDyed, a.SetAside));
        var line = new WishlistItem { ItemId = Spectrum, Quantity = 85 };
        Assert.Equal(456, DecorProjects.Surplus(line, new Dictionary<uint, int> { [Spectrum] = 456 }, a.AlreadyDyed));
    }

    [Fact]
    public void OnlyThePiecesNotYetDyedTakeDyes()
    {
        var a = DyeLine(85, alreadyDyed: 60, bags: 10, retainer: 5);

        Assert.Equal((75, 10, 5), (a.Counted, a.Missing, a.ToRetrieve));
        Assert.Equal((60, 15), (a.AlreadyDyed, a.SetAside));
        Assert.Equal(0, DyeLine(85, alreadyDyed: 80, bags: 5, retainer: 5).ToRetrieve);
    }

    [Fact]
    public void WithNothingDyedADyeLineCountsAsBefore()
    {
        var a = DyeLine(85, alreadyDyed: 0, bags: 20);

        Assert.Equal((20, 65, 0, 20), (a.Counted, a.Missing, a.AlreadyDyed, a.SetAside));
        Assert.Equal(85, DyeLine(85, alreadyDyed: 200, bags: 0).AlreadyDyed);
    }

    [Fact]
    public void DyesTypedInByHandCoverOnlyTheRest()
    {
        var a = DyeLine(85, alreadyDyed: 60, bags: 10);

        Assert.Equal((80, 5), (a.AtLeast(20).Counted, a.AtLeast(20).Missing));
        Assert.Equal((85, 0), (a.AtLeast(100).Counted, a.AtLeast(100).Missing));
        Assert.Equal(70, a.AtLeast(3).Counted);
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

    private static ItemAvailability DyeLine(int required, int alreadyDyed, int bags, int retainer = 0)
    {
        var stocks = new List<FurnishingStock>
        {
            new() { Key = "bags", Place = StockPlace.Bags, CharacterId = 1, Items = new() { [Spectrum] = bags } },
            new() { Key = "retainer", Place = StockPlace.Retainer, CharacterId = 1, Items = new() { [Spectrum] = retainer } },
        };
        return Availability.ForDye(required, alreadyDyed, need => Availability.For(Spectrum, need, stocks, 1, null, null, [], new AvailabilityOptions()));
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
