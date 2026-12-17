using System.Text.Json.Nodes;

namespace EstateKeeper.Core.Storage;

/// <summary>
/// Copies JSON properties that one build of EstateKeeper doesn't know from one copy of a saved document into another,
/// walking the saved types so a property is only ever filled in where it is missing. List items are matched by their
/// "id" (or "key", else "name" for items such as saved Browse presets that have neither), so an item deleted in the meantime is never brought back and items are never matched by position.
/// </summary>
public static class JsonMerge
{
    /// <summary>
    /// Copies into <paramref name="target"/> every property of <paramref name="source"/> that <paramref name="target"/>
    /// lacks and that <paramref name="unknownTo"/> does not know. Returns the JSON paths filled in.
    /// </summary>
    /// <param name="target">The document to fill in, changed in place.</param>
    /// <param name="source">The document to copy from; not changed.</param>
    /// <param name="type">The saved type both documents hold.</param>
    /// <param name="unknownTo">The build whose missing properties are filled in: only properties it doesn't know are copied.</param>
    /// <param name="skip">Top-level properties never copied.</param>
    public static IReadOnlyList<string> FillMissing(JsonNode target, JsonNode source, Type type, SavedModel unknownTo, params string[] skip)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(unknownTo);
        var filled = new List<string>();
        Walk(target, source, type, unknownTo, "$", filled, skip);
        return filled;
    }

    private static void Walk(JsonNode target, JsonNode source, Type type, SavedModel model, string path, List<string> filled, string[]? skip = null)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (target is JsonObject targetObject && source is JsonObject sourceObject)
        {
            if (SavedModel.IsDictionary(type))
            {
                var valueType = SavedModel.ItemType(type)!;
                foreach (var (key, value) in sourceObject)
                {
                    if (value is not null && targetObject[key] is { } existing)
                    {
                        Walk(existing, value, valueType, model, $"{path}.{key}", filled);
                    }
                }

                return;
            }

            var properties = SavedModel.PropertiesOf(type);
            foreach (var (name, value) in sourceObject)
            {
                if (skip?.Contains(name, StringComparer.Ordinal) == true)
                {
                    continue;
                }

                if (!targetObject.ContainsKey(name))
                {
                    if (!model.Knows(type, name))
                    {
                        targetObject[name] = value?.DeepClone();
                        filled.Add($"{path}.{name}");
                    }

                    continue;
                }

                if (value is not null && targetObject[name] is { } existing && properties.TryGetValue(name, out var propertyType))
                {
                    Walk(existing, value, propertyType, model, $"{path}.{name}", filled);
                }
            }

            return;
        }

        if (target is JsonArray targetArray && source is JsonArray sourceArray && SavedModel.ItemType(type) is { } itemType)
        {
            var byId = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            foreach (var item in sourceArray)
            {
                if (IdOf(item) is { } id)
                {
                    byId.TryAdd(id, item!);
                }
            }

            if (byId.Count == 0)
            {
                return;
            }

            foreach (var item in targetArray)
            {
                if (IdOf(item) is { } id && byId.TryGetValue(id, out var match))
                {
                    Walk(item!, match, itemType, model, $"{path}[{id}]", filled);
                }
            }
        }
    }

    private static string? IdOf(JsonNode? item)
    {
        if (item is not JsonObject o)
        {
            return null;
        }

        if ((o["id"] ?? o["key"]) is JsonValue v && v.TryGetValue<string>(out var id) && id.Length > 0)
        {
            return id;
        }

        // Saved presets are known by name alone (Renomaly's saved search alerts, 2026-12-17, added their bell).
        return o["name"] is JsonValue n && n.TryGetValue<string>(out var name) && name.Length > 0 ? "name:" + name : null;
    }
}
