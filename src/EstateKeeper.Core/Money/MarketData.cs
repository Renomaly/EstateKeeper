namespace EstateKeeper.Core.Money;

/// <summary>One market board listing as Universalis reports it. Seller and retainer names are never kept.</summary>
/// <param name="World">The world it is listed on.</param>
/// <param name="Quantity">How many are in the stack; a stack can't be split.</param>
/// <param name="Unit">Price for one before tax.</param>
/// <param name="Hq">Whether it is high quality.</param>
/// <param name="Tax">Tax the buyer pays on the whole stack, or 0 when Universalis didn't say.</param>
/// <param name="Reviewed">When a player's upload last showed the listing.</param>
/// <param name="ListingId">Universalis' listing hash, used to drop it when the live feed says it sold.</param>
public sealed record MarketListing(string World, int Quantity, long Unit, bool Hq, long Tax, DateTimeOffset Reviewed, string ListingId = "")
{
    /// <summary>The market board tax buyers pay, used when a listing doesn't say.</summary>
    public const double BuyerTax = 0.05;

    /// <summary>Gets what buying the whole stack costs, tax included.</summary>
    public long Cost => (Unit * Quantity) + (Tax > 0 ? Tax : TaxOn(Unit * Quantity));

    /// <summary>
    /// Gets the buyer's tax on a purchase: 5%, rounded down, as the game does (Renomaly's shopcheck 2026-12-14:
    /// 3 at 9 gil paid 1 tax, 1 at 3,198 paid 159).
    /// </summary>
    /// <param name="goods">The purchase before tax.</param>
    /// <returns>The tax.</returns>
    public static long TaxOn(long goods) => Math.Max(0, goods) * 5 / 100;
}

/// <summary>How complete the listings Universalis returned are.</summary>
public enum PriceCoverage
{
    /// <summary>No data at all.</summary>
    None,

    /// <summary>Universalis knows more listings than it returned.</summary>
    Partial,

    /// <summary>Every listing came back.</summary>
    Complete,
}

/// <summary>How old a world's market data is (Renomaly's decision, 2026-12-13).</summary>
public enum PriceFreshness
{
    /// <summary>Recent.</summary>
    Fresh,

    /// <summary>Older than the warning age: usable, flagged.</summary>
    Warning,

    /// <summary>Older than the stale age: usable, clearly marked stale.</summary>
    Stale,

    /// <summary>Older than the historical age: shown as an estimate, never used to plan or buy.</summary>
    Historical,

    /// <summary>Nobody has uploaded this world's board for the item.</summary>
    Unknown,
}

/// <summary>Age limits for market data. Defaults: warn after 1 hour, stale after 6, historical after 24.</summary>
/// <param name="Warn">Age that gets a warning.</param>
/// <param name="Stale">Age that counts as stale.</param>
/// <param name="Historical">Age past which data is only a historical estimate.</param>
public sealed record FreshnessRules(TimeSpan Warn, TimeSpan Stale, TimeSpan Historical)
{
    /// <summary>Gets the approved defaults.</summary>
    public static FreshnessRules Default { get; } = new(TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromHours(24));

    /// <summary>Classifies data uploaded at <paramref name="uploaded"/>.</summary>
    /// <param name="uploaded">The world's last upload for the item, or null.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The freshness.</returns>
    public PriceFreshness Of(DateTimeOffset? uploaded, DateTimeOffset now)
    {
        if (uploaded is not { } at || at.ToUnixTimeMilliseconds() <= 0)
        {
            return PriceFreshness.Unknown;
        }

        var age = now - at;
        return age > Historical ? PriceFreshness.Historical
            : age > Stale ? PriceFreshness.Stale
            : age > Warn ? PriceFreshness.Warning
            : PriceFreshness.Fresh;
    }

    /// <summary>Gets whether data this fresh may be used to plan or buy.</summary>
    /// <param name="freshness">The freshness.</param>
    /// <returns>True for fresh, warning and stale data.</returns>
    public static bool Actionable(PriceFreshness freshness) => freshness is PriceFreshness.Fresh or PriceFreshness.Warning or PriceFreshness.Stale;
}

/// <summary>Everything Universalis returned about one item for one world, data centre or region.</summary>
public sealed class ItemMarket
{
    /// <summary>Gets the item.</summary>
    public required uint ItemId { get; init; }

    /// <summary>Gets the world, data centre or region that was asked for.</summary>
    public required string Scope { get; init; }

    /// <summary>Gets the listings returned, cheapest first.</summary>
    public required IReadOnlyList<MarketListing> Listings { get; init; }

    /// <summary>Gets how many listings Universalis knows, which can be more than it returned.</summary>
    public int ListingsCount { get; init; }

    /// <summary>Gets how many pieces are for sale in all.</summary>
    public int UnitsForSale { get; init; }

    /// <summary>Gets each world's last upload for this item (world name to time).</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> WorldUploads { get; init; } = new Dictionary<string, DateTimeOffset>();

    /// <summary>Gets the most recent upload in the scope.</summary>
    public DateTimeOffset? LastUpload { get; init; }

    /// <summary>Gets when EstateKeeper fetched it.</summary>
    public DateTimeOffset FetchedAt { get; init; }

    /// <summary>Gets how complete the listings are.</summary>
    public PriceCoverage Coverage => LastUpload is null && Listings.Count == 0 && WorldUploads.Count == 0
        ? PriceCoverage.None
        : ListingsCount > Listings.Count ? PriceCoverage.Partial : PriceCoverage.Complete;

    /// <summary>Gets a world's last upload, falling back to the scope's when Universalis gave none per world.</summary>
    /// <param name="world">The world.</param>
    /// <returns>The upload time, or null.</returns>
    public DateTimeOffset? UploadOf(string world) =>
        WorldUploads.TryGetValue(world, out var at) ? at
        : Scope.Equals(world, StringComparison.OrdinalIgnoreCase) || WorldUploads.Count == 0 ? LastUpload
        : null;
}

/// <summary>A cheapest-listing figure from Universalis' aggregated prices.</summary>
/// <param name="Price">Price for one before tax.</param>
/// <param name="WorldId">The world it's on, when the figure covers a data centre or region.</param>
public sealed record AggregatedEntry(long Price, uint? WorldId);

/// <summary>Universalis' cached summary of one item (aggregated endpoint), used for estimates.</summary>
public sealed class AggregatedPrice
{
    /// <summary>Gets the item.</summary>
    public required uint ItemId { get; init; }

    /// <summary>Gets the cheapest normal-quality listing on the world asked for.</summary>
    public AggregatedEntry? MinWorld { get; init; }

    /// <summary>Gets the cheapest normal-quality listing on the data centre.</summary>
    public AggregatedEntry? MinDataCentre { get; init; }

    /// <summary>Gets the cheapest normal-quality listing in the region.</summary>
    public AggregatedEntry? MinRegion { get; init; }

    /// <summary>Gets the cheapest high-quality listing in the region, for items that come in HQ.</summary>
    public AggregatedEntry? MinRegionHq { get; init; }

    /// <summary>Gets the cheapest high-quality listing on the world asked for.</summary>
    public AggregatedEntry? MinWorldHq { get; init; }

    /// <summary>Gets the cheapest high-quality listing on the data centre.</summary>
    public AggregatedEntry? MinDataCentreHq { get; init; }

    /// <summary>Gets the 4-day average sale price in the region.</summary>
    public double? AverageSaleRegion { get; init; }

    /// <summary>Gets how many sell per day in the region.</summary>
    public double? DailyVelocityRegion { get; init; }

    /// <summary>Gets each world's last upload for this item, by world id.</summary>
    public IReadOnlyDictionary<uint, DateTimeOffset> WorldUploads { get; init; } = new Dictionary<uint, DateTimeOffset>();

    /// <summary>Gets the cheapest known listing at the widest level, normal or high quality.</summary>
    public AggregatedEntry? Cheapest => new[] { MinRegion, MinRegionHq, MinDataCentre, MinWorld }
        .Where(e => e is { Price: > 0 })
        .OrderBy(e => e!.Price)
        .FirstOrDefault();
}
