using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>A cheaper listing the planner left out because its world's prices are too old.</summary>
/// <param name="World">The world.</param>
/// <param name="Unit">The price for one, before tax.</param>
/// <param name="Uploaded">When that world's prices for the item were last seen.</param>
public sealed record SkippedPrice(string World, long Unit, DateTimeOffset Uploaded);

/// <summary>
/// How old a market price may be before the planner ignores it, and the words for a price's age (Renomaly asked why
/// cheaper prices weren't used and approved estatekeeper/old-prices-concept.png, 2026-12-15). Universalis only knows a
/// world's prices from the last time someone opened the item's board there, so an old listing is often gone.
/// </summary>
public static class PriceAge
{
    /// <summary>The age past which a price that is used is marked on its row.</summary>
    public static readonly TimeSpan Marked = TimeSpan.FromHours(24);

    /// <summary>The age past which a price isn't even used to save a trip.</summary>
    public static readonly TimeSpan Oldest = TimeSpan.FromDays(7);

    /// <summary>Gets the limits offered, in hours.</summary>
    public static IReadOnlyList<int> Choices { get; } = [6, 12, 24, 72, 168];

    /// <summary>Gets the words for a limit: hours up to a day, then days.</summary>
    /// <param name="hours">The limit in hours.</param>
    /// <returns>For example "24 hours" or "3 days".</returns>
    public static string Label(double hours)
    {
        var whole = (int)Math.Round(hours);
        if (whole > 24 && whole % 24 == 0)
        {
            return $"{whole / 24} days";
        }

        return whole == 1 ? "1 hour" : $"{whole} hours";
    }

    /// <summary>Gets how long ago a price was seen, in words.</summary>
    /// <param name="uploaded">When it was seen.</param>
    /// <param name="now">The time now.</param>
    /// <returns>For example "5 days ago" or "16 hours ago".</returns>
    public static string Ago(DateTimeOffset uploaded, DateTimeOffset now)
    {
        var age = now - uploaded;
        if (age >= TimeSpan.FromHours(48))
        {
            return $"{(int)age.TotalDays} days ago";
        }

        var hours = Math.Max(1, (int)age.TotalHours);
        return hours == 1 ? "1 hour ago" : $"{hours} hours ago";
    }

    /// <summary>The rules with the planning limit set to a list's own; the earlier steps never come after it.</summary>
    /// <param name="rules">The rules from Settings.</param>
    /// <param name="hours">The list's limit in hours.</param>
    /// <returns>The rules to plan that list with.</returns>
    public static FreshnessRules With(FreshnessRules rules, double hours)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var limit = TimeSpan.FromHours(Math.Clamp(hours, 0.1, 24 * 365));
        return new FreshnessRules(rules.Warn < limit ? rules.Warn : limit, rules.Stale < limit ? rules.Stale : limit, limit);
    }

    /// <summary>Gets the listings past the age limit that a plan may still use to save a trip (<see cref="Oldest"/>).</summary>
    /// <param name="market">What Universalis returned for the item.</param>
    /// <param name="rules">The rules the list is planned with.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The listings.</returns>
    public static IReadOnlyList<MarketListing> Older(ItemMarket market, FreshnessRules rules, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(market);
        ArgumentNullException.ThrowIfNull(rules);
        return [.. market.Listings.Where(l => market.UploadOf(l.World) is { } seen && rules.Of(seen, now) == PriceFreshness.Historical && now - seen <= Oldest)];
    }

    /// <summary>
    /// Finds the cheapest of the listings a list could buy when all of them are past its age limit. Such an item is for
    /// sale as far as anyone knows, so it mustn't read as if nobody lists it (DalamudQA, 2026-12-31).
    /// </summary>
    /// <param name="market">What Universalis returned for the item.</param>
    /// <param name="rules">The rules the list is planned with.</param>
    /// <param name="now">The time now.</param>
    /// <param name="mayBuy">Whether the list could buy a listing: its world and quality are right.</param>
    /// <returns>The cheapest one, or null when there are none or one of them is recent enough.</returns>
    public static SkippedPrice? OnlyOld(ItemMarket market, FreshnessRules rules, DateTimeOffset now, Func<MarketListing, bool> mayBuy)
    {
        ArgumentNullException.ThrowIfNull(market);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(mayBuy);
        SkippedPrice? cheapest = null;
        foreach (var listing in market.Listings.Where(mayBuy))
        {
            var uploaded = market.UploadOf(listing.World);
            var freshness = rules.Of(uploaded, now);
            if (FreshnessRules.Actionable(freshness))
            {
                return null;
            }

            if (freshness == PriceFreshness.Historical && uploaded is { } at && (cheapest is null || listing.Unit < cheapest.Unit))
            {
                cheapest = new SkippedPrice(listing.World, listing.Unit, at);
            }
        }

        return cheapest;
    }

    /// <summary>
    /// Finds the cheapest listing that was left out only for its age, when it beats every listing that may be used.
    /// </summary>
    /// <param name="market">What Universalis returned for the item.</param>
    /// <param name="rules">The rules the list is planned with.</param>
    /// <param name="now">The time now.</param>
    /// <param name="mayVisit">Whether the run may shop on a world; null allows all.</param>
    /// <returns>The skipped listing, or null when nothing cheaper was left out.</returns>
    public static SkippedPrice? Skipped(ItemMarket market, FreshnessRules rules, DateTimeOffset now, Func<string, bool>? mayVisit = null)
    {
        ArgumentNullException.ThrowIfNull(market);
        ArgumentNullException.ThrowIfNull(rules);
        long? best = null;
        SkippedPrice? skipped = null;
        foreach (var listing in market.Listings)
        {
            if (mayVisit is not null && !mayVisit(listing.World))
            {
                continue;
            }

            var uploaded = market.UploadOf(listing.World);
            var freshness = rules.Of(uploaded, now);
            if (FreshnessRules.Actionable(freshness))
            {
                best = best is null || listing.Unit < best ? listing.Unit : best;
            }
            else if (freshness == PriceFreshness.Historical && uploaded is { } at && (skipped is null || listing.Unit < skipped.Unit))
            {
                skipped = new SkippedPrice(listing.World, listing.Unit, at);
            }
        }

        return skipped is not null && (best is null || skipped.Unit < best) ? skipped : null;
    }
}
