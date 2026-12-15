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
        JsonObject? current;
        JsonObject? copy;
        try
        {
            current = JsonNode.Parse(settings) as JsonObject;
            copy = JsonNode.Parse(safetyCopy) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (current is null || copy is null || current.ContainsKey(stamp) || !copy.ContainsKey(stamp))
        {
            return null;
        }

        var missing = new JsonObject();
        foreach (var (name, value) in copy)
        {
            if (name.StartsWith('$') || name == stamp || current.ContainsKey(name))
            {
                continue;
            }

            missing[name] = value?.DeepClone();
        }

        return missing.Count == 0 ? null : missing.ToJsonString();
    }
}
