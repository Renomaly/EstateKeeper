using System.Text.Json;

namespace EstateKeeper.Core.Decorating;

/// <summary>One furnishing a layout uses, with how many.</summary>
/// <param name="ItemId">The game item id, or 0 when the file only names it.</param>
/// <param name="Name">The name in the file.</param>
/// <param name="Outdoor">Whether it goes in the yard.</param>
/// <param name="Count">How many the layout uses.</param>
public sealed record LayoutItem(uint ItemId, string Name, bool Outdoor, int Count);

/// <summary>
/// Reads a Re:MakePlace layout file (JSON) into a shopping list. Furniture lists (indoor and outdoor) and
/// items attached to other furniture are counted; fixtures (walls, floors, lighting) are left out unless asked.
/// Unknown or missing fields are skipped rather than failing, since the format grows between versions.
/// </summary>
public static class ReMakePlaceLayout
{
    /// <summary>Parses a layout.</summary>
    /// <param name="json">The file's text.</param>
    /// <param name="includeFixtures">Whether to count fixtures too.</param>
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
            var foundList = false;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var name = property.Name;
                var isFurniture = name.Contains("Furniture", StringComparison.OrdinalIgnoreCase);
                var isFixture = name.Contains("Fixture", StringComparison.OrdinalIgnoreCase);
                if (property.Value.ValueKind != JsonValueKind.Array || (!isFurniture && !(includeFixtures && isFixture)))
                {
                    continue;
                }

                foundList |= isFurniture;
                var outdoor = name.StartsWith("exterior", StringComparison.OrdinalIgnoreCase) || name.StartsWith("outdoor", StringComparison.OrdinalIgnoreCase);
                foreach (var entry in property.Value.EnumerateArray())
                {
                    Add(entry, outdoor, counts, depth: 0);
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
                .Select(kv => new LayoutItem(kv.Key.Id, kv.Key.Name, kv.Key.Outdoor, kv.Value))
                .OrderByDescending(i => i.Count)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    private static void Add(JsonElement entry, bool outdoor, Dictionary<(uint, string, bool), int> counts, int depth)
    {
        if (entry.ValueKind != JsonValueKind.Object || depth > 8)
        {
            return;
        }

        uint id = 0;
        var name = string.Empty;
        foreach (var field in entry.EnumerateObject())
        {
            if (field.NameEquals("itemId") || field.NameEquals("ItemId") || field.NameEquals("itemID"))
            {
                if (field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetUInt32(out var n))
                {
                    id = n;
                }
                else if (field.Value.ValueKind == JsonValueKind.String && uint.TryParse(field.Value.GetString(), out var s))
                {
                    id = s;
                }
            }
            else if ((field.NameEquals("name") || field.NameEquals("Name")) && field.Value.ValueKind == JsonValueKind.String)
            {
                name = field.Value.GetString()?.Trim() ?? string.Empty;
            }
        }

        if (id != 0 || name.Length > 0)
        {
            var key = (id, name, outdoor);
            counts[key] = counts.GetValueOrDefault(key) + 1;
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
}
