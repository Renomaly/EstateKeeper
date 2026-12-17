namespace EstateKeeper.Core.Instances;

/// <summary>
/// Gives a non-published build's windows their own title prefix and their own ImGui window ID. ImGui identifies a window
/// by the text after "###" and keeps every window it has seen for the whole game session, so if the QA or Dev build
/// reused the published build's IDs it would inherit that window's state, and tools that read window titles could see
/// the other build's stale title (found in the first live QA run, 2026-12-18).
/// </summary>
public static class WindowIdentity
{
    /// <summary>Marks a window name. Safe to run every frame: marking an already marked name changes nothing.</summary>
    /// <param name="windowName">The name as the window set it, e.g. "EstateKeeper###EstateKeeperMain".</param>
    /// <param name="titlePrefix">Prefix for the visible title, e.g. "[QA MODE] ".</param>
    /// <param name="idSuffix">Suffix for the ImGui ID, e.g. "-qa".</param>
    /// <returns>The marked name, e.g. "[QA MODE] EstateKeeper###EstateKeeperMain-qa".</returns>
    public static string Mark(string windowName, string titlePrefix, string idSuffix)
    {
        var at = windowName.IndexOf("###", StringComparison.Ordinal);
        var label = at < 0 ? windowName : windowName[..at];

        // Without "###", ImGui uses the whole name as the ID; keep that (unprefixed) as the base so the ID stays stable.
        var id = at < 0 ? windowName : windowName[(at + 3)..];
        if (!label.StartsWith(titlePrefix, StringComparison.Ordinal))
        {
            label = titlePrefix + label;
        }

        if (!id.EndsWith(idSuffix, StringComparison.Ordinal))
        {
            id += idSuffix;
        }

        return label + "###" + id;
    }
}
