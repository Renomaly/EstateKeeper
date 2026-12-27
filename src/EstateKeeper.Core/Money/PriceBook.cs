namespace EstateKeeper.Core.Money;

/// <summary>Where a quote's price came from.</summary>
public enum QuoteBasis
{
    /// <summary>No usable price: never counted as 0.</summary>
    Unpriced,

    /// <summary>Universalis' cached cheapest listing for one, times the quantity (an estimate).</summary>
    Aggregated,

    /// <summary>Real listings picked by <see cref="ListingSelector"/>.</summary>
    Listings,
}

/// <summary>An item's expected cost and what it rests on (plan: PriceQuote).</summary>
public sealed record PriceQuote
{
    /// <summary>Gets the item.</summary>
    public required uint ItemId { get; init; }

    /// <summary>Gets the pieces quoted for.</summary>
    public required int Need { get; init; }

    /// <summary>Gets the expected cost with tax, or null when unpriced.</summary>
    public long? Cost { get; init; }

    /// <summary>Gets where the price came from.</summary>
    public QuoteBasis Basis { get; init; }

    /// <summary>Gets the listings picked, when the basis is <see cref="QuoteBasis.Listings"/>.</summary>
    public IReadOnlyList<MarketListing> Picked { get; init; } = [];

    /// <summary>Gets pieces the known listings can't cover.</summary>
    public int Short { get; init; }

    /// <summary>Gets whether the need could only be met by going over the excess limit.</summary>
    public bool OnlyLargerStacks { get; init; }

    /// <summary>Gets how complete the data was.</summary>
    public PriceCoverage Coverage { get; init; }

    /// <summary>Gets the oldest upload the price rests on.</summary>
    public DateTimeOffset? Uploaded { get; init; }

    /// <summary>Gets how fresh the price is.</summary>
    public PriceFreshness Freshness { get; init; } = PriceFreshness.Unknown;

    /// <summary>Gets the world of the cheapest piece, when known.</summary>
    public string? World { get; init; }

    /// <summary>Gets whether the quote may be used to plan or buy.</summary>
    public bool Actionable => Cost is not null && FreshnessRules.Actionable(Freshness);

    /// <summary>Gets an unpriced quote.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="need">Pieces needed.</param>
    /// <returns>The quote.</returns>
    public static PriceQuote Unpriced(uint itemId, int need) => new() { ItemId = itemId, Need = need, Basis = QuoteBasis.Unpriced, Short = need };
}

/// <summary>Totals over several quotes, leaving unpriced items out instead of counting them as 0.</summary>
/// <param name="Total">Sum of the priced quotes.</param>
/// <param name="Priced">How many quotes had a price.</param>
/// <param name="Unpriced">How many had none ("3 items have no price").</param>
/// <param name="NotActionable">How many priced quotes are too old to plan or buy with.</param>
public sealed record QuoteTotal(long Total, int Priced, int Unpriced, int NotActionable);

/// <summary>
/// Holds what Universalis said about each item (plan: PriceBook). Listings answers are kept per scope; aggregated
/// answers per item. The live feed adds and removes listings between fetches. Kept in memory: the saved copy is
/// still <c>WishlistItem.EstimatedPrice</c>.
/// </summary>
public sealed class PriceBook
{
    private readonly Dictionary<(uint ItemId, string Scope), ItemMarket> markets = [];
    private readonly Dictionary<uint, AggregatedPrice> aggregated = [];
    private readonly Dictionary<(uint ItemId, string World), BoardRead> boardReads = [];

    private sealed record BoardRead(string World, IReadOnlyList<MarketListing> Listings, DateTimeOffset At);

    /// <summary>Gets or sets the age limits.</summary>
    public FreshnessRules Rules { get; set; } = FreshnessRules.Default;

    /// <summary>Gets or sets a function that names a world id, for aggregated figures.</summary>
    public Func<uint, string?> WorldName { get; set; } = _ => null;

    /// <summary>Stores listings answers.</summary>
    /// <param name="answers">Items' markets from one response.</param>
    public void Add(IEnumerable<ItemMarket> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        foreach (var market in answers)
        {
            markets[(market.ItemId, market.Scope.ToUpperInvariant())] = market;
        }
    }

    /// <summary>Adds what a world or data centre answered by itself to the stored market of its region.</summary>
    /// <param name="region">The region.</param>
    /// <param name="part">The world's or data centre's market.</param>
    /// <param name="covers">Whether a world belongs to it.</param>
    public void AddTo(string region, ItemMarket part, Func<string, bool> covers)
    {
        ArgumentNullException.ThrowIfNull(part);
        var key = (part.ItemId, region.ToUpperInvariant());
        if (markets.TryGetValue(key, out var market))
        {
            markets[key] = market.With(part, covers);
        }
    }

    /// <summary>Stores aggregated answers.</summary>
    /// <param name="answers">Items' summaries.</param>
    public void Add(IEnumerable<AggregatedPrice> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        foreach (var price in answers)
        {
            aggregated[price.ItemId] = price;
        }
    }

    /// <summary>Gets the stored listings for an item and scope.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="scope">World, data centre or region.</param>
    /// <returns>The market, or null.</returns>
    public ItemMarket? Market(uint itemId, string scope) =>
        markets.GetValueOrDefault((itemId, scope.ToUpperInvariant())) is { } market ? WithBoardReads(market) : null;

    /// <summary>
    /// Remembers what a shopping run saw on a world's market board. Until Universalis has newer data for that world,
    /// the board's listings stand in for the cached ones, so a run that found an item too dear or gone isn't planned
    /// back to the same world (Renomaly, 2026-12-21: a redone run went back to the worlds it had already tried).
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="world">The world whose board was read.</param>
    /// <param name="listings">Everything the board listed for the item; empty when it listed nothing.</param>
    /// <param name="at">When the board was read.</param>
    public void Observe(uint itemId, string world, IReadOnlyList<MarketListing> listings, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(listings);
        if (world.Length == 0)
        {
            return;
        }

        boardReads[(itemId, world.ToUpperInvariant())] = new BoardRead(world, [.. listings.Select(l => l with { World = world })], at);
    }

    /// <summary>Gets when a run last read an item's board on a world, if it has.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="world">The world.</param>
    /// <returns>The time, or null.</returns>
    public DateTimeOffset? BoardReadAt(uint itemId, string world) =>
        boardReads.GetValueOrDefault((itemId, world.ToUpperInvariant()))?.At;

    // A market with each world the run has read since its last upload showing the board's listings instead.
    private ItemMarket WithBoardReads(ItemMarket market)
    {
        var reads = boardReads.Where(r => r.Key.ItemId == market.ItemId).Select(r => r.Value)
            .Where(r => Covers(market, r.World) && (market.UploadOf(r.World) is not { } upload || r.At >= upload))
            .ToList();
        if (reads.Count == 0)
        {
            return market;
        }

        var worlds = reads.Select(r => r.World).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listings = market.Listings.Where(l => !worlds.Contains(l.World)).Concat(reads.SelectMany(r => r.Listings)).OrderBy(l => l.Unit).ToList();
        var uploads = new Dictionary<string, DateTimeOffset>(market.WorldUploads, StringComparer.OrdinalIgnoreCase);
        foreach (var read in reads)
        {
            uploads[read.World] = read.At;
        }

        var replaced = market.Listings.Count(l => worlds.Contains(l.World));
        var newest = reads.Max(r => r.At);
        return new ItemMarket
        {
            ItemId = market.ItemId,
            Scope = market.Scope,
            Listings = listings,
            ListingsCount = Math.Max(listings.Count, market.ListingsCount - replaced + reads.Sum(r => r.Listings.Count)),
            UnitsForSale = listings.Sum(l => l.Quantity),
            WorldUploads = uploads,
            LastUpload = market.LastUpload is { } last && last > newest ? last : newest,
            FetchedAt = market.FetchedAt,
            Cut = market.Cut,
            AlsoRead = market.AlsoRead,
        };
    }

    private static bool Covers(ItemMarket market, string world) =>
        market.Scope.Equals(world, StringComparison.OrdinalIgnoreCase)
        || market.WorldUploads.ContainsKey(world)
        || market.Listings.Any(l => l.World.Equals(world, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets the stored aggregated summary for an item.</summary>
    /// <param name="itemId">The item.</param>
    /// <returns>The summary, or null.</returns>
    public AggregatedPrice? Aggregated(uint itemId) => aggregated.GetValueOrDefault(itemId);

    /// <summary>
    /// Applies a live-feed change. Universalis sends only the difference from the last upload (server source,
    /// MarketBoardUploadBehavior): new listings on listings/add, gone ones on listings/remove.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="world">The world the change is on.</param>
    /// <param name="added">New listings on that world, or null.</param>
    /// <param name="removedIds">Listing ids that are gone.</param>
    /// <param name="at">When the change came.</param>
    /// <param name="covers">
    /// Whether a cached scope (a world, data centre or region) includes <paramref name="world"/>. Without it, a new
    /// listing only joins the world's own market and markets that already hold that world.
    /// </param>
    /// <returns>True when a stored market changed.</returns>
    public bool ApplyLive(uint itemId, string world, IReadOnlyList<MarketListing>? added, IReadOnlyCollection<string> removedIds, DateTimeOffset at, Func<string, bool>? covers = null)
    {
        ArgumentNullException.ThrowIfNull(removedIds);
        var changed = false;

        // A board the run read keeps up with what the live feed says changed there since.
        if (boardReads.TryGetValue((itemId, world.ToUpperInvariant()), out var read) && at >= read.At)
        {
            var kept = read.Listings.Where(l => l.ListingId.Length == 0 || !removedIds.Contains(l.ListingId))
                .Concat((added ?? []).Where(a => a.ListingId.Length == 0 || read.Listings.All(l => l.ListingId != a.ListingId)).Select(l => l with { World = read.World }))
                .ToList();
            boardReads[(itemId, world.ToUpperInvariant())] = read with { Listings = kept, At = at };
        }

        foreach (var key in markets.Keys.Where(k => k.ItemId == itemId).ToList())
        {
            var market = markets[key];

            // A listing belongs only in the scopes its world is part of (follow-up review, 2026-12-15): one item can be
            // cached for a world, its data centre and its region at once, and for other worlds too. A removal goes
            // by listing id, which is unique, so it's safe everywhere.
            var scope = market.Scope;
            var inScope = covers is not null ? covers(scope)
                : scope.Equals(world, StringComparison.OrdinalIgnoreCase)
                    || market.WorldUploads.ContainsKey(world)
                    || market.Listings.Any(l => l.World.Equals(world, StringComparison.OrdinalIgnoreCase));
            var listings = market.Listings.Where(l => l.ListingId.Length == 0 || !removedIds.Contains(l.ListingId)).ToList();
            var removed = market.Listings.Count - listings.Count;
            var fresh = (inScope ? added ?? [] : [])
                .Where(a => a.ListingId.Length == 0 || listings.All(l => l.ListingId != a.ListingId))
                .Select(l => l with { World = world })
                .ToList();
            listings.AddRange(fresh);
            if (removed == 0 && fresh.Count == 0)
            {
                continue;
            }

            var uploads = new Dictionary<string, DateTimeOffset>(market.WorldUploads, StringComparer.OrdinalIgnoreCase);
            if (inScope)
            {
                uploads[world] = at;
            }

            markets[key] = new ItemMarket
            {
                ItemId = market.ItemId,
                Scope = market.Scope,
                Listings = listings.OrderBy(l => l.Unit).ToList(),
                ListingsCount = Math.Max(listings.Count, market.ListingsCount - removed + fresh.Count),
                UnitsForSale = listings.Sum(l => l.Quantity),
                WorldUploads = uploads,
                LastUpload = !inScope || (market.LastUpload is { } last && last > at) ? market.LastUpload : at,
                FetchedAt = market.FetchedAt,
                Cut = market.Cut,
                AlsoRead = market.AlsoRead,
            };
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Quotes <paramref name="need"/> pieces from real listings in <paramref name="scope"/>: only listings on worlds
    /// whose data is actionable, cheapest whole stacks via <see cref="ListingSelector"/>.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="need">Pieces needed.</param>
    /// <param name="scope">World, data centre or region whose listings to use.</param>
    /// <param name="now">The time now.</param>
    /// <param name="maxExcess">Most extra pieces allowed.</param>
    /// <param name="worlds">Worlds allowed, or null for any.</param>
    /// <param name="quality">Which quality's listings count.</param>
    /// <returns>The quote.</returns>
    public PriceQuote QuoteListings(uint itemId, int need, string scope, DateTimeOffset now, int maxExcess = 0, IReadOnlySet<string>? worlds = null, EstateKeeper.Core.Shopping.ItemQuality quality = EstateKeeper.Core.Shopping.ItemQuality.Any)
    {
        if (need <= 0)
        {
            return new PriceQuote { ItemId = itemId, Need = 0, Cost = 0, Basis = QuoteBasis.Listings, Freshness = PriceFreshness.Fresh, Coverage = PriceCoverage.Complete };
        }

        if (Market(itemId, scope) is not { } market)
        {
            return PriceQuote.Unpriced(itemId, need);
        }

        var usable = market.Listings
            .Where(l => worlds is null || worlds.Contains(l.World))
            .Where(l => EstateKeeper.Core.Shopping.ItemQualities.Accepts(quality, l.Hq))
            .Where(l => FreshnessRules.Actionable(Rules.Of(market.UploadOf(l.World), now)))
            .ToList();
        var pick = ListingSelector.Choose(usable, need, maxExcess);
        if (pick.Picked.Count == 0)
        {
            return PriceQuote.Unpriced(itemId, need) with { Coverage = market.Coverage, OnlyLargerStacks = pick.OnlyLargerStacks };
        }

        var picked = pick.Picked.Select(i => usable[i]).ToList();
        var oldest = picked.Select(l => market.UploadOf(l.World)).Where(t => t is not null).Min();
        return new PriceQuote
        {
            ItemId = itemId,
            Need = need,
            Cost = pick.Cost,
            Basis = QuoteBasis.Listings,
            Picked = picked,
            Short = pick.Short,
            OnlyLargerStacks = pick.OnlyLargerStacks,
            Coverage = market.Coverage,
            Uploaded = oldest,
            Freshness = Rules.Of(oldest, now),
            World = picked.OrderBy(l => l.Unit).First().World,
        };
    }

    /// <summary>
    /// Estimates <paramref name="need"/> pieces from the aggregated summary: the cheapest listing's price for one, times
    /// the quantity, plus tax. Marked as an estimate; a run plans with <see cref="QuoteListings"/>.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="need">Pieces needed.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The quote.</returns>
    public PriceQuote QuoteEstimate(uint itemId, int need, DateTimeOffset now)
    {
        if (Aggregated(itemId) is not { } price || price.Cheapest is not { } cheapest || need <= 0)
        {
            return PriceQuote.Unpriced(itemId, need);
        }

        DateTimeOffset? uploaded = cheapest.WorldId is { } id && price.WorldUploads.TryGetValue(id, out var at) ? at
            : price.WorldUploads.Count > 0 ? price.WorldUploads.Values.Max() : null;
        var goods = cheapest.Price * need;
        return new PriceQuote
        {
            ItemId = itemId,
            Need = need,
            Cost = goods + MarketListing.TaxOn(goods),
            Basis = QuoteBasis.Aggregated,
            Coverage = PriceCoverage.Partial,
            Uploaded = uploaded,
            Freshness = Rules.Of(uploaded, now),
            World = cheapest.WorldId is { } w ? WorldName(w) : null,
        };
    }

    /// <summary>Adds up quotes, leaving unpriced ones out and counting them.</summary>
    /// <param name="quotes">The quotes.</param>
    /// <returns>The total.</returns>
    public static QuoteTotal Sum(IEnumerable<PriceQuote> quotes)
    {
        ArgumentNullException.ThrowIfNull(quotes);
        long total = 0;
        int priced = 0, unpriced = 0, old = 0;
        foreach (var q in quotes)
        {
            if (q.Cost is { } cost)
            {
                total += cost;
                priced++;
                if (!q.Actionable)
                {
                    old++;
                }
            }
            else
            {
                unpriced++;
            }
        }

        return new QuoteTotal(total, priced, unpriced, old);
    }

    /// <summary>
    /// Counts how many items each freshness level would leave unpriced, so the defaults can be checked against real
    /// Universalis coverage before they are final (Renomaly's decision, 2026-12-13).
    /// </summary>
    /// <param name="itemIds">The items to check.</param>
    /// <param name="now">The time now.</param>
    /// <returns>Items per freshness of their best data.</returns>
    public IReadOnlyDictionary<PriceFreshness, int> FreshnessCensus(IEnumerable<uint> itemIds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        var census = Enum.GetValues<PriceFreshness>().ToDictionary(f => f, _ => 0);
        foreach (var id in itemIds.Distinct())
        {
            DateTimeOffset? newest = null;
            foreach (var market in markets.Where(m => m.Key.ItemId == id).Select(m => m.Value))
            {
                var at = market.WorldUploads.Count > 0 ? market.WorldUploads.Values.Max() : market.LastUpload;
                newest = at is { } t && (newest is null || t > newest) ? t : newest;
            }

            if (newest is null && Aggregated(id) is { WorldUploads.Count: > 0 } agg)
            {
                newest = agg.WorldUploads.Values.Max();
            }

            census[Rules.Of(newest, now)]++;
        }

        return census;
    }
}
