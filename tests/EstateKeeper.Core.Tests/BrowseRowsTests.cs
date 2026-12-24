using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Tests;

public class BrowseRowsTests
{
    private const string Dyes = "Dyes", Fixtures = "Fixtures", Outdoor = "Outdoor";
    private static readonly string[] Last = [Outdoor, Fixtures, Dyes];

    private static readonly BrowsePiece Sofa = new(300, "Riviera Sofa", 1, "Beds and seats", OnMarket: true, Crafted: true);
    private static readonly BrowsePiece Rug = new(100, "Combed Wool Rug", 2, "Rugs", OnMarket: true, Crafted: false, AtMerchant: 3_000);
    private static readonly BrowsePiece Bench = new(200, "Garden Bench", 3, Outdoor, OnMarket: true, Crafted: false);
    private static readonly BrowsePiece Red = new(400, "Dalamud Red Dye", 4, Dyes, OnMarket: true, Crafted: false);
    private static readonly BrowsePiece Table = new(250, "Riviera Round Table", 5, "Tables", OnMarket: false, Crafted: false, Trade: "special currency");
    private static readonly BrowsePiece[] All = [Sofa, Rug, Bench, Red, Table];

    private static List<BrowsePiece> Shown(BrowseFilter filter, params uint[] owned) => BrowseRows.Shown(All, filter, [Dyes], owned.Contains);

    [Fact]
    public void TheNewestComeFirstUnlessTheyGoByName()
    {
        Assert.Equal([Sofa, Table, Bench, Rug], Shown(default));
        Assert.Equal(["Combed Wool Rug", "Garden Bench", "Riviera Round Table", "Riviera Sofa"], Shown(new BrowseFilter(ByName: true)).Select(p => p.Name));
    }

    [Fact]
    public void DyesShowOnlyWhenTheyreAskedFor()
    {
        Assert.DoesNotContain(Red, Shown(default));
        Assert.Equal([Red], Shown(new BrowseFilter(Kind: Dyes)));
        Assert.Equal([Red], Shown(new BrowseFilter(Search: "red")).Where(p => p.Kind == Dyes));
        Assert.DoesNotContain(Red, Shown(new BrowseFilter(Search: "  ")));
    }

    [Fact]
    public void EveryWordOfASearchHasToBeInTheName()
    {
        Assert.Equal([Table], Shown(new BrowseFilter(Search: "table ROUND")));
        Assert.Equal([Sofa, Table], Shown(new BrowseFilter(Search: "riviera")));
        Assert.Empty(Shown(new BrowseFilter(Search: "riviera bench")));
        Assert.Equal([Sofa], Shown(new BrowseFilter(Search: "riviera", Kind: "Beds and seats")));
    }

    [Fact]
    public void CraftedAndMerchantsTogetherShowBoth()
    {
        Assert.Equal([Sofa], Shown(new BrowseFilter(Crafted: true)));
        Assert.Equal([Rug], Shown(new BrowseFilter(Merchant: true)));
        Assert.Equal([Sofa, Rug], Shown(new BrowseFilter(Crafted: true, Merchant: true)));
        Assert.Equal([Rug], Shown(new BrowseFilter(Owned: true, Crafted: true, Merchant: true), 100, 200));
        Assert.Equal([Bench, Rug], Shown(new BrowseFilter(Owned: true), 100, 200));
        Assert.Equal(2, new BrowseFilter(Owned: true, Merchant: true).Ticks);
    }

    [Fact]
    public void KindsFollowTheGamesOrder()
    {
        BrowsePiece[] all = [.. All, Sofa with { Kind = "Something new" }, Rug with { Kind = "Another" }];
        Assert.Equal(["Tables", "Rugs", "Beds and seats", "Another", "Something new", Outdoor, Dyes], BrowseRows.Kinds(all.Select(p => p.Kind), ["Tables", "Rugs", "Partitions", "Beds and seats", "Rugs", Dyes], Last));
        Assert.Empty(BrowseRows.Kinds([], ["Tables"], Last));
    }

    [Fact]
    public void ATileSaysTheCheapestWay()
    {
        Assert.Equal("Craft 9,800¤", BrowseRows.Words(Sofa, new BrowsePrice(true, 27_000, 9_800)));
        Assert.Equal("Buy 7,000¤", BrowseRows.Words(Sofa, new BrowsePrice(true, 7_000, 9_800)));
        Assert.Equal("Merchant, 3,000¤", BrowseRows.Words(Rug, default));
        Assert.Equal("Buy 3,000¤", BrowseRows.Words(Rug, default, brief: true));
        Assert.Equal("Merchant, 3,000¤", BrowseRows.Words(Rug, new BrowsePrice(true, 3_000, null)));
        Assert.Equal("Buy 2,100¤", BrowseRows.Words(Rug, new BrowsePrice(true, 2_100, null)));
    }

    [Fact]
    public void ATileWithoutAPriceSaysHowElse()
    {
        Assert.Equal("Can be crafted", BrowseRows.Words(Sofa, default));
        Assert.Equal("On the market board", BrowseRows.Words(Bench, default));
        Assert.Equal("None for sale", BrowseRows.Words(Bench, new BrowsePrice(true, null, null)));
        Assert.Equal("Special currency", BrowseRows.Words(Table, default));
        Assert.Equal("600 Poetics", BrowseRows.Words(Table with { Trade = "600 Poetics" }, default));
        Assert.Equal("Not sold", BrowseRows.Words(Table with { Trade = null }, default));
    }

    [Fact]
    public void ThePreviewSaysEveryWayWithAPrice()
    {
        Assert.Equal("9,800 gil to craft or 27,000 gil on Siren", BrowseRows.AllWays(Sofa, new BrowsePrice(true, 27_000, 9_800, "Siren")));
        Assert.Equal("3,000 gil from a merchant", BrowseRows.AllWays(Rug, default));
        Assert.Equal("900 gil to craft, 2,000 gil on the market board or 3,000 gil from a merchant", BrowseRows.AllWays(Rug with { Crafted = true }, new BrowsePrice(true, 2_000, 900)));
        Assert.Null(BrowseRows.AllWays(Bench, default));
    }

    [Fact]
    public void AddingAPieceAsksForOneMore()
    {
        var project = new DecorProject { Name = "Garden" };
        List<WishlistItem> wishlist = [new() { ItemId = 200, Name = "Garden Bench", Quantity = 5 }];
        var (first, takeFirst) = DecorProjects.Add(wishlist, [project], new WishlistItem { ItemId = 200, Name = "Garden Bench", ProjectId = project.Id }, 1);
        Assert.Equal((project.Id, 1), (first.ProjectId!.Value, first.Quantity));
        Assert.Equal(2, wishlist.Count);

        var (second, takeSecond) = DecorProjects.Add(wishlist, [project], new WishlistItem { ItemId = 200, Name = "Garden Bench", ProjectId = project.Id }, 3);
        Assert.Same(first, second);
        Assert.Equal(4, first.Quantity);
        takeSecond();
        Assert.Equal(1, first.Quantity);
        takeFirst();
        Assert.Equal([5], wishlist.Select(w => w.Quantity));
    }

    [Fact]
    public void WhatADeletedProjectLeftBehindCountsAsUnsorted()
    {
        List<WishlistItem> wishlist = [new() { ItemId = 200, Name = "Garden Bench", ProjectId = Guid.NewGuid() }];
        var (line, back) = DecorProjects.Add(wishlist, [], new WishlistItem { ItemId = 200, Name = "Garden Bench" }, 1);
        Assert.Same(wishlist[0], line);
        Assert.Equal(2, line.Quantity);
        back();
        Assert.Equal(1, Assert.Single(wishlist).Quantity);
    }

    [Fact]
    public void TakingPiecesBackKeepsWhatWasAskedForSince()
    {
        List<WishlistItem> wishlist = [];
        var (line, back) = DecorProjects.Add(wishlist, [], new WishlistItem { ItemId = 200, Name = "Garden Bench" }, 1);
        line.Quantity = 6;
        back();
        Assert.Equal(5, Assert.Single(wishlist).Quantity);
    }
}
