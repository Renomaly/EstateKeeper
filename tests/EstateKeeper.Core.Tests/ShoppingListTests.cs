using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class ShoppingListTests
{
    [Theory]
    [InlineData("3x Hi-Cordial", 3, "Hi-Cordial", false)]
    [InlineData("3 x Hi-Cordial", 3, "Hi-Cordial", false)]
    [InlineData("3 Hi-Cordial", 3, "Hi-Cordial", false)]
    [InlineData("Hi-Cordial x3", 3, "Hi-Cordial", false)]
    [InlineData("Hi-Cordial", 1, "Hi-Cordial", false)]
    [InlineData("1,200x Darksteel Ore", 1200, "Darksteel Ore", false)]
    [InlineData("- 40x Tsai tou Vounou (HQ)", 40, "Tsai tou Vounou", true)]
    [InlineData("Grade 8 Tincture of Strength x60 HQ", 60, "Grade 8 Tincture of Strength", true)]
    [InlineData("Grade 8 Dark Matter", 1, "Grade 8 Dark Matter", false)]
    public void PastedLinesAreRead(string text, int quantity, string name, bool hq)
    {
        var line = Assert.Single(ShoppingLists.Parse(text));
        Assert.Equal(new PastedLine(quantity, name, hq), line);
    }

    [Fact]
    public void BlankLinesAndHugeAmountsAreHandled()
    {
        var lines = ShoppingLists.Parse("\n  \n999999x Fire Cluster\r\n2x Wind Crystal\n");
        Assert.Equal(2, lines.Count);
        Assert.Equal(ShoppingLists.MaxQuantity, lines[0].Quantity);
        Assert.Equal("Wind Crystal", lines[1].Name);
    }

    [Fact]
    public void QualityDecidesWhatCounts()
    {
        Assert.True(ItemQuality.Any.Accepts(true));
        Assert.True(ItemQuality.Any.Accepts(false));
        Assert.False(ItemQuality.NqOnly.Accepts(true));
        Assert.False(ItemQuality.HqOnly.Accepts(false));
        Assert.Equal(7, ItemQuality.Any.Have(4, 3));
        Assert.Equal(3, ItemQuality.HqOnly.Have(4, 3));
        Assert.Equal(ItemQuality.Any, ItemQualities.For(ItemQuality.HqOnly, canBeHq: false));
    }

    [Fact]
    public void AListKeepsOneLinePerItem()
    {
        var wishlist = new List<WishlistItem>();
        var list = Guid.NewGuid();
        ShoppingLists.Add(wishlist, list, 9, "Ore", 500, ItemQuality.NqOnly);
        ShoppingLists.Add(wishlist, list, 9, "Ore", 499, ItemQuality.HqOnly);
        ShoppingLists.Add(wishlist, Guid.NewGuid(), 9, "Ore", 1, ItemQuality.Any);
        Assert.Equal(2, wishlist.Count);
        Assert.Equal(999, wishlist[0].Quantity);
        Assert.Equal(ItemQuality.NqOnly, wishlist[0].Quality);
        Assert.Equal(list, wishlist[0].ProjectId);
    }

    [Fact]
    public void QualitiesCombineForOneRun()
    {
        Assert.Equal(ItemQuality.Any, ShoppingLists.Combine([]));
        Assert.Equal(ItemQuality.HqOnly, ShoppingLists.Combine([ItemQuality.Any, ItemQuality.HqOnly]));
        Assert.Equal(ItemQuality.Any, ShoppingLists.Combine([ItemQuality.NqOnly, ItemQuality.HqOnly]));
    }

    [Fact]
    public void QuotesUseOnlyTheQualityAsked()
    {
        var now = DateTimeOffset.UtcNow;
        var listings = new List<MarketListing>
        {
            new("Faerie", 10, 100, true, 50, now),
            new("Faerie", 10, 200, false, 100, now),
        };
        var book = new PriceBook();
        book.Add([new ItemMarket { ItemId = 7, Scope = "Aether", Listings = listings, ListingsCount = listings.Count, LastUpload = now.AddMinutes(-5), FetchedAt = now }]);
        Assert.Equal(1000 + 50, book.QuoteListings(7, 10, "Aether", now, quality: ItemQuality.Any).Cost);
        Assert.Equal(2000 + 100, book.QuoteListings(7, 10, "Aether", now, quality: ItemQuality.NqOnly).Cost);
        Assert.Equal(1000 + 50, book.QuoteListings(7, 10, "Aether", now, quality: ItemQuality.HqOnly).Cost);
    }

    [Theory]
    [InlineData(99, 999, 100, 0, true)]   // Fits the stack already held.
    [InlineData(99, 999, 50, 0, false)]   // Needs a slot, none free.
    [InlineData(99, 999, 50, 1, true)]
    [InlineData(5, 1, 0, 4, false)]       // Unstackable: one slot each.
    [InlineData(5, 1, 0, 5, true)]
    public void PurchasesFitStacksBeforeSlots(int quantity, int stack, int room, int free, bool fits) =>
        Assert.Equal(fits, InventoryCapacity.Fits(quantity, stack, room, free));

    [Fact]
    public void ShoppingListsAreKeptApartFromDecorProjects()
    {
        var project = new DecorProject { Kind = ListKind.Shopping };
        Assert.True(project.IsShoppingList);
        var json = System.Text.Json.JsonSerializer.Serialize(project);
        Assert.DoesNotContain("IsShoppingList", json, StringComparison.Ordinal);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<DecorProject>(json)!.IsShoppingList);
    }
}

public sealed class HeldQualityTests
{
    [Fact]
    public void PlacesCountOnlyTheQualityAsked()
    {
        var bags = new FurnishingStock { Key = "bags:1", Place = StockPlace.Bags, Items = new() { [5] = 20, [5 + HeldQuality.HqOffset] = 8 } };
        var retainer = new FurnishingStock { Key = "retainer:2", Place = StockPlace.Retainer, Items = new() { [5] = 4 } };
        Assert.Equal((12, 8), HeldQuality.Of(bags, 5));
        Assert.Equal(8, Assert.Single(HeldQuality.Only([bags, retainer], 5, ItemQuality.HqOnly)).Items[5]);
        Assert.Equal(16, HeldQuality.Only([bags, retainer], 5, ItemQuality.NqOnly).Sum(s => s.Items[5]));
        Assert.Equal(24, HeldQuality.Only([bags, retainer], 5, ItemQuality.Any).Sum(s => s.Items[5]));
    }
}

public sealed class LargeNeedTests
{
    [Fact]
    public void HugeNeedsCostOnlyWhatIsForSale()
    {
        var now = DateTimeOffset.UtcNow;
        var listings = Enumerable.Range(0, 100).Select(i => new MarketListing("Faerie", 999, 30 + i, false, 0, now, $"l{i}")).ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pick = ListingSelector.Choose(listings, 99_999);
        watch.Stop();
        Assert.Equal(99_900, pick.Quantity);
        Assert.Equal(99, pick.Short);
        Assert.True(watch.ElapsedMilliseconds < 3_000, $"took {watch.ElapsedMilliseconds} ms");

        var some = ListingSelector.Choose(listings, 1_500, maxExcess: 500);
        Assert.Equal(1_998, some.Quantity);
        Assert.Equal(0, some.Short);
        Assert.Equal(listings[0].Cost + listings[1].Cost, some.Cost);
    }
}
