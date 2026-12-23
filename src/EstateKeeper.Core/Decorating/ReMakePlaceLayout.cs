using System.Text.Json;

namespace EstateKeeper.Core.Decorating;

/// <summary>One furnishing a layout uses, with how many.</summary>
/// <param name="ItemId">The game item id, or 0 when the file only names it.</param>
/// <param name="Name">The name in the file.</param>
/// <param name="Outdoor">Whether it goes in the yard.</param>
/// <param name="Count">How many the layout uses.</param>
/// <param name="Fixture">Whether it came from a fixture list (roof, walls, windows, doors…).</param>
public sealed record LayoutItem(uint ItemId, string Name, bool Outdoor, int Count, bool Fixture = false);

/// <summary>A dye colour a layout uses, with how many pieces are dyed it (one dye each).</summary>
/// <param name="Rgb">The colour as 0xRRGGBB, matching the game's Stain colour.</param>
/// <param name="Count">How many pieces use it.</param>
public sealed record LayoutDye(uint Rgb, int Count);

/// <summary>Pieces of one furnishing that a layout dyes one colour.</summary>
/// <param name="ItemId">The furnishing's item id.</param>
/// <param name="Rgb">The colour as 0xRRGGBB.</param>
/// <param name="Count">How many pieces of it use that colour.</param>
public sealed record LayoutDyedPiece(uint ItemId, uint Rgb, int Count);

/// <summary>
/// Reads a Re:MakePlace layout file (JSON) into a shopping list. Furniture lists (indoor and outdoor) and
/// items attached to other furniture are counted; exterior fixtures (roof, walls, windows…) only when asked.
/// Interior fixtures (room walls, floors, lights) are always left out: designs often list ones the layout doesn't need
/// (Renomaly, 2026-12-22). A wall on a partition is part of that partition, so it stays.
/// Unknown or missing fields are skipped rather than failing, since the format grows between versions.
/// </summary>
public static class ReMakePlaceLayout
{
    /// <summary>Parses a layout.</summary>
    /// <param name="json">The file's text.</param>
    /// <param name="includeFixtures">Whether to count the exterior's fixtures too.</param>
    /// <returns>Each furnishing once, with its count, most used first.</returns>
    /// <exception cref="FormatException">The text isn't a Re:MakePlace layout.</exception>
    public static IReadOnlyList<LayoutItem> Parse(string json, bool includeFixtures = false)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException e)
        {
            throw new FormatException("This file isn't a Re:MakePlace layout (it isn't valid JSON).", e);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("This file isn't a Re:MakePlace layout.");
            }

            var counts = new Dictionary<(uint Id, string Name, bool Outdoor), int>();
            var fixtures = new HashSet<(uint Id, string Name, bool Outdoor)>();
            var foundList = false;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var name = property.Name;
                var isFurniture = name.Contains("Furniture", StringComparison.OrdinalIgnoreCase);
                var isFixture = name.Contains("Fixture", StringComparison.OrdinalIgnoreCase);
                if (property.Value.ValueKind != JsonValueKind.Array || (!isFurniture && !(includeFixtures && isFixture && IsOutdoor(name))))
                {
                    continue;
                }

                foundList |= isFurniture;
                var outdoor = IsOutdoor(name);
                foreach (var entry in property.Value.EnumerateArray())
                {
                    if (isFixture && !isFurniture)
                    {
                        AddFixture(entry, outdoor, counts, fixtures);
                    }
                    else
                    {
                        Add(entry, outdoor, counts, depth: 0);
                    }
                }
            }

            if (!foundList)
            {
                throw new FormatException("This file has no furniture list, so it doesn't look like a Re:MakePlace layout.");
            }

            // Where the same name appears with and without an id, fold the nameless-id count into the id'd one.
            var merged = new Dictionary<(uint Id, string Name, bool Outdoor), int>();
            foreach (var ((id, itemName, outdoor), n) in counts)
            {
                var key = (id, itemName, outdoor);
                if (id == 0 && counts.Keys.FirstOrDefault(k => k.Id != 0 && k.Outdoor == outdoor && string.Equals(k.Name, itemName, StringComparison.OrdinalIgnoreCase)) is { Id: not 0 } withId)
                {
                    key = withId;
                }

                merged[key] = merged.GetValueOrDefault(key) + n;
            }

            return merged
                .Select(kv => new LayoutItem(kv.Key.Id, kv.Key.Name, kv.Key.Outdoor, kv.Value, fixtures.Contains(kv.Key)))
                .OrderByDescending(i => i.Count)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>
    /// Counts the dyes a layout uses. Each dyed piece has <c>"properties": { "color": "RRGGBBAA" }</c> (Re:MakePlace file
    /// from Renomaly, 2026-12-14) and takes one dye. Undyed pieces have no colour or an empty one.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="side">Which side's furniture to count.</param>
    /// <returns>Each colour once, with how many pieces use it, most used first.</returns>
    /// <exception cref="FormatException">The text isn't valid JSON.</exception>
    public static IReadOnlyList<LayoutDye> Dyes(string json, LayoutSide side = LayoutSide.Both) =>
        DyedPieces(json, side).GroupBy(p => p.Rgb).Select(g => new LayoutDye(g.Key, g.Sum(p => p.Count)))
            .OrderByDescending(d => d.Count).ThenBy(d => d.Rgb).ToList();

    /// <summary>
    /// Gets which furnishings a layout dyes and in which colour, so pieces the player owns already dyed that colour
    /// need no dye (Renomaly, 2026-12-21). Pieces without an item id count under item 0.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="side">Which side's furniture to count.</param>
    /// <returns>Each furnishing and colour once, with how many pieces use it.</returns>
    /// <exception cref="FormatException">The text isn't valid JSON.</exception>
    public static IReadOnlyList<LayoutDyedPiece> DyedPieces(string json, LayoutSide side = LayoutSide.Both)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException e)
        {
            throw new FormatException("This file isn't a Re:MakePlace layout (it isn't valid JSON).", e);
        }

        using (doc)
        {
            var counts = new Dictionary<(uint ItemId, uint Rgb), int>();
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.Array && property.Name.Contains("Furniture", StringComparison.OrdinalIgnoreCase)
                        && side.Includes(IsOutdoor(property.Name)))
                    {
                        foreach (var entry in property.Value.EnumerateArray())
                        {
                            AddDye(entry, counts, 0);
                        }
                    }
                }
            }

            return counts.Select(kv => new LayoutDyedPiece(kv.Key.ItemId, kv.Key.Rgb, kv.Value))
                .OrderBy(p => p.ItemId).ThenBy(p => p.Rgb).ToList();
        }
    }

    /// <summary>Reads a Re:MakePlace colour such as "6A4B3700" (RGBA) as 0xRRGGBB.</summary>
    /// <param name="text">The colour.</param>
    /// <returns>The colour, or null when empty or not a colour.</returns>
    public static uint? Colour(string? text) =>
        text is { Length: >= 6 } && uint.TryParse(text.AsSpan(0, 6), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var rgb) ? rgb : null;

    private static bool IsOutdoor(string list) =>
        list.StartsWith("exterior", StringComparison.OrdinalIgnoreCase) || list.StartsWith("outdoor", StringComparison.OrdinalIgnoreCase);

    private static void AddDye(JsonElement entry, Dictionary<(uint ItemId, uint Rgb), int> counts, int depth)
    {
        if (entry.ValueKind != JsonValueKind.Object || depth > 8)
        {
            return;
        }

        if (entry.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
            && properties.TryGetProperty("color", out var color) && color.ValueKind == JsonValueKind.String
            && Colour(color.GetString()) is { } rgb)
        {
            var key = (ItemIdOf(entry), rgb);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        foreach (var field in entry.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Array && field.Name.Contains("attach", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var child in field.Value.EnumerateArray())
                {
                    AddDye(child, counts, depth + 1);
                }
            }
        }
    }

    /// <summary>
    /// A fixture row: <c>{ "level": "Ground Floor", "type": "Light", "name": "Wisteria Ceiling Lamp", "itemId": … }</c>.
    /// The "District" row only names the district, so it's skipped (Renomaly's Re:MakePlace screenshot, 2026-12-21).
    /// </summary>
    private static void AddFixture(JsonElement entry, bool outdoor, Dictionary<(uint, string, bool), int> counts, HashSet<(uint, string, bool)> fixtures)
    {
        if (entry.ValueKind != JsonValueKind.Object
            || (entry.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                && string.Equals(type.GetString(), "District", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var before = counts.Keys.ToHashSet();
        Add(entry, outdoor, counts, depth: 0);
        foreach (var key in counts.Keys.Where(k => !before.Contains(k)))
        {
            fixtures.Add(key);
        }
    }

    private static void Add(JsonElement entry, bool outdoor, Dictionary<(uint, string, bool), int> counts, int depth)
    {
        if (entry.ValueKind != JsonValueKind.Object || depth > 8)
        {
            return;
        }

        var id = ItemIdOf(entry);
        var name = string.Empty;
        foreach (var field in entry.EnumerateObject())
        {
            if ((field.NameEquals("name") || field.NameEquals("Name")) && field.Value.ValueKind == JsonValueKind.String)
            {
                name = field.Value.GetString()?.Trim() ?? string.Empty;
            }
        }

        if (id != 0 || name.Length > 0)
        {
            var key = (id, name, outdoor);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        // A picture frame's painting is its own item: "properties": { "material": { "name", "itemId" } } (Re:MakePlace
        // file from Renomaly, 2026-12-14).
        if (entry.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
            && properties.TryGetProperty("material", out var material) && material.ValueKind == JsonValueKind.Object)
        {
            Add(material, outdoor, counts, depth + 1);
        }

        // Items set on top of or hung from this one.
        foreach (var field in entry.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Array && field.Name.Contains("attach", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var child in field.Value.EnumerateArray())
                {
                    Add(child, outdoor, counts, depth + 1);
                }
            }
        }
    }

    private static uint ItemIdOf(JsonElement entry)
    {
        foreach (var field in entry.EnumerateObject())
        {
            if (field.NameEquals("itemId") || field.NameEquals("ItemId") || field.NameEquals("itemID"))
            {
                if (field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetUInt32(out var n))
                {
                    return n;
                }

                if (field.Value.ValueKind == JsonValueKind.String && uint.TryParse(field.Value.GetString(), out var s))
                {
                    return s;
                }
            }
        }

        return 0;
    }
}
