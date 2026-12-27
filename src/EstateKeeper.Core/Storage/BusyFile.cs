namespace EstateKeeper.Core.Storage;

/// <summary>
/// Tries a file operation again when another program holds the file for a moment, such as a virus scanner, a backup or a
/// cloud sync. Replacing a file that is open elsewhere fails with "access denied" on Windows, as a folder without
/// permission does, so both are tried again.
/// </summary>
public static class BusyFile
{
    /// <summary>How often the operation is tried in all.</summary>
    public const int Attempts = 5;

    /// <summary>The wait between tries. Saves run on the game thread, so all the waits together stay near a tenth of a second.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(25);

    /// <summary>Runs the operation, trying again while the file is busy. The last failure is thrown.</summary>
    /// <param name="operation">What to do.</param>
    /// <param name="wait">How to wait between tries; sleeps when left out.</param>
    /// <param name="attempts">How often to try in all.</param>
    public static void Retry(Action operation, Action<TimeSpan>? wait = null, int attempts = Attempts)
    {
        ArgumentNullException.ThrowIfNull(operation);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception ex) when (attempt < attempts && MayPass(ex))
            {
                (wait ?? Thread.Sleep)(Wait);
            }
        }
    }

    /// <summary>Whether the failure may be gone in a moment: access denied, or a sharing or lock violation. A full disk isn't.</summary>
    public static bool MayPass(Exception ex) => ex is UnauthorizedAccessException
        || (ex is IOException && ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021));
}
