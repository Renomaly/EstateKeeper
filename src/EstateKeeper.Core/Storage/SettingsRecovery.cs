using System.Text.Json;
using System.Text.Json.Nodes;

namespace EstateKeeper.Core.Storage;

/// <summary>
/// Finds the settings an older EstateKeeper dropped from the settings file. Dalamud writes every setting a build knows,
/// nulls included, so a setting missing from the file is one the build that saved it didn't know. Stable 0.1.0.349 and
/// earlier drop those when saving; this build writes a stamped safety copy so they can be put back.
/// </summary>
public static class SettingsRecovery
{
    /// <summary>
    /// Gets a JSON object of the settings in <paramref name="safetyCopy"/> that <paramref name="settings"/> lacks, or
    /// null when nothing needs restoring: the settings file still has the save stamp (this build or a newer one saved it
    /// last), the safety copy has none, or either can't be read.
    /// </summary>
    /// <param name="settings">The settings file's text.</param>
    /// <param name="safetyCopy">The safety copy's text.</param>
    /// <param name="stamp">The name of the setting that stamps each save.</param>
    public static string? MissingSettings(string settings, string safetyCopy, string stamp)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(safetyCopy);
        ArgumentException.ThrowIfNullOrWhiteSpace(stamp);
        // Read with JsonDocument, which accepts a file that names a setting twice (Renomaly's log, 2026-12-16: a
        // settings file held "AlertsReachPlayer" twice and JsonObject threw, so the plugin didn't load). The last
        // value of a repeated name counts, as it does when the settings are loaded.
        var missing = new JsonObject();
        try
        {
            using var current = JsonDocument.Parse(settings);
            using var copy = JsonDocument.Parse(safetyCopy);
            if (current.RootElement.ValueKind != JsonValueKind.Object || copy.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in current.RootElement.EnumerateObject())
            {
                known.Add(property.Name);
            }

            var stamped = false;
            foreach (var property in copy.RootElement.EnumerateObject())
            {
                stamped |= property.Name == stamp;
            }

            if (known.Contains(stamp) || !stamped)
            {
                return null;
            }

            foreach (var property in copy.RootElement.EnumerateObject())
            {
                if (property.Name.StartsWith('$') || property.Name == stamp || known.Contains(property.Name))
                {
                    continue;
                }

                missing[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }

        return missing.Count == 0 ? null : missing.ToJsonString();
    }
}
