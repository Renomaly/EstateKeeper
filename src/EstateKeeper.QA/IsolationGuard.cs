namespace EstateKeeper.QA;

/// <summary>Thrown when the QA build cannot prove that it is isolated from the real plugin's data. The plugin then does not load.</summary>
public sealed class QaIsolationException(string message) : Exception(message);

/// <summary>The folders the QA build may use, after <see cref="IsolationGuard.Verify"/> has checked them.</summary>
/// <param name="ConfigFolder">The QA build's own data folder (pluginConfigs/EstateKeeperQA).</param>
/// <param name="SettingsFile">The QA build's own settings file (pluginConfigs/EstateKeeperQA.json).</param>
/// <param name="ProductionFolder">The real plugin's data folder, which the QA build must never touch.</param>
/// <param name="ProductionSettingsFile">The real plugin's settings file, which the QA build must never touch.</param>
public sealed record QaPaths(string ConfigFolder, string SettingsFile, string ProductionFolder, string ProductionSettingsFile)
{
    /// <summary>Gets whether a path is inside the QA build's own data folder or is its own settings file.</summary>
    /// <param name="path">Any path.</param>
    /// <returns>True only for the QA folder, anything inside it, and the QA settings file.</returns>
    public bool IsQaPath(string path)
    {
        var full = IsolationGuard.Normalize(path);
        return IsolationGuard.SamePath(full, SettingsFile) || IsolationGuard.IsSameOrInside(full, ConfigFolder);
    }

    /// <summary>Gets whether a path is the real plugin's data folder, anything inside it, or its settings file.</summary>
    /// <param name="path">Any path.</param>
    /// <returns>True for anything that belongs to the real plugin.</returns>
    public bool IsProductionPath(string path)
    {
        var full = IsolationGuard.Normalize(path);
        return IsolationGuard.SamePath(full, ProductionSettingsFile) || IsolationGuard.IsSameOrInside(full, ProductionFolder);
    }

    /// <summary>Throws unless a path the QA build is about to write is its own.</summary>
    /// <param name="path">The file or folder about to be written.</param>
    /// <exception cref="QaIsolationException">The path is not the QA build's own.</exception>
    public void RequireQaPath(string path)
    {
        if (IsProductionPath(path) || !IsQaPath(path))
        {
            throw new QaIsolationException($"QA build refused to use {path}: it is not inside the QA data folder.");
        }
    }
}

/// <summary>
/// Checks, before anything is read or written, that the QA build's folders cannot be the real plugin's.
/// Fails closed: any doubt throws <see cref="QaIsolationException"/>.
/// </summary>
public static class IsolationGuard
{
    /// <summary>Checks the folders Dalamud gave the QA build.</summary>
    /// <param name="internalName">The internal name Dalamud loaded the plugin under.</param>
    /// <param name="configFolder">What Dalamud returned for the plugin's config folder.</param>
    /// <param name="settingsFile">What Dalamud returned for the plugin's settings file.</param>
    /// <param name="isLink">Whether a path is a symbolic link or junction (injected for tests). Defaults to the file system.</param>
    /// <returns>The checked paths.</returns>
    /// <exception cref="QaIsolationException">Isolation cannot be guaranteed.</exception>
    public static QaPaths Verify(string internalName, string configFolder, string settingsFile, Func<string, bool>? isLink = null)
    {
        isLink ??= IsLink;
        if (!string.Equals(internalName, QaIdentity.InternalName, StringComparison.Ordinal))
        {
            throw new QaIsolationException($"QA build loaded as '{internalName}', not '{QaIdentity.InternalName}'.");
        }

        if (string.IsNullOrWhiteSpace(configFolder) || string.IsNullOrWhiteSpace(settingsFile))
        {
            throw new QaIsolationException("Dalamud gave the QA build no config folder or settings file.");
        }

        var folder = Normalize(configFolder);
        var file = Normalize(settingsFile);
        var root = Path.GetDirectoryName(folder);
        if (root is null || !string.Equals(Path.GetFileName(folder), QaIdentity.InternalName, StringComparison.OrdinalIgnoreCase))
        {
            throw new QaIsolationException($"QA data folder '{folder}' is not named {QaIdentity.InternalName}.");
        }

        if (!SamePath(Path.GetDirectoryName(file) ?? string.Empty, root)
            || !string.Equals(Path.GetFileName(file), QaIdentity.InternalName + ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new QaIsolationException($"QA settings file '{file}' is not {QaIdentity.InternalName}.json beside the data folder.");
        }

        for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent)
        {
            if (string.Equals(dir.Name, QaIdentity.ProductionInternalName, StringComparison.OrdinalIgnoreCase))
            {
                throw new QaIsolationException($"QA data folder '{folder}' is inside a folder named {QaIdentity.ProductionInternalName}.");
            }
        }

        var prodFolder = Path.Combine(root, QaIdentity.ProductionInternalName);
        var prodFile = Path.Combine(root, QaIdentity.ProductionInternalName + ".json");
        if (IsSameOrInside(folder, prodFolder) || IsSameOrInside(prodFolder, folder) || SamePath(file, prodFile))
        {
            throw new QaIsolationException("QA and real EstateKeeper folders overlap.");
        }

        // A link or junction could make the QA folder point into the real one. Refuse rather than resolve it.
        foreach (var path in new[] { folder, file, root })
        {
            if (isLink(path))
            {
                throw new QaIsolationException($"'{path}' is a link or junction; the QA build will not follow it.");
            }
        }

        return new QaPaths(folder, file, prodFolder, prodFile);
    }

    /// <summary>Gets a full path without a trailing separator.</summary>
    /// <param name="path">Any path.</param>
    /// <returns>The normalised path.</returns>
    public static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Gets whether two paths name the same place (case-insensitive, as on Windows).</summary>
    /// <param name="a">One path.</param>
    /// <param name="b">The other.</param>
    /// <returns>True when they are the same.</returns>
    public static bool SamePath(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets whether a path is a folder or inside it.</summary>
    /// <param name="path">The path.</param>
    /// <param name="folder">The folder.</param>
    /// <returns>True when the path is the folder or inside it.</returns>
    public static bool IsSameOrInside(string path, string folder)
    {
        var p = Normalize(path);
        var f = Normalize(folder);
        return SamePath(p, f) || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(f + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLink(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists)
            {
                return false; // Not created yet; Dalamud creates it as a plain folder or file.
            }

            return (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // Can't tell: treat as unsafe.
        }
    }
}
