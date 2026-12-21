using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// What a shopping run saw on a market board stands in for older Universalis data, so a redone run isn't planned back
/// to the worlds it already found too dear (Renomaly, 2026-12-21).
/// </summary>
public class BoardReadTests
{
    private const uint Cake = 4000;
    private static readonly DateTimeOffset Uploaded = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Read = Uploaded.AddHours(2);

    private static MarketListing L(string world, int quantity, long unit, string id = "") => new(world, quantity, unit, false, 0, Uploaded, id);

    private static PriceBook Book()
    {
        var book = new PriceBook();
        book.Add([new ItemMarket
        {
            ItemId = Cake,
            Scope = "North-America",
            Listings = [L("Adamantoise", 4, 100), L("Cactuar", 4, 120), L("Midgardsormr", 4, 200)],
            ListingsCount = 3,
            UnitsForSale = 12,
            WorldUploads = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase)
            {
                ["Adamantoise"] = Uploaded,
                ["Cactuar"] = Uploaded,
                ["Midgardsormr"] = Uploaded,
            },
            LastUpload = Uploaded,
            FetchedAt = Uploaded,
        }]);
        return book;
    }

    [Fact]
    public void A_board_the_run_read_replaces_that_worlds_older_listings()
    {
        var book = Book();
        book.Observe(Cake, "Adamantoise", [L("Adamantoise", 4, 900)], Read);

        var market = book.Market(Cake, "North-America")!;

        Assert.Equal([("Cactuar", 120L), ("Midgardsormr", 200L), ("Adamantoise", 900L)], market.Listings.Select(l => (l.World, l.Unit)));
        Assert.Equal(Read, market.UploadOf("Adamantoise"));
        Assert.Equal("Cactuar", book.QuoteListings(Cake, 4, "North-America", Read).World);
    }

    [Fact]
    public void A_board_that_listed_nothing_takes_the_world_out()
    {
        var book = Book();
        book.Observe(Cake, "Adamantoise", [], Read);
        book.Observe(Cake, "Cactuar", [], Read);

        Assert.Equal(["Midgardsormr"], book.Market(Cake, "North-America")!.Listings.Select(l => l.World));
        Assert.Equal("Midgardsormr", book.QuoteListings(Cake, 4, "North-America", Read).World);
    }

    [Fact]
    public void Newer_universalis_data_for_the_world_wins_over_the_board_read()
    {
        var book = Book();
        book.Observe(Cake, "Adamantoise", [L("Adamantoise", 4, 900)], Read);

        var later = Read.AddMinutes(30);
        book.Add([new ItemMarket
        {
            ItemId = Cake,
            Scope = "North-America",
            Listings = [L("Adamantoise", 4, 90) with { Reviewed = later }, L("Cactuar", 4, 120)],
            ListingsCount = 2,
            WorldUploads = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase) { ["Adamantoise"] = later, ["Cactuar"] = Uploaded },
            LastUpload = later,
            FetchedAt = later,
        }]);

        Assert.Equal("Adamantoise", book.QuoteListings(Cake, 4, "North-America", later).World);
    }

    [Fact]
    public void A_refetch_of_older_data_does_not_bring_the_tried_world_back()
    {
        var book = Book();
        book.Observe(Cake, "Adamantoise", [L("Adamantoise", 4, 900)], Read);

        // Universalis hasn't heard about the board since, so a fresh fetch still says 100.
        book.Add([Book().Market(Cake, "North-America")!]);

        Assert.DoesNotContain(book.Market(Cake, "North-America")!.Listings, l => l.World == "Adamantoise" && l.Unit == 100);
    }

    [Fact]
    public void Live_listings_after_the_read_join_it()
    {
        var book = Book();
        book.Observe(Cake, "Adamantoise", [], Read);

        book.ApplyLive(Cake, "Adamantoise", [L("Adamantoise", 4, 95, "new")], new HashSet<string>(), Read.AddMinutes(5));

        var adamantoise = book.Market(Cake, "North-America")!.Listings.Where(l => l.World == "Adamantoise").ToList();
        Assert.Equal([95L], adamantoise.Select(l => l.Unit));
    }

    [Fact]
    public void A_read_on_a_world_outside_the_scope_changes_nothing()
    {
        var book = Book();
        book.Observe(Cake, "Famfrit", [L("Famfrit", 4, 1)], Read);

        Assert.DoesNotContain(book.Market(Cake, "North-America")!.Listings, l => l.World == "Famfrit");
    }
}
