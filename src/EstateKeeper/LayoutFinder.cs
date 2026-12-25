using EstateKeeper.Core.Decorating;

namespace EstateKeeper;

/// <summary>
/// Looks for the player's newest Re:MakePlace files in the folders they have imported from. It reads the disk in the
/// background, and only the start of the newest files.
/// </summary>
internal sealed class LayoutFinder
{
    // A folder with many other files in it, such as Downloads, is looked at no further than this.
    private const int MostRead = 40;

    // How long a list waits for what is found, so it opens at its full size. A drive that is asleep takes longer.
    private const long WaitMs = 250;

    private volatile IReadOnlyList<SavedLayout> found = [];
    private volatile bool looking;
    private long since;

    /// <summary>Gets what was found when it last looked.</summary>
    public IReadOnlyList<SavedLayout> Found => found;

    /// <summary>Gets a value indicating whether what it finds can be expected any moment.</summary>
    public bool Looking => looking && Environment.TickCount64 - since < WaitMs;

    /// <summary>Looks again.</summary>
    /// <param name="projects">Every project.</param>
    public void Look(IEnumerable<DecorProject> projects)
    {
        var folders = SavedLayouts.Folders(projects);
        if (folders.Count == 0)
        {
            found = [];
            return;
        }

        (since, looking) = (Environment.TickCount64, true);
        _ = Task.Run(() =>
        {
            found = Newest(folders);
            looking = false;
        });
    }

    private static List<SavedLayout> Newest(IReadOnlyList<string> folders)
    {
        List<SavedLayout> layouts = [];
        foreach (var file in folders.SelectMany(FilesIn).OrderByDescending(f => f.SavedAt).Take(MostRead))
        {
            if (IsLayout(file.Path))
            {
                layouts.Add(file);
                if (layouts.Count == SavedLayouts.Most)
                {
                    break;
                }
            }
        }

        return layouts;
    }

    private static List<SavedLayout> FilesIn(string folder)
    {
        try
        {
            return [.. new DirectoryInfo(folder).EnumerateFiles("*.json").Select(f => new SavedLayout(f.FullName, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            // Moved, deleted, or on a drive that isn't there now.
            return [];
        }
    }

    private static bool IsLayout(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            var start = new char[SavedLayouts.StartLength];
            return SavedLayouts.IsLayout(new string(start, 0, reader.ReadBlock(start)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
