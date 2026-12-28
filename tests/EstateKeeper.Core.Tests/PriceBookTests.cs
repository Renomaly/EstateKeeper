using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ListingSelectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    private static MarketListing L(int quantity, long unit, long tax = 0, string world = "Adamantoise", string id = "") =>
        new(world, quantity, unit, false, tax, Now, id);

    [Fact]
    public void MatchesBruteForceOnRandomCases()
    {
        var random = new Random(1234);
        for (var round = 0; round < 400; round++)
        {
            var count = random.Next(0, 13);
            var listings = Enumerable.Range(0, count).Select(_ => L(random.Next(1, 7), random.Next(100, 5000))).ToList();
            var need = random.Next(1, 12);
            var excess = random.Next(0, 4);

            var chosen = ListingSelector.Choose(listings, need, excess);

            long? bestFull = null;
            var bestPartialQuantity = 0;
            for (var mask = 0; mask < (1 << count); mask++)
            {
                var quantity = 0;
                long cost = 0;
                for (var i = 0; i < count; i++)
                {
                    if ((mask & (1 << i)) != 0)
                    {
                        quantity += listings[i].Quantity;
                        cost += listings[i].Cost;
                    }
                }

                if (quantity >= need && quantity <= need + excess)
                {
                    bestFull = bestFull is null ? cost : Math.Min(bestFull.Value, cost);
                }
                else if (quantity < need)
                {
                    bestPartialQuantity = Math.Max(bestPartialQuantity, quantity);
                }
            }

            Assert.Equal(chosen.Picked.Sum(i => listings[i].Quantity), chosen.Quantity);
            Assert.Equal(chosen.Picked.Sum(i => listings[i].Cost), chosen.Cost);
            Assert.Equal(chosen.Picked.Count, chosen.Picked.Distinct().Count());
            if (bestFull is { } full)
            {
                Assert.Equal(0, chosen.Short);
                Assert.Equal(full, chosen.Cost);
                Assert.InRange(chosen.Quantity, need, need + excess);
            }
            else
            {
                Assert.Equal(bestPartialQuantity, chosen.Quantity);
                Assert.Equal(need - bestPartialQuantity, chosen.Short);
            }
        }
    }

    [Fact]
    public void MixedStacksBeatTheCheapestUnitPrice()
    {
        // Need 4: the 3-stack is cheapest each but 3 + 2 would overbuy; 2 + 2 is the only exact fit.
        var listings = new[] { L(3, 100), L(2, 150), L(2, 160) };
        var chosen = ListingSelector.Choose(listings, 4);
        Assert.Equal([1, 2], chosen.Picked);
        Assert.Equal(4, chosen.Quantity);
    }

    [Fact]
    public void ExcessLimitLeavesAShortfallInsteadOfOverbuying()
    {
        var chosen = ListingSelector.Choose([L(5, 100)], 2, maxExcess: 0);
        Assert.Empty(chosen.Picked);
        Assert.Equal(2, chosen.Short);
        Assert.True(chosen.OnlyLargerStacks);

        var allowed = ListingSelector.Choose([L(5, 100)], 2, maxExcess: 3);
        Assert.Equal(5, allowed.Quantity);
        Assert.Equal(0, allowed.Short);
    }

    [Fact]
    public void NotEnoughStockBuysWhatThereIs()
    {
        var chosen = ListingSelector.Choose([L(1, 100), L(1, 200)], 5);
        Assert.Equal(2, chosen.Quantity);
        Assert.Equal(3, chosen.Short);
        Assert.False(chosen.OnlyLargerStacks);
    }

    [Fact]
    public void TaxComesFromTheListingOrFivePercent()
    {
        Assert.Equal(1000 + 37, L(10, 100, tax: 37).Cost);
        Assert.Equal(1000 + 50, L(10, 100).Cost);
        Assert.Equal(101 + 5, L(1, 101).Cost);
        Assert.Equal(27 + 1, L(3, 9).Cost);
        Assert.Equal(3198 + 159, L(1, 3198).Cost);
    }
}

public class PriceBookTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
    private static readonly long NowMs = Now.ToUnixTimeMilliseconds();
    private static readonly long NowS = Now.ToUnixTimeSeconds();

    private static string? World(uint id) => id switch
    {
        73 => "Adamantoise",
        79 => "Cactuar",
        _ => null,
    };

    private string MultiItemRegion() => $$"""
        {
          "itemIDs": [6513, 6514],
          "items": {
            "6513": {
              "itemID": 6513,
              "lastUploadTime": {{NowMs - 600_000}},
              "listingsCount": 3,
              "unitsForSale": 6,
              "worldUploadTimes": { "73": {{NowMs - 600_000}}, "79": {{NowMs - (30L * 3_600_000)}} },
              "listings": [
                { "pricePerUnit": 2400, "quantity": 1, "hq": false, "tax": 120, "lastReviewTime": {{NowS - 600}}, "worldName": "Adamantoise", "listingID": "a1", "retainerName": "Someone" },
                { "pricePerUnit": 900, "quantity": 2, "hq": false, "tax": 90, "lastReviewTime": {{NowS - 108000}}, "worldName": "Cactuar", "listingID": "c1" }
              ]
            },
            "6514": {
              "itemID": 6514,
              "listingsCount": 0,
              "listings": []
            }
          }
        }
        """;

    [Fact]
    public void ReadsListingsUploadsAndCoverage()
    {
        var markets = UniversalisMarket.ParseListings(MultiItemRegion(), "North-America", Now, World);
        var bed = markets[6513];
        Assert.Equal(2, bed.Listings.Count);
        Assert.Equal(900, bed.Listings[0].Unit);
        Assert.Equal("Cactuar", bed.Listings[0].World);
        Assert.Equal("c1", bed.Listings[0].ListingId);
        Assert.Equal(PriceCoverage.Partial, bed.Coverage);
        Assert.Equal(Now.AddMinutes(-10), bed.UploadOf("Adamantoise"));
        Assert.Equal(PriceCoverage.None, markets[6514].Coverage);
    }

    [Fact]
    public void ReadsASingleItemAnswer()
    {
        var json = $$"""{ "itemID": 6513, "lastUploadTime": {{NowMs}}, "listingsCount": 1, "listings": [ { "pricePerUnit": 50, "quantity": 3, "lastReviewTime": {{NowS}} } ] }""";
        var market = UniversalisMarket.ParseListings(json, "Adamantoise", Now, World)[6513];
        Assert.Equal("Adamantoise", market.Listings[0].World);
        Assert.Equal(PriceCoverage.Complete, market.Coverage);
        Assert.Equal(Now, market.UploadOf("Adamantoise"));
    }

    [Fact]
    public void OldWorldsAreLeftOutOfListingQuotes()
    {
        var book = new PriceBook();
        book.Add(UniversalisMarket.ParseListings(MultiItemRegion(), "North-America", Now, World).Values);

        // Cactuar is cheaper but its data is 30 hours old: historical, never used to plan or buy.
        var quote = book.QuoteListings(6513, 1, "North-America", Now);
        Assert.Equal(QuoteBasis.Listings, quote.Basis);
        Assert.Equal(2400 + 120, quote.Cost);
        Assert.Equal("Adamantoise", quote.World);
        Assert.Equal(PriceFreshness.Fresh, quote.Freshness);
        Assert.True(quote.Actionable);

        var nothing = book.QuoteListings(6514, 1, "North-America", Now);
        Assert.Null(nothing.Cost);
        Assert.Equal(QuoteBasis.Unpriced, nothing.Basis);
    }

    [Theory]
    [InlineData(30, PriceFreshness.Fresh)]
    [InlineData(90, PriceFreshness.Warning)]
    [InlineData(7 * 60, PriceFreshness.Stale)]
    [InlineData(25 * 60, PriceFreshness.Historical)]
    public void FreshnessFollowsTheApprovedDefaults(int minutes, PriceFreshness expected)
    {
        Assert.Equal(expected, FreshnessRules.Default.Of(Now.AddMinutes(-minutes), Now));
        Assert.Equal(PriceFreshness.Unknown, FreshnessRules.Default.Of(null, Now));
    }

    [Fact]
    public void UnpricedItemsAreCountedNotTreatedAsZero()
    {
        var total = PriceBook.Sum(
        [
            new PriceQuote { ItemId = 1, Need = 1, Cost = 500, Basis = QuoteBasis.Listings, Freshness = PriceFreshness.Fresh },
            PriceQuote.Unpriced(2, 3),
            new PriceQuote { ItemId = 3, Need = 1, Cost = 100, Basis = QuoteBasis.Aggregated, Freshness = PriceFreshness.Historical },
        ]);
        Assert.Equal(600, total.Total);
        Assert.Equal(2, total.Priced);
        Assert.Equal(1, total.Unpriced);
        Assert.Equal(1, total.NotActionable);
    }

    [Fact]
    public void ReadsAggregatedPrices()
    {
        var json = $$"""
            {
              "results": [
                {
                  "itemId": 6513,
                  "nq": {
                    "minListing": { "world": { "price": 2400 }, "dc": { "price": 1800, "worldId": 79 }, "region": { "price": 1500, "worldId": 79 } },
                    "averageSalePrice": { "region": { "price": 2100.5 } },
                    "dailySaleVelocity": { "region": { "quantity": 0.75 } }
                  },
                  "hq": {},
                  "worldUploadTimes": [ { "worldId": 73, "timestamp": {{NowMs - 60_000}} }, { "worldId": 79, "timestamp": {{NowMs - 7_200_000}} } ]
                }
              ],
              "failedItems": [ 99 ]
            }
            """;
        var (prices, failed) = UniversalisMarket.ParseAggregated(json);
        Assert.Equal([99u], failed);
        var bed = prices[6513];
        Assert.Equal(1500, bed.Cheapest!.Price);
        Assert.Equal(79u, bed.Cheapest.WorldId);
        Assert.Equal(0.75, bed.DailyVelocityRegion);

        var book = new PriceBook { WorldName = World };
        book.Add(prices.Values);
        var quote = book.QuoteEstimate(6513, 2, Now);
        Assert.Equal(QuoteBasis.Aggregated, quote.Basis);
        Assert.Equal(3000 + 150, quote.Cost);
        Assert.Equal("Cactuar", quote.World);
        Assert.Equal(PriceFreshness.Warning, quote.Freshness);
    }

    [Fact]
    public void ALiveListingOnlyJoinsTheScopesItsWorldBelongsTo()
    {
        static ItemMarket Cached(string scope, params string[] worlds) => new()
        {
            ItemId = 7,
            Scope = scope,
            Listings = [.. worlds.Select((w, i) => new MarketListing(w, 1, 500 + i, false, 0, Now, $"{scope}-{i}"))],
            ListingsCount = worlds.Length,
            LastUpload = Now,
            FetchedAt = Now,
            WorldUploads = worlds.ToDictionary(w => w, _ => Now),
        };

        var book = new PriceBook();
        book.Add([Cached("Balmung", "Balmung"), Cached("Goblin", "Goblin"), Cached("Crystal", "Balmung"), Cached("Aether", "Jenova"), Cached("North-America", "Jenova")]);
        var later = Now.AddMinutes(5);
        var cheap = new[] { new MarketListing(string.Empty, 1, 60, false, 0, later, "new") };
        bool Covers(string scope) => scope is "Goblin" or "Crystal" or "North-America";

        Assert.True(book.ApplyLive(7, "Goblin", cheap, new HashSet<string>(), later, Covers));

        foreach (var scope in new[] { "Goblin", "Crystal", "North-America" })
        {
            Assert.Contains(book.Market(7, scope)!.Listings, l => l.ListingId == "new" && l.World == "Goblin");
            Assert.Equal(later, book.Market(7, scope)!.UploadOf("Goblin"));
        }

        foreach (var scope in new[] { "Balmung", "Aether" })
        {
            Assert.DoesNotContain(book.Market(7, scope)!.Listings, l => l.ListingId == "new");
            Assert.Equal(Now, book.Market(7, scope)!.LastUpload);
        }

        // Without a map of the worlds, a listing still stays out of another world's own market.
        var plain = new PriceBook();
        plain.Add([Cached("Balmung", "Balmung"), Cached("Goblin", "Goblin")]);
        Assert.True(plain.ApplyLive(7, "Goblin", cheap, new HashSet<string>(), later));
        Assert.DoesNotContain(plain.Market(7, "Balmung")!.Listings, l => l.ListingId == "new");
        Assert.Contains(plain.Market(7, "Goblin")!.Listings, l => l.ListingId == "new");

        // A sold listing is removed wherever it is cached.
        Assert.True(book.ApplyLive(7, "Goblin", null, new HashSet<string> { "new" }, later, Covers));
        Assert.DoesNotContain(book.Market(7, "Crystal")!.Listings, l => l.ListingId == "new");
    }

    [Fact]
    public void AWorldAskedForByItselfJoinsARegionWhoseCheapestListingsLeftItOut()
    {
        string Listing(int price, string world) => $$"""{ "pricePerUnit": {{price}}, "quantity": 1, "hq": false, "tax": 0, "lastReviewTime": 0, "worldName": "{{world}}", "listingID": "{{world}}-{{price}}" }""";
        string Answer(params string[] listings) => $$"""{ "itemID": 7, "lastUploadTime": {{NowMs}}, "listings": [ {{string.Join(",", listings)}} ] }""";
        var part = $$"""{ "itemID": 7, "lastUploadTime": {{NowMs + 1000}}, "listings": [ { "pricePerUnit": 90, "quantity": 5, "hq": false, "tax": 0, "lastReviewTime": 0, "listingID": "h" } ] }""";
        ItemMarket Read(string json, string scope, int asked) => UniversalisMarket.ParseListings(json, scope, Now, World, asked)[7];

        var book = new PriceBook();
        book.Add([Read(Answer(Listing(10, "Balmung"), Listing(11, "Balmung")), "North-America", 2)]);
        Assert.True(book.Market(7, "North-America")!.Misses("Adamantoise"));

        // Fewer than were asked for is everything there is.
        Assert.False(Read(Answer(Listing(10, "Balmung"), Listing(11, "Balmung")), "North-America", 3).Misses("Adamantoise"));

        book.AddTo("North-America", Read(part, "Adamantoise", 100), w => w == "Adamantoise");
        var market = book.Market(7, "North-America")!;
        Assert.False(market.Misses("adamantoise"));
        Assert.True(market.Misses("Cactuar"));
        Assert.Equal([10L, 11L, 90L], market.Listings.Select(l => l.Unit));
        Assert.Equal("Adamantoise", market.Listings[^1].World);
        Assert.Equal(Now.AddSeconds(1).ToUnixTimeSeconds(), market.UploadOf("Adamantoise")!.Value.ToUnixTimeSeconds());

        // The data centre's answer afterwards doesn't cut the world's own short.
        book.AddTo("North-America", Read(Answer(Listing(20, "Cactuar")), "Aether", 1), w => w is "Adamantoise" or "Cactuar" or "Aether");
        Assert.Equal([10L, 11L, 20L, 90L], book.Market(7, "North-America")!.Listings.Select(l => l.Unit));

        // What was read stays known when a listing changes live or a run reads a board.
        Assert.True(book.ApplyLive(7, "Adamantoise", null, new HashSet<string> { "h" }, Now.AddMinutes(1)));
        book.Observe(7, "Balmung", [], Now.AddMinutes(1));
        market = book.Market(7, "North-America")!;
        Assert.False(market.Misses("Adamantoise"));
        Assert.True(market.Misses("Goblin"));
        Assert.DoesNotContain(market.Listings, l => l.World is "Adamantoise" or "Balmung");

        // Nothing at all known there leaves the listings alone, and isn't asked again.
        var before = Read(Answer(Listing(10, "Balmung")), "North-America", 1);
        var after = before.With(Read("""{ "itemID": 7, "listings": [] }""", "Balmung", 100), w => w == "Balmung");
        Assert.Single(after.Listings);
        Assert.False(after.Misses("Balmung"));
    }

    [Fact]
    public void LiveFeedRemovesSoldListingsAndAddsNewOnes()
    {
        var book = new PriceBook();
        book.Add(UniversalisMarket.ParseListings(MultiItemRegion(), "North-America", Now, World).Values);
        var later = Now.AddMinutes(5);

        Assert.True(book.ApplyLive(6513, "Adamantoise", null, new HashSet<string> { "a1" }, later));
        Assert.DoesNotContain(book.Market(6513, "North-America")!.Listings, l => l.ListingId == "a1");
        Assert.Null(book.QuoteListings(6513, 1, "North-America", later).Cost);

        var added = new[] { new MarketListing(string.Empty, 1, 2000, false, 100, later, "a2") };
        Assert.True(book.ApplyLive(6513, "Adamantoise", added, new HashSet<string>(), later));
        var quote = book.QuoteListings(6513, 1, "North-America", later);
        Assert.Equal(2100, quote.Cost);
        Assert.Equal("Adamantoise", quote.World);

        Assert.False(book.ApplyLive(6513, "Adamantoise", added, new HashSet<string>(), later));
    }

    [Fact]
    public void FieldsFilterMatchesTheResponseShape()
    {
        Assert.Contains("fields=items.itemID,", UniversalisMarket.ListingsPath("Adamantoise", [1u, 2u], 20), StringComparison.Ordinal);
        var single = UniversalisMarket.ListingsPath("Adamantoise", [1u], 20);
        Assert.Contains("fields=itemID,", single, StringComparison.Ordinal);
        Assert.DoesNotContain("items.", single, StringComparison.Ordinal);
        Assert.Equal("aggregated/North-America/1,2", UniversalisMarket.AggregatedPath("North-America", [1u, 2u]));
    }
}
