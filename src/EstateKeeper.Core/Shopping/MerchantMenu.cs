namespace EstateKeeper.Core.Shopping;

/// <summary>
/// Picks the line in a merchant's menu that leads to the shop the run wants (general shopping step 2, 2026-12-18).
/// The game's data names each gil shop and the topic menus that open it; the menu shows those names, sometimes with
/// extra text around them, so an exact match wins, then a line that holds the name (or is held by it).
/// </summary>
public static class MerchantMenu
{
    // Lines that close the menu; never picked, even when a label happens to be inside them.
    private static readonly string[] Leave = ["Cancel", "Nothing", "Quit", "Leave", "Exit"];

    /// <summary>Gets the menu line to pick, or -1 when none leads to the shop.</summary>
    /// <param name="entries">The menu's lines, top first, as the game shows them.</param>
    /// <param name="labels">The names that lead to the shop.</param>
    /// <returns>The line's index, or -1.</returns>
    public static int Pick(IReadOnlyList<string> entries, IEnumerable<string> labels)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var wanted = labels.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (wanted.Count == 0)
        {
            return -1;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            if (Usable(entries[i]) && wanted.Any(l => entries[i].Trim().Equals(l, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i].Trim();
            if (Usable(entry) && wanted.Any(l => entry.Contains(l, StringComparison.OrdinalIgnoreCase) || l.Contains(entry, StringComparison.OrdinalIgnoreCase)))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Usable(string entry)
    {
        var text = entry.Trim();
        return text.Length > 1 && !Leave.Any(l => text.Equals(l, StringComparison.OrdinalIgnoreCase));
    }
}
