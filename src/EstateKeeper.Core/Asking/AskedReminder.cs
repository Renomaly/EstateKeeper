using System.Text.RegularExpressions;

namespace EstateKeeper.Core.Asking;

/// <summary>Something the player asked Caretaker to remind them of, once.</summary>
public sealed class AskedReminder
{
    /// <summary>Gets or sets its id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets what it's about, such as "Collect my refund". Empty when the player only wanted a nudge.</summary>
    public string Words { get; set; } = string.Empty;

    /// <summary>Gets or sets when it's due. For crops that's when they should be ready, and they can be earlier.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the crop that has to be ready, or null when only the time counts.</summary>
    public int? Crop { get; set; }

    /// <summary>Gets or sets the home where it grows, or null.</summary>
    public Guid? Home { get; set; }

    /// <summary>Gets or sets how many of the crops were ready already when it was last looked at. One more, and it's due.</summary>
    public int Before { get; set; }

    /// <summary>Finds the reminders that some words are about: those that have every one of them, or all of them without any words.</summary>
    /// <param name="kept">The reminders.</param>
    /// <param name="about">The words, such as "the raid".</param>
    /// <returns>Those, the soonest first.</returns>
    public static IReadOnlyList<AskedReminder> About(IEnumerable<AskedReminder> kept, string about)
    {
        var words = Words(about).Where(w => w is not ("the" or "a" or "an" or "my" or "to" or "about" or "for" or "please")).ToList();
        return [.. kept.Where(r => Words(r.Words).ToHashSet() is var has && words.TrueForAll(has.Contains)).OrderBy(r => r.At)];

        static string[] Words(string text) => Regex.Split(text.ToLowerInvariant(), @"[^\p{L}\p{Nd}']+").Where(w => w.Length > 0).ToArray();
    }

    /// <summary>Whether the time of one of the reminders has come. Those about crops aren't due by the clock alone.</summary>
    /// <param name="kept">The reminders, or null for none.</param>
    /// <param name="now">The time.</param>
    public static bool TimeIsUp(List<AskedReminder>? kept, DateTimeOffset now)
    {
        // This is asked all the time, so it makes nothing anew.
        for (var i = 0; i < (kept?.Count ?? 0); i++)
        {
            if (kept![i] is { Crop: null } reminder && reminder.StateAt(now) == AskedState.Due)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Says what becomes of a reminder about a time.</summary>
    /// <param name="now">The time.</param>
    public AskedState StateAt(DateTimeOffset now) => now >= At ? AskedState.Due : AskedState.Waiting;

    /// <summary>Says what becomes of a reminder about crops, and remembers how many of them are ready.</summary>
    /// <param name="growing">How many of the crops are in that home's beds, ready ones included.</param>
    /// <param name="ready">How many of those are ready.</param>
    public AskedState StateOf(int growing, int ready)
    {
        if (ready > Before)
        {
            return AskedState.Due;
        }

        // Some of the ready ones were harvested, so the next one counts again.
        Before = ready;

        // Without any left that grow, there's nothing to wait for.
        return growing > ready ? AskedState.Waiting : AskedState.Over;
    }
}

/// <summary>What becomes of a reminder.</summary>
public enum AskedState
{
    /// <summary>Its time hasn't come.</summary>
    Waiting,

    /// <summary>The player is told now.</summary>
    Due,

    /// <summary>It's about something that isn't there any more.</summary>
    Over,
}
