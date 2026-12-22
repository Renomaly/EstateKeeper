namespace EstateKeeper.Core.Storage;

/// <summary>
/// Copies the saved files into a backups folder the first time a different EstateKeeper version opens them, before
/// anything is migrated or saved, so an update (or going back to an older version) can always be undone by hand.
/// </summary>
public static class VersionBackups
{
    /// <summary>The backups folder's name inside the plugin's config folder.</summary>
    public const string FolderName = "backups";

    /// <summary>How many backups of each file are kept.</summary>
    public const int Keep = 10;

    /// <summary>
    /// Copies each existing file in <paramref name="files"/> into <paramref name="folder"/> as
    /// "&lt;name&gt;-&lt;from&gt;-&lt;time&gt;&lt;ext&gt;" when <paramref name="from"/> differs from <paramref name="to"/>, then keeps
    /// only the newest <see cref="Keep"/> backups of each file. Returns the backups made.
    /// </summary>
    /// <param name="folder">The backups folder.</param>
    /// <param name="files">The files to copy.</param>
    /// <param name="from">The version that last saved them, or null when it didn't say (an older version).</param>
    /// <param name="to">This version.</param>
    /// <param name="now">The current time.</param>
    public static IReadOnlyList<string> BeforeVersionChange(string folder, IEnumerable<string> files, string? from, string to, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return [];
        }

        var made = new List<string>();
        var label = Safe(from ?? "older");
        foreach (var file in files)
        {
            if (!File.Exists(file))
            {
                continue;
            }

            Directory.CreateDirectory(folder);
            var name = Path.GetFileNameWithoutExtension(file);
            var extension = Path.GetExtension(file);
            var backup = Path.Combine(folder, $"{name}-{label}-{now.UtcDateTime:yyyyMMddTHHmmssZ}{extension}");
            File.Copy(file, backup, overwrite: true);
            made.Add(backup);
            Prune(folder, name, extension);
        }

        return made;
    }

    /// <summary>Lists the backups of <paramref name="file"/> in <paramref name="folder"/>, newest first.</summary>
    public static IReadOnlyList<string> NewestFirst(string folder, string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        return Directory.Exists(folder) ? NewestFirst(folder, Path.GetFileNameWithoutExtension(file), Path.GetExtension(file)) : [];
    }

    /// <summary>Gets when a backup was made, from its name, or null when the name doesn't say.</summary>
    public static DateTimeOffset? MadeAt(string? backup) =>
        DateTimeOffset.TryParseExact(
            Path.GetFileNameWithoutExtension(backup)?.Split('-')[^1],
            "yyyyMMdd'T'HHmmss'Z'",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal,
            out var made) ? made : null;

    // By the time in the name (a copy keeps the original's modification time, so that can't be used).
    private static List<string> NewestFirst(string folder, string name, string extension) =>
        [.. Directory.GetFiles(folder, $"{name}-*{extension}")
            .OrderByDescending(f => Path.GetFileNameWithoutExtension(f).Split('-')[^1], StringComparer.Ordinal)
            .ThenByDescending(Path.GetFileName, StringComparer.Ordinal)];

    private static void Prune(string folder, string name, string extension)
    {
        foreach (var file in NewestFirst(folder, name, extension).Skip(Keep))
        {
            File.Delete(file);
        }
    }

    private static string Safe(string text) => new([.. text.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_')]);
}
