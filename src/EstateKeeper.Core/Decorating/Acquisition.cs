using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>Where a fulfilment line gets its pieces.</summary>
public enum SourceKind
{
    /// <summary>Already owned and counted.</summary>
    Owned,

    /// <summary>Owned but with a retainer or in a storeroom.</summary>
    Retrieve,

    /// <summary>Bought from a gil merchant.</summary>
    Merchant,

    /// <summary>Bought on a world's market board.</summary>
    Market,

    /// <summary>Crafted: a suggestion unless the player turned on auto-craft.</summary>
    Craft,

    /// <summary>Bought with scrips, tokens or other special currency: shown, never bought by the run.</summary>
    SpecialCurrency,

    /// <summary>"I'll get this myself."</summary>
    Manual,
}

/// <summary>How a project gets the pieces of a furnishing it's missing, in a word.</summary>
public enum GetBy
{
    /// <summary>For gil, on a market board or from a merchant.</summary>
    Buy,

    /// <summary>The player crafts it.</summary>
    Craft,

    /// <summary>For scrips, tokens or another currency.</summary>
    Exchange,

    /// <summary>The player gets it some other way.</summary>
    ByHand,

    /// <summary>Nothing sells it and nobody can make it.</summary>
    NotSold,
}

/// <summary>Why some pieces have no source.</summary>
public enum UnresolvedReason
{
    /// <summary>Nothing EstateKeeper knows sells or makes it.</summary>
    NoSource,

    /// <summary>It is on the market but no usable price is known.</summary>
    Unpriced,

    /// <summary>Only stacks bigger than the excess limit allows are listed.</summary>
    OnlyLargerStacks,

    /// <summary>Not enough listings for the whole need.</summary>
    NotEnoughListings,

    /// <summary>The player excluded the item.</summary>
    Excluded,

    /// <summary>It is sold or made only by a source the player turned off (crafting or special currency), not for gil.</summary>
    SourceOff,
}

/// <summary>Part of an item's need and where it comes from.</summary>
/// <param name="Kind">The source.</param>
/// <param name="Quantity">Pieces.</param>
/// <param name="Cost">Gil with tax, or null when the source has no gil price.</param>
/// <param name="Where">Merchant, world, or place; empty when it doesn't apply.</param>
/// <param name="Listings">The listings picked, for market lines.</param>
public sealed record Fulfilment(SourceKind Kind, int Quantity, long? Cost, string Where, IReadOnlyList<MarketListing> Listings)
{
    /// <summary>Makes a line with no listings.</summary>
    /// <param name="kind">The source.</param>
    /// <param name="quantity">Pieces.</param>
    /// <param name="cost">Gil, or null.</param>
    /// <param name="where">Where.</param>
    /// <returns>The line.</returns>
    public static Fulfilment Of(SourceKind kind, int quantity, long? cost = null, string where = "") => new(kind, quantity, cost, where, []);
}

/// <summary>Pieces with no source and why.</summary>
/// <param name="Quantity">Pieces.</param>
/// <param name="Reason">Why.</param>
public sealed record Unresolved(int Quantity, UnresolvedReason Reason);

/// <summary>The player's choice for one project item.</summary>
public sealed class ItemOverride
{
    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets the only source to use, or null for the best one.</summary>
    public SourceKind? ForceSource { get; set; }

    /// <summary>Gets or sets the only world to buy it on, or null.</summary>
    public string? ForceWorld { get; set; }

    /// <summary>Gets or sets whether the item is left out of the plan.</summary>
    public bool Exclude { get; set; }

    /// <summary>Gets or sets whether the player will get it themselves.</summary>
    public bool Manual { get; set; }

    /// <summary>
    /// Gets or sets whether the project gets its own pieces when another project keeps the ones the player has: "Get more"
    /// in Needs review. Not saved while it's off.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GetsOwn { get; set; }
}

/// <summary>The player's choices for the furnishings of one project.</summary>
public static class ItemChoices
{
    /// <summary>Gets the choice for an item, or null when there's none.</summary>
    /// <param name="choices">The project's choices, or null when it has none.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The choice.</returns>
    public static ItemOverride? Of(IEnumerable<ItemOverride>? choices, uint itemId) => choices?.FirstOrDefault(c => c.ItemId == itemId);

    /// <summary>Changes the choice for an item, and drops it when nothing is left of it.</summary>
    /// <param name="choices">The project's choices.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="change">What to change.</param>
    public static void Change(List<ItemOverride> choices, uint itemId, Action<ItemOverride> change)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(change);
        var choice = Of(choices, itemId);
        if (choice is null)
        {
            choices.Add(choice = new ItemOverride { ItemId = itemId });
        }

        change(choice);
        if (choice is { ForceSource: null, ForceWorld: null or "", Exclude: false, Manual: false, GetsOwn: false })
        {
            choices.Remove(choice);
        }
    }
}

/// <summary>What EstateKeeper knows about getting one item apart from the market board.</summary>
/// <param name="MerchantPrice">A gil merchant's price for one, or null.</param>
/// <param name="Merchant">That merchant's name.</param>
/// <param name="Marketable">Whether it can be sold on the market board.</param>
/// <param name="Craft">A recipe label such as "Carpenter 50", or null.</param>
/// <param name="SpecialCurrency">A special shop label such as "Allagan tomestones", or null.</param>
public sealed record ItemSourceInfo(long? MerchantPrice, string Merchant, bool Marketable, string? Craft, string? SpecialCurrency)
{
    /// <summary>Gets what the materials to craft one cost, or null when it has no recipe or a material no price.</summary>
    public long? CraftPrice { get; init; }

    /// <summary>Gets an item with no known source.</summary>
    public static ItemSourceInfo None { get; } = new(null, string.Empty, false, null, null);
}

/// <summary>One project item's plan.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">Its name.</param>
/// <param name="Availability">What is owned.</param>
/// <param name="Lines">Where each part comes from.</param>
/// <param name="Unresolved">Pieces with no source, or null.</param>
public sealed record AcquisitionLine(uint ItemId, string Name, ItemAvailability Availability, IReadOnlyList<Fulfilment> Lines, Unresolved? Unresolved)
{
    /// <summary>Gets the gil the bought lines cost, ignoring ones with no gil price.</summary>
    public long Cost => Lines.Where(l => l.Kind is SourceKind.Merchant or SourceKind.Market).Sum(l => l.Cost ?? 0);

    /// <summary>Gets what one bought piece costs on average, or null when none has a gil price.</summary>
    public long? Each
    {
        get
        {
            var pieces = Lines.Where(l => l is { Kind: SourceKind.Merchant or SourceKind.Market, Cost: not null }).Sum(l => l.Quantity);
            return pieces > 0 ? (long)Math.Round((double)Cost / pieces) : null;
        }
    }

    /// <summary>
    /// Gets how the missing pieces are got. A furnishing that is sold but has no price yet is bought all the same, and one
    /// that several sources share is too, as soon as any of them takes gil.
    /// </summary>
    public GetBy Way =>
        Has(SourceKind.Market) || Has(SourceKind.Merchant) ? GetBy.Buy
        : Has(SourceKind.Craft) ? GetBy.Craft
        : Has(SourceKind.SpecialCurrency) ? GetBy.Exchange
        : Has(SourceKind.Manual) ? GetBy.ByHand
        : Unresolved?.Reason switch
        {
            UnresolvedReason.NoSource => GetBy.NotSold,
            UnresolvedReason.SourceOff => GetBy.ByHand,
            _ => GetBy.Buy,
        };

    /// <summary>
    /// Gets what the materials cost for the pieces the player crafts, or null when they craft none or some material has no
    /// price. It isn't part of <see cref="Cost"/>, which is what a shopping run spends.
    /// </summary>
    public long? CraftCost => Lines.FirstOrDefault(l => l.Kind == SourceKind.Craft)?.Cost;

    /// <summary>Gets whether some of what must be bought has no price (so totals must say so, never count 0).</summary>
    public bool HasUnpriced => Unresolved is { Reason: UnresolvedReason.Unpriced or UnresolvedReason.NoSource or UnresolvedReason.SourceOff };

    /// <summary>Counts the missing pieces by how they're got: what is sold for gil is bought, whether or not a trip can buy it now.</summary>
    /// <param name="exchanges">Whether trips also pay in scrips and tokens, as those for the player's own lists do.</param>
    /// <returns>The pieces.</returns>
    public MissingPieces Split(bool exchanges = false)
    {
        int Of(SourceKind kind) => Lines.Where(l => l.Kind == kind).Sum(l => l.Quantity);
        var missing = Availability.At(ProjectStep.Acquire);
        var craft = Of(SourceKind.Craft);
        var other = Of(SourceKind.Manual)
            + (exchanges ? 0 : Of(SourceKind.SpecialCurrency))
            + (Unresolved is { Reason: UnresolvedReason.NoSource or UnresolvedReason.SourceOff } none ? none.Quantity : 0);
        return new MissingPieces(Math.Max(0, missing - craft - other), craft, other);
    }

    private bool Has(SourceKind kind) => Lines.Any(l => l.Kind == kind);
}

/// <summary>Plan-wide settings.</summary>
public sealed class AcquisitionOptions
{
    /// <summary>Gets or sets the Universalis scope whose listings are used (region by default).</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>Gets or sets the most extra pieces a stack may add (Renomaly's default 0).</summary>
    public int MaxExcess { get; set; }

    /// <summary>Gets or sets worlds never to buy on.</summary>
    public HashSet<string> ExcludedWorlds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets worlds that may be visited, or null for any in the scope.</summary>
    public HashSet<string>? AllowedWorlds { get; set; }

    /// <summary>Gets or sets items never to plan.</summary>
    public HashSet<uint> ExcludedItems { get; set; } = [];

    /// <summary>Gets or sets per-item choices.</summary>
    public Dictionary<uint, ItemOverride> Overrides { get; set; } = [];

    /// <summary>Gets or sets which quality's listings count (shopping list lines; Decorate uses Any, as before).</summary>
    public EstateKeeper.Core.Shopping.ItemQuality Quality { get; set; }
}

/// <summary>A whole project's plan: the one place totals come from (Cost to finish, the shopping card, gil left).</summary>
/// <param name="Lines">One per item.</param>
public sealed record AcquisitionPlan(IReadOnlyList<AcquisitionLine> Lines)
{
    /// <summary>Gets the gil the plan spends.</summary>
    public long Cost => Lines.Sum(l => l.Cost);

    /// <summary>Gets how many items have pieces with no price.</summary>
    public int UnpricedItems => Lines.Count(l => l.HasUnpriced);

    /// <summary>Gets the market lines grouped by world.</summary>
    public IEnumerable<IGrouping<string, (AcquisitionLine Line, Fulfilment Part)>> MarketByWorld =>
        Lines.SelectMany(l => l.Lines.Where(p => p.Kind == SourceKind.Market).Select(p => (l, p))).GroupBy(x => x.p.Where, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Builds an <see cref="AcquisitionPlan"/> (plan: Acquisition plan). One item can be filled from several sources:
/// owned pieces, listings on two worlds and a merchant. Cheapest source first; a merchant fills what the market
/// can't; anything left is unresolved with a reason, never silently dropped.
/// </summary>
public static class Acquisition
{
    /// <summary>Plans every item.</summary>
    /// <param name="items">Item id, name and the availability for each project item.</param>
    /// <param name="sources">What is known about getting an item.</param>
    /// <param name="prices">Market data.</param>
    /// <param name="options">Plan settings.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The plan.</returns>
    public static AcquisitionPlan Plan(
        IEnumerable<(uint ItemId, string Name, ItemAvailability Availability)> items,
        Func<uint, ItemSourceInfo> sources,
        PriceBook prices,
        AcquisitionOptions options,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(options);
        return new AcquisitionPlan(items.Select(i => PlanItem(i.ItemId, i.Name, i.Availability, sources(i.ItemId), prices, options, now)).ToList());
    }

    /// <summary>Plans one item.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="name">Its name.</param>
    /// <param name="availability">What is owned.</param>
    /// <param name="source">What is known about getting it.</param>
    /// <param name="prices">Market data.</param>
    /// <param name="options">Plan settings.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The line.</returns>
    public static AcquisitionLine PlanItem(uint itemId, string name, ItemAvailability availability, ItemSourceInfo source, PriceBook prices, AcquisitionOptions options, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(availability);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(options);
        var lines = new List<Fulfilment>();
        var owned = availability.Counted - availability.ToRetrieve;
        if (owned > 0)
        {
            lines.Add(Fulfilment.Of(SourceKind.Owned, owned));
        }

        if (availability.ToRetrieve > 0)
        {
            lines.Add(Fulfilment.Of(SourceKind.Retrieve, availability.ToRetrieve));
        }

        var left = availability.Missing;
        var choice = options.Overrides.GetValueOrDefault(itemId);
        if (left == 0)
        {
            return new AcquisitionLine(itemId, name, availability, lines, null);
        }

        if (options.ExcludedItems.Contains(itemId) || choice?.Exclude == true)
        {
            return new AcquisitionLine(itemId, name, availability, lines, new Unresolved(left, UnresolvedReason.Excluded));
        }

        if (choice?.Manual == true || choice?.ForceSource == SourceKind.Manual)
        {
            lines.Add(Fulfilment.Of(SourceKind.Manual, left));
            return new AcquisitionLine(itemId, name, availability, lines, null);
        }

        var force = choice?.ForceSource;
        bool Allowed(SourceKind kind) => force is null || force == kind;

        // Market quote from fresh-enough listings on allowed worlds.
        PriceQuote? market = null;
        if (source.Marketable && Allowed(SourceKind.Market))
        {
            var worlds = WorldsFor(prices.Market(itemId, options.Scope), options, choice);
            market = prices.QuoteListings(itemId, left, options.Scope, now, options.MaxExcess, worlds, options.Quality);
        }

        var merchantUnit = Allowed(SourceKind.Merchant) ? source.MerchantPrice : null;
        var merchantCost = merchantUnit is { } unit ? unit * left : (long?)null;

        // The merchant wins when the market is unpriced, short, or dearer for the whole need.
        // A mix (what the market has, the rest from the merchant) is used when it is cheaper than either alone.
        var marketCovers = market is { Cost: not null, Short: 0 };
        long? mixCost = market is { Cost: { } partCost, Short: > 0 } && merchantUnit is { } mixUnit ? partCost + (mixUnit * market.Short) : null;
        if (merchantCost is { } whole && (mixCost is null || whole <= mixCost) && (!marketCovers || whole <= market!.Cost))
        {
            lines.Add(Fulfilment.Of(SourceKind.Merchant, left, whole, source.Merchant));
            return new AcquisitionLine(itemId, name, availability, lines, null);
        }

        if (market is { Cost: not null } quote)
        {
            foreach (var byWorld in quote.Picked.GroupBy(l => l.World, StringComparer.OrdinalIgnoreCase))
            {
                var picked = byWorld.ToList();
                lines.Add(new Fulfilment(SourceKind.Market, picked.Sum(l => l.Quantity), picked.Sum(l => l.Cost), byWorld.Key, picked));
            }

            var bought = quote.Picked.Sum(l => l.Quantity);
            left = Math.Max(0, left - bought);
            if (left == 0)
            {
                return new AcquisitionLine(itemId, name, availability, lines, null);
            }

            if (merchantUnit is { } restUnit)
            {
                lines.Add(Fulfilment.Of(SourceKind.Merchant, left, restUnit * left, source.Merchant));
                return new AcquisitionLine(itemId, name, availability, lines, null);
            }
        }

        if (Allowed(SourceKind.Craft) && source.Craft is { } craft && (force == SourceKind.Craft || !source.Marketable))
        {
            lines.Add(Fulfilment.Of(SourceKind.Craft, left, source.CraftPrice * left, craft));
            return new AcquisitionLine(itemId, name, availability, lines, null);
        }

        // The special currency also takes what the market can't: listings only in stacks bigger than wanted (bait and
        // materials, Renomaly's Red Maggots, 2026-12-18), or the rest when the listings run out.
        var marketFallsShort = market is { OnlyLargerStacks: true } or { Cost: not null };
        if (Allowed(SourceKind.SpecialCurrency) && source.SpecialCurrency is { } currency && (force == SourceKind.SpecialCurrency || !source.Marketable || marketFallsShort))
        {
            lines.Add(Fulfilment.Of(SourceKind.SpecialCurrency, left, null, currency));
            return new AcquisitionLine(itemId, name, availability, lines, null);
        }

        var reason = market switch
        {
            // "Not sold" only when nothing in game sells or makes it (Renomaly, 2026-12-21: some Mog Station items are
            // sold in game too). A crafting or special-currency source the player turned off is its own reason.
            null when !source.Marketable && source.MerchantPrice is null && source.SpecialCurrency is null && source.Craft is null
                => UnresolvedReason.NoSource,
            null when !source.Marketable && source.MerchantPrice is null => UnresolvedReason.SourceOff,
            { OnlyLargerStacks: true } => UnresolvedReason.OnlyLargerStacks,
            { Cost: not null } => UnresolvedReason.NotEnoughListings,
            _ => UnresolvedReason.Unpriced,
        };
        return new AcquisitionLine(itemId, name, availability, lines, new Unresolved(left, reason));
    }

    private static HashSet<string>? WorldsFor(ItemMarket? market, AcquisitionOptions options, ItemOverride? choice)
    {
        if (choice?.ForceWorld is { Length: > 0 } only)
        {
            return new HashSet<string>([only], StringComparer.OrdinalIgnoreCase);
        }

        if (options.AllowedWorlds is null && options.ExcludedWorlds.Count == 0)
        {
            return null;
        }

        var all = options.AllowedWorlds ?? market?.Listings.Select(l => l.World).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        return all.Where(w => !options.ExcludedWorlds.Contains(w)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
