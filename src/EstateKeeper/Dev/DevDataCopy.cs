// Compiled only into Dev builds (Configuration=Dev), and into the safeguard tests. Dalamud-free so it can be tested.
#if DEV_BUILD
namespace EstateKeeper.Dev;

/// <summary>What a copy did.</summary>
/// <param name="Files">Files copied.</param>
/// <param name="Bytes">Bytes copied.</param>
/// <param name="Backup">Where the Dev build's previous data was moved, or null if it had none.</param>
public sealed record DevDataCopyResult(int Files, long Bytes, string? Backup);

/// <summary>
/// Copies the installed EstateKeeper's settings and data into EstateKeeper Dev's own folders, so a developer build can be
/// tried against real data. The installed plugin's files are only ever opened for reading; every write is checked to be
/// inside EstateKeeper Dev's settings file, data folder or backup folder. Dev's previous data is moved aside first, never
/// deleted.
/// </summary>
public static class DevDataCopy
{
    /// <summary>The published plugin's internal name (the source).</summary>
    public const string SourceName = "EstateKeeper";

    /// <summary>The developer build's internal name (the target).</summary>
    public const string TargetName = "EstateKeeperDev";

    /// <summary>Copies the installed plugin's data into the Dev build's folders.</summary>
    /// <param name="pluginConfigs">Dalamud's pluginConfigs folder.</param>
    /// <param name="now">The time, for the backup folder's name.</param>
    /// <returns>What was copied.</returns>
    public static DevDataCopyResult Run(string pluginConfigs, DateTimeOffset now)
    {
        var root = Full(pluginConfigs);
        var sourceFile = Path.Combine(root, SourceName + ".json");
        var sourceDir = Path.Combine(root, SourceName);
        var targetFile = Path.Combine(root, TargetName + ".json");
        var targetDir = Path.Combine(root, TargetName);
        var backups = Path.Combine(root, TargetName + ".backups");
        foreach (var path in new[] { root, sourceFile, sourceDir, targetFile, targetDir, backups })
        {
            RefuseLink(path);
        }

        if (!File.Exists(sourceFile) && !Directory.Exists(sourceDir))
        {
            throw new InvalidOperationException("The installed EstateKeeper has no data to copy.");
        }

        void Guard(string path)
        {
            var p = Full(path);
            if (!(Same(p, targetFile) || Inside(p, targetDir) || Inside(p, backups)))
            {
                throw new InvalidOperationException($"Refused to write outside EstateKeeper Dev's own folders: {path}");
            }
        }

        string? backup = null;
        if (File.Exists(targetFile) || Directory.Exists(targetDir))
        {
            backup = Path.Combine(backups, now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
            Guard(backup);
            Directory.CreateDirectory(backup);
            if (Directory.Exists(targetDir))
            {
                Directory.Move(targetDir, Path.Combine(backup, TargetName));
            }

            if (File.Exists(targetFile))
            {
                File.Move(targetFile, Path.Combine(backup, TargetName + ".json"));
            }
        }

        var files = 0;
        long bytes = 0;
        void Copy(string from, string to)
        {
            Guard(to);
            using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
            source.CopyTo(target);
            files++;
            bytes += target.Length;
        }

        Guard(targetDir);
        Directory.CreateDirectory(targetDir);
        if (Directory.Exists(sourceDir))
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var dir in Directory.EnumerateDirectories(sourceDir, "*", options))
            {
                var to = Path.Combine(targetDir, Path.GetRelativePath(sourceDir, dir));
                Guard(to);
                Directory.CreateDirectory(to);
            }

            foreach (var file in Directory.EnumerateFiles(sourceDir, "*", options))
            {
                Copy(file, Path.Combine(targetDir, Path.GetRelativePath(sourceDir, file)));
            }
        }

        if (File.Exists(sourceFile))
        {
            Copy(sourceFile, targetFile);
        }

        // Settings are saved with type names that include the assembly name, which differs in the Dev build.
        var settings = new List<string> { targetFile };
        settings.AddRange(Directory.EnumerateFiles(targetDir, "*.json", SearchOption.AllDirectories));
        foreach (var file in settings.Where(File.Exists))
        {
            var text = File.ReadAllText(file);
            if (text.Contains("\"$type\"", StringComparison.Ordinal))
            {
                Guard(file);
                File.WriteAllText(file, RenameAssembly(text));
            }
        }

        return new DevDataCopyResult(files, bytes, backup);
    }

    /// <summary>Points saved type names at the Dev build's assembly instead of the published one.</summary>
    /// <param name="json">Settings JSON.</param>
    /// <returns>The JSON with ", EstateKeeper" type references changed to ", EstateKeeperDev".</returns>
    public static string RenameAssembly(string json) =>
        json.Replace($", {SourceName}\"", $", {TargetName}\"", StringComparison.Ordinal);

    private static void RefuseLink(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (info.Exists && (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null))
        {
            throw new InvalidOperationException($"{path} is a link; refusing to copy.");
        }
    }

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Same(string a, string b) => string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);

    private static bool Inside(string path, string folder) =>
        Same(path, folder) || Full(path).StartsWith(Full(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
#endif
