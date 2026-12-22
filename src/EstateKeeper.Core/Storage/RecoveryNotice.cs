namespace EstateKeeper.Core.Storage;

/// <summary>Tells the player when their data had to be loaded from a copy, or couldn't be loaded at all.</summary>
public static class RecoveryNotice
{
    /// <summary>Gets what to tell the player about a load of the main data, or null when the file itself loaded normally.</summary>
    /// <remarks>Only file names are used: full paths contain the local user name.</remarks>
    public static SaveNotice? For(JsonFileStore<EstateData>.LoadResult result, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(result);

        // How old a backup is says how much to check again (in-game check of PR 83, 2026-12-22).
        var age = VersionBackups.MadeAt(result.SourcePath) is { } made ? $", made {Lottery.AlertMessages.Ago(now - made)}" : string.Empty;
        var damaged = result.RecoveredFrom is { } aside
            ? $"The damaged file is kept as {Path.GetFileName(aside)} in EstateKeeper's settings folder."
            : null;
        return result.Source switch
        {
            LoadSource.SafetyCopy when result.CouldNotOpen => new(
                "EstateKeeper opened a copy of your data",
                "Another program, such as an antivirus or cloud sync, was holding the saved file, so EstateKeeper loaded the safety copy from your last save. Nothing should be missing.",
                true),
            LoadSource.SafetyCopy => new(
                "EstateKeeper recovered your saved data",
                Join(damaged is null ? "The saved file was missing" : "The saved file was damaged", ", so EstateKeeper loaded the safety copy from your last save. Nothing should be missing.", damaged),
                true),
            LoadSource.OlderCopy => new(
                "EstateKeeper loaded an older backup",
                Join("The saved file and its safety copy were damaged", $", so EstateKeeper loaded the backup {Path.GetFileName(result.SourcePath)}{age}. Changes made since then are missing, so check your lottery entries and lists.", damaged),
                true),
            LoadSource.New => new(
                "EstateKeeper couldn't read its saved data",
                Join("The saved file was damaged and no copy of it could be read", ", so EstateKeeper started fresh.", damaged),
                true),
            _ => null,
        };
    }

    private static string Join(string what, string then, string? kept) => kept is null ? what + then : $"{what}{then} {kept}";
}
