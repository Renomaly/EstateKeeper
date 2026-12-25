namespace EstateKeeper.Core.Decorating;

/// <summary>A layout file in a folder the player has imported from.</summary>
/// <param name="Path">Where it is.</param>
/// <param name="SavedAt">When it was last saved.</param>
public sealed record SavedLayout(string Path, DateTimeOffset SavedAt)
{
    /// <summary>Gets its name, without the folder and the ending.</summary>
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>What a click on a saved layout does.</summary>
public enum SavedLayoutUse
{
    /// <summary>No project has it: it becomes one.</summary>
    Import,

    /// <summary>It was saved again after the project read it: the project can take over what changed.</summary>
    Update,

    /// <summary>The project has it as it is: that opens.</summary>
    Open,
}

/// <summary>A saved layout as the import list shows it.</summary>
/// <param name="Layout">The file.</param>
/// <param name="Use">What a click does.</param>
/// <param name="Project">The project that has it, or null.</param>
public sealed record SavedLayoutRow(SavedLayout Layout, SavedLayoutUse Use, DecorProject? Project);

/// <summary>
/// The player's newest Re:MakePlace files, for importing one without looking for it (Renomaly, 2026-12-24: "Add all 6 of
/// these shortcuts"). Re:MakePlace saves next to itself, wherever that was installed, so only the folders of earlier
/// imports are known.
/// </summary>
public static class SavedLayouts
{
    /// <summary>How many the list shows.</summary>
    public const int Most = 5;

    /// <summary>How much of a file's start tells a layout from another kind of file.</summary>
    public const int StartLength = 4096;

    // A layout starts with one of these. Its furnishings follow later than that.
    private static readonly string[] Marks = ["\"houseSize\"", "\"interiorFixture\"", "\"interiorFurniture\"", "\"exteriorFurniture\"", "\"lightLevel\"", "\"interiorScale\""];

    /// <summary>Gets the folders that layouts were imported from, the ones of the newest projects first.</summary>
    /// <param name="projects">Every project.</param>
    /// <returns>The folders, each once.</returns>
    public static IReadOnlyList<string> Folders(IEnumerable<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        return [.. projects
            .Where(p => p.FilePath is { Length: > 0 })
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => Path.GetDirectoryName(p.FilePath))
            .OfType<string>()
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Gets whether a file that starts like this is a layout.</summary>
    /// <param name="start">The file's first <see cref="StartLength"/> characters.</param>
    /// <returns>True when it is.</returns>
    public static bool IsLayout(string start)
    {
        ArgumentNullException.ThrowIfNull(start);
        return Marks.Any(m => start.Contains(m, StringComparison.Ordinal));
    }

    /// <summary>Gets the rows of the import list: the newest layouts, each with what a click on it does.</summary>
    /// <param name="layouts">The layouts found.</param>
    /// <param name="projects">Every project.</param>
    /// <returns>At most <see cref="Most"/> rows, the newest first.</returns>
    public static IReadOnlyList<SavedLayoutRow> Rows(IEnumerable<SavedLayout> layouts, IReadOnlyCollection<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(layouts);
        ArgumentNullException.ThrowIfNull(projects);
        return [.. layouts.OrderByDescending(l => l.SavedAt).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Take(Most).Select(RowOf)];

        SavedLayoutRow RowOf(SavedLayout layout)
        {
            // An interior and an exterior can come from the same file. The one that's behind is the one to bring up to date.
            var users = projects.Where(p => string.Equals(p.FilePath, layout.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            var behind = users.Find(p => layout.SavedAt > (p.LayoutSavedAt ?? p.CreatedAt));
            return behind is not null ? new(layout, SavedLayoutUse.Update, behind)
                : users.Count > 0 ? new(layout, SavedLayoutUse.Open, users[0])
                : new(layout, SavedLayoutUse.Import, null);
        }
    }
}
