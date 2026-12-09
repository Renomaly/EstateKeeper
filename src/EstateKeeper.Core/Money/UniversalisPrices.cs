using System.Text.Json;

namespace EstateKeeper.Core.Money;

/// <summary>Reads lowest listing prices from a Universalis <c>GET /api/v2/{world or data center}/{item ids}</c> response.</summary>
public static class UniversalisPrices
{
    /// <summary>Most item ids Universalis accepts in one request.</summary>
    public const int MaxIdsPerRequest = 100;

    /// <summary>
    /// Universalis' name for the region a data center belongs to. Known data centers are matched by
    /// name; others fall back to the game's region row (1 Japan, 2 North America, 3 Europe, 4 Oceania).
    /// </summary>
    public static string? RegionName(string dataCenter, uint regionRow = 0) => dataCenter.ToUpperInvariant() switch
    {
        "ELEMENTAL" or "GAIA" or "MANA" or "METEOR" => "Japan",
        "AETHER" or "PRIMAL" or "CRYSTAL" or "DYNAMIS" => "North-America",
        "CHAOS" or "LIGHT" => "Europe",
        "MATERIA" => "Oceania",
        _ => regionRow switch
        {
            1 => "Japan",
            2 => "North-America",
            3 => "Europe",
            4 => "Oceania",
            _ => null,
        },
    };

    /// <summary>
    /// Parses the response. One id returns the item object itself; several return <c>{ "items": { "id": item } }</c>.
    /// Each item's <c>minPrice</c> is the cheapest listing. Items with no listings are left out.
    /// </summary>
    public static IReadOnlyDictionary<uint, long> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var prices = new Dictionary<uint, long>();
        var root = doc.RootElement;
        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in items.EnumerateObject())
            {
                Read(item.Value, prices, uint.TryParse(item.Name, out var id) ? id : null);
            }
        }
        else
        {
            Read(root, prices, null);
        }

        return prices;
    }

    /// <summary>Listings Universalis hasn't seen confirmed for longer than this are treated as gone.</summary>
    public static readonly TimeSpan MaxListingAge = TimeSpan.FromDays(3);

    /// <summary>
    /// Parses a region (or data center) response requested with <c>listings=N</c>, and finds for each item
    /// the cheapest listings on up to <paramref name="count"/> different worlds other than
    /// <paramref name="excludeWorld"/>, cheapest first. Listings whose <c>lastReviewTime</c> is older than
    /// <see cref="MaxListingAge"/> are skipped, because Universalis keeps them until someone visits that
    /// world's market board again and they have often sold long ago.
    /// </summary>
    public static IReadOnlyDictionary<uint, IReadOnlyList<WorldPrice>> CheapestElsewhere(string json, string excludeWorld, DateTimeOffset now, int count = 2)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new Dictionary<uint, IReadOnlyList<WorldPrice>>();
        var root = doc.RootElement;
        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
        {
            foreach (var item in items.EnumerateObject())
            {
                ReadElsewhere(item.Value, uint.TryParse(item.Name, out var id) ? id : null, excludeWorld, now, count, result);
            }
        }
        else
        {
            ReadElsewhere(root, null, excludeWorld, now, count, result);
        }

        return result;
    }

    private static void ReadElsewhere(JsonElement item, uint? id, string excludeWorld, DateTimeOffset now, int count, Dictionary<uint, IReadOnlyList<WorldPrice>> result)
    {
        if (id is null && item.TryGetProperty("itemID", out var idElement) && idElement.TryGetUInt32(out var parsed))
        {
            id = parsed;
        }

        if (id is not { } itemId || !item.TryGetProperty("listings", out var listings) || listings.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var oldest = now - MaxListingAge;
        var best = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var listing in listings.EnumerateArray())
        {
            if (!listing.TryGetProperty("pricePerUnit", out var priceElement) || !priceElement.TryGetInt64(out var price) || price <= 0
                || !listing.TryGetProperty("worldName", out var worldElement) || worldElement.GetString() is not { Length: > 0 } world
                || world.Equals(excludeWorld, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (listing.TryGetProperty("lastReviewTime", out var reviewed) && reviewed.TryGetInt64(out var seconds)
                && DateTimeOffset.FromUnixTimeSeconds(seconds) < oldest)
            {
                continue;
            }

            if (!best.TryGetValue(world, out var current) || price < current)
            {
                best[world] = price;
            }
        }

        if (best.Count > 0)
        {
            result[itemId] = best.OrderBy(p => p.Value).Take(count).Select(p => new WorldPrice { World = p.Key, Price = p.Value }).ToList();
        }
    }

    private static void Read(JsonElement item, Dictionary<uint, long> prices, uint? id)
    {
        if (id is null && item.TryGetProperty("itemID", out var idElement) && idElement.TryGetUInt32(out var parsed))
        {
            id = parsed;
        }

        if (id is { } itemId && item.TryGetProperty("minPrice", out var min) && min.TryGetInt64(out var price) && price > 0)
        {
            prices[itemId] = price;
        }
    }
}
