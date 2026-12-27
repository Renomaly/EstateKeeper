namespace EstateKeeper.Core.Storage;

/// <summary>A file EstateKeeper saves.</summary>
public enum SavedFile
{
    /// <summary>The main data: lottery entries, estates and visits, housing goals, characters and settings kept with them.</summary>
    Main,

    /// <summary>The lottery history that predictions learn from.</summary>
    History,
}

/// <summary>Something the player should be told about saving.</summary>
/// <param name="Title">The pop-up title.</param>
/// <param name="Body">The pop-up text.</param>
/// <param name="IsError">True for a failure, false when saving works again.</param>
/// <param name="Solved">True when it ends a failure the player was told about.</param>
/// <param name="Short">What fits on the one line a small notification has, or null to show the start of the text there.</param>
public sealed record SaveNotice(string Title, string Body, bool IsError, bool Solved = false, string? Short = null);

/// <summary>What a failed save means for the player.</summary>
public enum SaveFailure
{
    /// <summary>It may pass in a moment, so the player isn't told yet.</summary>
    Quiet,

    /// <summary>The player is told now.</summary>
    Announced,

    /// <summary>The player already knows.</summary>
    Ongoing,
}

/// <summary>
/// Keeps track of failed saves so the player is told, instead of finding out later that changes were lost. A failure that
/// is gone at the next try stays quiet: another program can hold the file for a moment (seen in game, 2026-12-26). One
/// that still fails after <see cref="QuietFor"/> is announced, repeated every <see cref="RemindEvery"/> while it lasts,
/// and a working save afterwards is announced too. Saves can fail on a background thread, so everything here is locked.
/// </summary>
public sealed class SaveHealth
{
    /// <summary>How often to remind the player while saving still fails.</summary>
    public static readonly TimeSpan RemindEvery = TimeSpan.FromMinutes(30);

    /// <summary>How long saving has to keep failing before the player is told, at the first failed try after that.</summary>
    public static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(5);

    /// <summary>How often to try saving the main data again before the player is told.</summary>
    public static readonly TimeSpan FirstRetryEvery = TimeSpan.FromSeconds(2);

    /// <summary>How often to try saving the main data again once the player has been told.</summary>
    public static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(10);

    private readonly object gate = new();
    private readonly Dictionary<SavedFile, Failure> failures = [];
    private readonly Queue<SaveNotice> pending = new();
    private DateTimeOffset lastReminder;
    private DateTimeOffset lastRetry;

    /// <summary>Gets a value indicating whether the player has been told that a file is failing to save.</summary>
    public bool HasProblem
    {
        get
        {
            lock (gate)
            {
                return failures.Values.Any(f => f.Announced);
            }
        }
    }

    /// <summary>Gets the failing files the player has been told about, with when they first failed and why.</summary>
    public IReadOnlyList<(SavedFile File, DateTimeOffset Since, string Reason)> Problems
    {
        get
        {
            lock (gate)
            {
                return failures.Where(f => f.Value.Announced).OrderBy(f => f.Key).Select(f => (f.Key, f.Value.Since, f.Value.Reason)).ToList();
            }
        }
    }

    /// <summary>Gets a value indicating whether the last try to save this file failed, told to the player or not.</summary>
    public bool IsFailing(SavedFile file)
    {
        lock (gate)
        {
            return failures.ContainsKey(file);
        }
    }

    /// <summary>Gets what the player loses if the game closes while saving fails.</summary>
    public static string WhatsAtRisk(SavedFile file) => file switch
    {
        SavedFile.Main => "lottery entries, estate visits, housing goals and other changes",
        _ => "entry counts collected for predictions",
    };

    /// <summary>Gets the player's name for a file.</summary>
    public static string NameOf(SavedFile file) => file == SavedFile.Main ? "your EstateKeeper data" : "the lottery history";

    /// <summary>Turns a save exception into a plain reason.</summary>
    public static string ReasonFor(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "another program may be using the file, or Windows didn't allow EstateKeeper to write to its settings folder",
        IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) => "the disk is full",
        IOException => "the file may be open in another program, or the disk is busy or full",
        _ => "something unexpected went wrong (details are in the Dalamud log)",
    };

    /// <summary>Records a failed save, and says whether the player hears about it.</summary>
    public SaveFailure Failed(SavedFile file, string reason, DateTimeOffset now)
    {
        lock (gate)
        {
            if (!failures.TryGetValue(file, out var failure))
            {
                failures[file] = failure = new Failure { Since = now };
                if (file == SavedFile.Main)
                {
                    lastRetry = now;
                }
            }

            failure.Reason = reason;
            if (failure.Announced)
            {
                return SaveFailure.Ongoing;
            }

            if (now - failure.Since < QuietFor)
            {
                return SaveFailure.Quiet;
            }

            failure.Announced = true;
            lastReminder = now;
            pending.Enqueue(new SaveNotice(
                "EstateKeeper couldn't save",
                $"Saving {NameOf(file)} failed: {reason}. Your {WhatsAtRisk(file)} since then may be lost if the game closes. EstateKeeper keeps trying.",
                true));
            return SaveFailure.Announced;
        }
    }

    /// <summary>Records a successful save.</summary>
    public void Succeeded(SavedFile file)
    {
        lock (gate)
        {
            if (failures.Remove(file, out var failure) && failure.Announced)
            {
                pending.Enqueue(new SaveNotice("EstateKeeper is saving again", $"Nothing was lost. {Capitalise(NameOf(file))} saved successfully.", false, Solved: true, Short: "Nothing was lost."));
            }
        }
    }

    /// <summary>Queues a one-off message for the player, such as saved data that couldn't be read at load.</summary>
    public void Tell(SaveNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        lock (gate)
        {
            pending.Enqueue(notice);
        }
    }

    /// <summary>Takes the next thing to tell the player, adding a reminder while saving keeps failing.</summary>
    public SaveNotice? Next(DateTimeOffset now)
    {
        lock (gate)
        {
            if (pending.Count > 0)
            {
                return pending.Dequeue();
            }

            if (failures.Count > 0 && now - lastReminder >= RemindEvery && failures.Values.Any(f => f.Announced))
            {
                lastReminder = now;
                var first = failures.Where(f => f.Value.Announced).OrderBy(f => f.Value.Since).First();
                return new SaveNotice(
                    "EstateKeeper still can't save",
                    $"Saving {NameOf(first.Key)} has failed since {(int)(now - first.Value.Since).TotalMinutes} minutes ago: {first.Value.Reason}. Open EstateKeeper to try again.",
                    true);
            }

            return null;
        }
    }

    /// <summary>Gets a value indicating whether the main data should be tried again now (and notes the attempt).</summary>
    public bool RetryDue(DateTimeOffset now)
    {
        lock (gate)
        {
            if (!failures.TryGetValue(SavedFile.Main, out var failure) || now - lastRetry < (failure.Announced ? RetryEvery : FirstRetryEvery))
            {
                return false;
            }

            lastRetry = now;
            return true;
        }
    }

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private sealed class Failure
    {
        public DateTimeOffset Since { get; set; }

        public string Reason { get; set; } = string.Empty;

        public bool Announced { get; set; }
    }
}
