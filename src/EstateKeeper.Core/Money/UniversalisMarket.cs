using System.Text.Json;

namespace EstateKeeper.Core.Money;

/// <summary>
/// Reads Universalis responses into <see cref="ItemMarket"/> and <see cref="AggregatedPrice"/> (Renomaly approved the
/// Universalis review, 2026-12-14). Field names come from the Universalis server source: listings carry
/// <c>lastReviewTime</c> in seconds; <c>lastUploadTime</c>, <c>worldUploadTimes</c> and aggregated timestamps are in
/// milliseconds. Seller, retainer and buyer names are skipped and never kept.
/// </summary>
public static class UniversalisMarket
{
    /// <summary>The listing fields a run needs, for the <c>fields=</c> filter (multi-item form).</summary>
    public const string ListingFields =
        "items.itemID,items.lastUploadTime,items.listingsCount,items.unitsForSale,items.worldUploadTimes," +
        "items.listings.pricePerUnit,items.listings.quantity,items.listings.hq,items.listings.tax," +
        "items.listings.lastReviewTime,items.listings.worldName,items.listings.listingID";

    /// <summary>Builds the path for listings of several items, with the fields filter.</summary>
    /// <param name="scope">World, data centre or region name.</param>
    /// <param name="ids">Up to 100 item ids.</param>
    /// <param name="listings">How many listings per item.</param>
    /// <returns>The path under <c>/api/v2/</c>.</returns>
    public static string ListingsPath(string scope, IReadOnlyCollection<uint> ids, int listings)
    {
        ArgumentNullException.ThrowIfNull(ids);
        // One id answers with the item itself, so ask for two forms of the same filter to keep the reader simple.
        var fields = ids.Count == 1 ? ListingFields.Replace("items.", string.Empty, StringComparison.Ordinal) : ListingFields;
        return $"{Uri.EscapeDataString(scope)}/{string.Join(',', ids)}?listings={listings}&entries=0&fields={fields}";
    }

    /// <summary>Builds the path for aggregated prices of up to 100 items.</summary>
    /// <param name="scope">World, data centre or region name.</param>
    /// <param name="ids">Item ids.</param>
    /// <returns>The path under <c>/api/v2/</c>.</returns>
    public static string AggregatedPath(string scope, IEnumerable<uint> ids) => $"aggregated/{Uri.EscapeDataString(scope)}/{string.Join(',', ids)}";

    /// <summary>Parses a currently-shown response for one or several items.</summary>
    /// <param name="json">The response.</param>
    /// <param name="scope">The world, data centre or region asked for.</param>
    /// <param name="now">When it was fetched.</param>
    /// <param name="worldName">Maps a world id to its name, for upload times.</param>
    /// <param name="asked">How many listings an item were asked for, to know when there can be more; 0 when not limited.</param>
    /// <returns>Each item's market.</returns>
    public static IReadOnlyDictionary<uint, ItemMarket> ParseListings(string json, string scope, DateTimeOffset now, Func<uint, string?> worldName, int asked = 0)
    {
        ArgumentNullException.ThrowIfNull(worldName);
        using var doc = JsonDocument.Parse(json);
        var result = new Dictionary<uint, ItemMarket>();
        var root = doc.RootElement;
        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in items.EnumerateObject())
            {
                if (ReadMarket(item.Value, uint.TryParse(item.Name, out var id) ? id : null, scope, now, worldName, asked) is { } market)
                {
                    result[market.ItemId] = market;
                }
            }
        }
        else if (ReadMarket(root, null, scope, now, worldName, asked) is { } single)
        {
            result[single.ItemId] = single;
        }

        return result;
    }

    /// <summary>Parses an aggregated response.</summary>
    /// <param name="json">The response.</param>
    /// <returns>Each item's summary, and the ids Universalis couldn't answer for.</returns>
    public static (IReadOnlyDictionary<uint, AggregatedPrice> Prices, IReadOnlyList<uint> Failed) ParseAggregated(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var prices = new Dictionary<uint, AggregatedPrice>();
        var failed = new List<uint>();
        var root = doc.RootElement;
        if (root.TryGetProperty("failedItems", out var bad) && bad.ValueKind == JsonValueKind.Array)
        {
            failed.AddRange(bad.EnumerateArray().Where(e => e.TryGetUInt32(out _)).Select(e => e.GetUInt32()));
        }

        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return (prices, failed);
        }

        foreach (var r in results.EnumerateArray())
        {
            if (!r.TryGetProperty("itemId", out var idElement) || !idElement.TryGetUInt32(out var id))
            {
                continue;
            }

            var nq = r.TryGetProperty("nq", out var n) ? n : default;
            var hq = r.TryGetProperty("hq", out var h) ? h : default;
            var uploads = new Dictionary<uint, DateTimeOffset>();
            if (r.TryGetProperty("worldUploadTimes", out var times) && times.ValueKind == JsonValueKind.Array)
            {
                foreach (var t in times.EnumerateArray())
                {
                    if (t.TryGetProperty("worldId", out var w) && w.TryGetUInt32(out var worldId)
                        && t.TryGetProperty("timestamp", out var ts) && ts.TryGetInt64(out var ms) && ms > 0)
                    {
                        uploads[worldId] = DateTimeOffset.FromUnixTimeMilliseconds(ms);
                    }
                }
            }

            prices[id] = new AggregatedPrice
            {
                ItemId = id,
                MinWorld = Entry(nq, "minListing", "world"),
                MinDataCentre = Entry(nq, "minListing", "dc"),
                MinRegion = Entry(nq, "minListing", "region"),
                MinRegionHq = Entry(hq, "minListing", "region"),
                MinWorldHq = Entry(hq, "minListing", "world"),
                MinDataCentreHq = Entry(hq, "minListing", "dc"),
                AverageSaleRegion = Number(nq, "averageSalePrice", "region", "price"),
                DailyVelocityRegion = Number(nq, "dailySaleVelocity", "region", "quantity"),
                WorldUploads = uploads,
            };
        }

        return (prices, failed);
    }

    private static AggregatedEntry? Entry(JsonElement quality, string group, string level)
    {
        if (quality.ValueKind != JsonValueKind.Object || !quality.TryGetProperty(group, out var g) || g.ValueKind != JsonValueKind.Object
            || !g.TryGetProperty(level, out var e) || e.ValueKind != JsonValueKind.Object
            || !e.TryGetProperty("price", out var p) || !p.TryGetInt64(out var price) || price <= 0)
        {
            return null;
        }

        uint? world = e.TryGetProperty("worldId", out var w) && w.TryGetUInt32(out var worldId) ? worldId : null;
        return new AggregatedEntry(price, world);
    }

    private static double? Number(JsonElement quality, string group, string level, string field) =>
        quality.ValueKind == JsonValueKind.Object && quality.TryGetProperty(group, out var g) && g.ValueKind == JsonValueKind.Object
        && g.TryGetProperty(level, out var e) && e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty(field, out var v) && v.TryGetDouble(out var d) ? d : null;

    private static ItemMarket? ReadMarket(JsonElement item, uint? id, string scope, DateTimeOffset now, Func<uint, string?> worldName, int asked)
    {
        if (id is null && item.TryGetProperty("itemID", out var idElement) && idElement.TryGetUInt32(out var parsed))
        {
            id = parsed;
        }

        if (id is not { } itemId)
        {
            return null;
        }

        var listings = new List<MarketListing>();
        if (item.TryGetProperty("listings", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in array.EnumerateArray())
            {
                if (!l.TryGetProperty("pricePerUnit", out var p) || !p.TryGetInt64(out var unit) || unit <= 0
                    || !l.TryGetProperty("quantity", out var q) || !q.TryGetInt32(out var quantity) || quantity <= 0)
                {
                    continue;
                }

                var world = l.TryGetProperty("worldName", out var w) && w.GetString() is { Length: > 0 } name ? name : scope;
                var reviewed = l.TryGetProperty("lastReviewTime", out var r) && r.TryGetInt64(out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : DateTimeOffset.MinValue;
                var tax = l.TryGetProperty("tax", out var t) && t.TryGetInt64(out var taxValue) ? taxValue : 0;
                var hq = l.TryGetProperty("hq", out var h) && h.ValueKind == JsonValueKind.True;
                var listingId = l.TryGetProperty("listingID", out var li) && li.ValueKind == JsonValueKind.String ? li.GetString() ?? string.Empty : string.Empty;
                listings.Add(new MarketListing(world, quantity, unit, hq, tax, reviewed, listingId));
            }
        }

        var uploads = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        if (item.TryGetProperty("worldUploadTimes", out var times) && times.ValueKind == JsonValueKind.Object)
        {
            foreach (var t in times.EnumerateObject())
            {
                if (uint.TryParse(t.Name, out var worldId) && t.Value.TryGetInt64(out var ms) && ms > 0 && worldName(worldId) is { } name)
                {
                    uploads[name] = DateTimeOffset.FromUnixTimeMilliseconds(ms);
                }
            }
        }

        DateTimeOffset? last = item.TryGetProperty("lastUploadTime", out var lu) && lu.TryGetInt64(out var lastMs) && lastMs > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(lastMs)
            : null;
        return new ItemMarket
        {
            ItemId = itemId,
            Scope = scope,
            Listings = listings.OrderBy(l => l.Unit).ToList(),
            ListingsCount = item.TryGetProperty("listingsCount", out var lc) && lc.TryGetInt32(out var count) ? count : listings.Count,
            UnitsForSale = item.TryGetProperty("unitsForSale", out var us) && us.TryGetInt32(out var units) ? units : listings.Sum(l => l.Quantity),
            WorldUploads = uploads,
            LastUpload = last,
            FetchedAt = now,
            Cut = asked > 0 && array.ValueKind == JsonValueKind.Array && array.GetArrayLength() >= asked,
        };
    }
}
