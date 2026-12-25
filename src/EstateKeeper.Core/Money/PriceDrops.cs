using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Money;

/// <summary>Where a price drop check looks for listings.</summary>
public enum PriceDropScope
{
    /// <summary>The player's home world only.</summary>
    HomeWorld,

    /// <summary>The home data centre.</summary>
    DataCentre,

    /// <summary>The whole physical region (for example North America), as "Cheapest in" does.</summary>
    Region,
}

/// <summary>The latest price drop seen for one wishlist line, saved on the line.</summary>
public sealed class PriceDropState
{
    /// <summary>Gets or sets the cheaper price for one, before tax.</summary>
    public long Price { get; set; }

    /// <summary>Gets or sets the world it is listed on, when known.</summary>
    public string? World { get; set; }

    /// <summary>Gets or sets when the check saw it.</summary>
    public DateTimeOffset SeenAt { get; set; }

    /// <summary>Gets or sets the price in the list (before tax) it was compared with.</summary>
    public long Reference { get; set; }

    /// <summary>Gets or sets the price (before tax) the player was last alerted at, or 0 when not alerted yet.</summary>
    public long AlertedPrice { get; set; }

    /// <summary>Gets or sets the list price (before tax) when the player was last alerted.</summary>
    public long AlertedReference { get; set; }

    /// <summary>Gets or sets the target (with tax) when the player was last alerted, or null.</summary>
    public long? AlertedTarget { get; set; }

    /// <summary>Gets how much cheaper, in whole percent of the list price (0 when there is no list price).</summary>
    public int PercentOff => Reference <= 0 ? 0 : (int)Math.Round(100.0 * (Reference - Price) / Reference);
}

/// <summary>One item to tell the player about.</summary>
/// <param name="Line">The wishlist line's id.</param>
/// <param name="ItemId">The game item.</param>
/// <param name="Name">The item's name.</param>
/// <param name="Price">The new price for one, before tax.</param>
/// <param name="World">Where it is listed, when known.</param>
/// <param name="Reference">The price in the list, before tax (0 when the line has none).</param>
/// <param name="Missing">How many are still needed.</param>
/// <param name="ByTarget">Whether the player's own target price triggered it, rather than the percentage.</param>
public sealed record PriceDropAlert(Guid Line, uint ItemId, string Name, long Price, string? World, long Reference, int Missing, bool ByTarget)
{
    /// <summary>Gets how much cheaper, in whole percent of the list price.</summary>
    public int PercentOff => Reference <= 0 ? 0 : (int)Math.Round(100.0 * (Reference - Price) / Reference);

    /// <summary>Gets what buying the missing pieces now saves against the list price, before tax.</summary>
    public long Saving => Reference <= Price ? 0 : (Reference - Price) * Missing;
}

/// <summary>
/// Wishlist price drop alerts (Renomaly asked for them 2026-12-18; mock-up estatekeeper/price-drop-alerts-concept.png).
/// While the player is logged in, the plugin fetches Universalis' cached summary prices for every line still missing
/// pieces and passes them here. A line alerts when the cheapest listing in the chosen scope is at least the set
/// percentage below the price in the list, or at or below the player's own target. It alerts once per drop: again only
/// when the price falls another step below the price it alerted at, or after the list price or target changes.
/// </summary>
public static class PriceDrops
{
    /// <summary>The default "cheaper by at least" percentage.</summary>
    public const int DefaultPercent = 15;

    /// <summary>How often the check runs while logged in.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(3);

    /// <summary>Gets the cheapest listing for a line in a scope, honouring the line's quality.</summary>
    /// <param name="price">Universalis' summary.</param>
    /// <param name="scope">Where to look.</param>
    /// <param name="quality">Which quality counts.</param>
    /// <returns>The cheapest entry, or null when nothing is listed.</returns>
    public static AggregatedEntry? Cheapest(AggregatedPrice price, PriceDropScope scope, ItemQuality quality)
    {
        ArgumentNullException.ThrowIfNull(price);
        var (nq, hq) = scope switch
        {
            PriceDropScope.HomeWorld => (price.MinWorld, price.MinWorldHq),
            PriceDropScope.DataCentre => (price.MinDataCentre, price.MinDataCentreHq),
            _ => (price.MinRegion, price.MinRegionHq),
        };

        var options = quality switch
        {
            ItemQuality.NqOnly => new[] { nq },
            ItemQuality.HqOnly => new[] { hq },
            _ => new[] { nq, hq },
        };

        return options.Where(e => e is { Price: > 0 }).OrderBy(e => e!.Price).FirstOrDefault();
    }

    /// <summary>
    /// Compares fresh prices with the lines and returns the drops to alert about, biggest saving first. Each line's
    /// <see cref="WishlistItem.PriceDrop"/> is updated in place: set while the market is cheaper than the list (that is
    /// what the green tag shows), cleared when it no longer is. Lines with nothing missing or no answer are left alone.
    /// </summary>
    /// <param name="lines">The wishlist lines to check, each with how many are still missing.</param>
    /// <param name="prices">Universalis' summaries by item id.</param>
    /// <param name="scope">Where to look.</param>
    /// <param name="percent">The "cheaper by at least" percentage.</param>
    /// <param name="quality">The quality each line accepts.</param>
    /// <param name="worldName">Maps a world id to its name.</param>
    /// <param name="homeWorld">The home world, named when the scope is one world.</param>
    /// <param name="now">The time of the check.</param>
    /// <returns>The alerts.</returns>
    public static IReadOnlyList<PriceDropAlert> Check(
        IEnumerable<(WishlistItem Line, int Missing)> lines,
        IReadOnlyDictionary<uint, AggregatedPrice> prices,
        PriceDropScope scope,
        int percent,
        Func<WishlistItem, ItemQuality> quality,
        Func<uint, string?> worldName,
        string? homeWorld,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(prices);
        return Check(lines, line => prices.GetValueOrDefault(line.ItemId), scope, percent, quality, worldName, homeWorld, now);
    }

    /// <summary>
    /// As the other overload, with each line's price looked up by line, so a shopping list can be priced only on the
    /// worlds its "Shop in" choice visits (Renomaly's QA recheck, 2026-12-19). Null leaves the line alone.
    /// </summary>
    public static IReadOnlyList<PriceDropAlert> Check(
        IEnumerable<(WishlistItem Line, int Missing)> lines,
        Func<WishlistItem, AggregatedPrice?> priceOf,
        PriceDropScope scope,
        int percent,
        Func<WishlistItem, ItemQuality> quality,
        Func<uint, string?> worldName,
        string? homeWorld,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(priceOf);
        ArgumentNullException.ThrowIfNull(quality);
        ArgumentNullException.ThrowIfNull(worldName);
        percent = Math.Clamp(percent, 1, 90);

        var alerts = new List<PriceDropAlert>();
        foreach (var (line, missing) in lines)
        {
            if (missing <= 0 || line.ItemId == 0 || priceOf(line) is not { } price)
            {
                continue;
            }

            if (Cheapest(price, scope, quality(line)) is not { } best)
            {
                // Nothing listed in the scope: nothing is cheaper now.
                line.PriceDrop = null;
                continue;
            }

            var reference = Math.Max(0, line.EstimatedPrice);
            var byPercent = reference > 0 && best.Price <= Below(reference, percent);
            var byTarget = line.PriceAlertTarget is > 0 && MarketRun.WithTax(best.Price) <= line.PriceAlertTarget.Value;
            var cheaper = reference > 0 && best.Price < reference;
            if (!byPercent && !byTarget)
            {
                // Still show the tag for a small drop the player already heard about; otherwise clear it.
                if (cheaper && line.PriceDrop is { AlertedPrice: > 0 } kept && kept.AlertedReference == reference)
                {
                    kept.Price = best.Price;
                    kept.World = WorldOf(best, scope, worldName, homeWorld);
                    kept.SeenAt = now;
                    kept.Reference = reference;
                }
                else
                {
                    line.PriceDrop = null;
                }

                continue;
            }

            var state = line.PriceDrop ?? new PriceDropState();
            var world = WorldOf(best, scope, worldName, homeWorld);
            var alertedBefore = state.AlertedPrice > 0 && state.AlertedReference == reference && state.AlertedTarget == line.PriceAlertTarget;
            var fresh = !alertedBefore || best.Price <= Below(state.AlertedPrice, percent);
            state.Price = best.Price;
            state.World = world;
            state.SeenAt = now;
            state.Reference = reference;
            if (fresh)
            {
                state.AlertedPrice = best.Price;
                state.AlertedReference = reference;
                state.AlertedTarget = line.PriceAlertTarget;
                alerts.Add(new PriceDropAlert(line.Id, line.ItemId, line.Name, best.Price, world, reference, missing, byTarget && !byPercent));
            }

            line.PriceDrop = state;
        }

        return alerts.OrderByDescending(a => a.Saving).ThenByDescending(a => a.PercentOff).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The lines whose summary price would alert, before the live listings confirm it (Renomaly's live check of
    /// 2026-12-18 found Universalis' cached summary hours behind the market). Changes nothing.
    /// </summary>
    /// <returns>The item ids worth confirming.</returns>
    public static IReadOnlyCollection<uint> Candidates(
        IEnumerable<(WishlistItem Line, int Missing)> lines,
        IReadOnlyDictionary<uint, AggregatedPrice> prices,
        PriceDropScope scope,
        int percent,
        Func<WishlistItem, ItemQuality> quality)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(quality);
        percent = Math.Clamp(percent, 1, 90);
        var ids = new HashSet<uint>();
        foreach (var (line, missing) in lines)
        {
            if (missing > 0 && line.ItemId != 0 && prices.TryGetValue(line.ItemId, out var price) && Cheapest(price, scope, quality(line)) is { } best
                && ((line.EstimatedPrice > 0 && best.Price <= Below(line.EstimatedPrice, percent))
                    || (line.PriceAlertTarget is > 0 && MarketRun.WithTax(best.Price) <= line.PriceAlertTarget.Value)))
            {
                ids.Add(line.ItemId);
            }
        }

        return ids;
    }

    /// <summary>
    /// Turns live listings fetched for the chosen scope into a summary that <see cref="Check"/> reads: the cheapest
    /// normal- and high-quality listing whose world's data may still be used (the same freshness rules as the
    /// Shopping Planner), at every level, since the listings were asked for that scope.
    /// </summary>
    /// <param name="market">The listings.</param>
    /// <param name="worldId">Maps a world name to its id.</param>
    /// <param name="rules">The freshness rules.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The summary.</returns>
    /// <param name="allowed">The worlds a list may buy on, or null for every world in the listings.</param>
    public static AggregatedPrice FromListings(ItemMarket market, Func<string, uint?> worldId, FreshnessRules rules, DateTimeOffset now, IReadOnlySet<string>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(market);
        ArgumentNullException.ThrowIfNull(worldId);
        ArgumentNullException.ThrowIfNull(rules);
        var usable = market.Listings
            .Where(l => l.Unit > 0 && (allowed is null || allowed.Contains(l.World)) && FreshnessRules.Actionable(rules.Of(market.UploadOf(l.World), now)))
            .ToList();
        AggregatedEntry? Min(bool hq) => usable.Where(l => l.Hq == hq).OrderBy(l => l.Unit).Select(l => new AggregatedEntry(l.Unit, worldId(l.World))).FirstOrDefault();
        var nq = Min(false);
        var hq = Min(true);
        return new AggregatedPrice
        {
            ItemId = market.ItemId,
            MinWorld = nq,
            MinDataCentre = nq,
            MinRegion = nq,
            MinWorldHq = hq,
            MinDataCentreHq = hq,
            MinRegionHq = hq,
        };
    }

    /// <summary>
    /// Gets the price an item is planned with while none of its listings are known: the one in the list, or the cheaper one
    /// that was seen since.
    /// </summary>
    /// <param name="line">The wishlist line.</param>
    /// <param name="allowed">The worlds its list may buy on, or null for every world.</param>
    /// <returns>The price for one before tax, where it was and when it was seen, or null when there's none.</returns>
    public static (long Price, string World, DateTimeOffset? Seen)? Saved(WishlistItem line, IReadOnlySet<string>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.PriceDrop is { Price: > 0, World: { Length: > 0 } world } drop
            && (allowed is null || allowed.Contains(world))
            && (line.EstimatedPrice <= 0 || drop.Price < line.EstimatedPrice)
                ? (drop.Price, world, drop.SeenAt)
            : line is { EstimatedPrice: > 0, PriceWorld: { Length: > 0 } on } ? (line.EstimatedPrice, on, line.PriceFetchedAt)
            : null;
    }

    /// <summary>Writes the cheaper price into the list ("Use this price"). The tag goes, since the list now matches.</summary>
    /// <param name="line">The wishlist line.</param>
    /// <param name="now">When.</param>
    /// <returns>True when there was a drop to use.</returns>
    public static bool Use(WishlistItem line, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.PriceDrop is not { Price: > 0 } drop)
        {
            return false;
        }

        line.EstimatedPrice = drop.Price;
        line.PriceWorld = drop.World;
        line.PriceDataCentre = null;
        line.PriceFetchedAt = now;
        line.PriceUploadedAt = null;
        line.PriceDrop = null;
        return true;
    }

    /// <summary>Gets the price <paramref name="percent"/> percent below <paramref name="price"/>, rounded down.</summary>
    public static long Below(long price, int percent) => price * (100 - Math.Clamp(percent, 0, 100)) / 100;

    private static string? WorldOf(AggregatedEntry entry, PriceDropScope scope, Func<uint, string?> worldName, string? homeWorld) =>
        entry.WorldId is { } id ? worldName(id) : scope == PriceDropScope.HomeWorld ? homeWorld : null;
}
