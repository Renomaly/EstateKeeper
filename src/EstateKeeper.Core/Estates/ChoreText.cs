using System.Globalization;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Estates;

/// <summary>How a chore stands.</summary>
public enum ChoreState
{
    /// <summary>It's to be done now.</summary>
    Due,

    /// <summary>It was done a short while ago, so it shows with its tick.</summary>
    Done,

    /// <summary>Its next time is still ahead.</summary>
    Waiting,
}

/// <summary>What a chore's round is counted in.</summary>
public enum ChoreUnit
{
    /// <summary>Hours.</summary>
    Hours,

    /// <summary>Days.</summary>
    Days,

    /// <summary>Weeks.</summary>
    Weeks,

    /// <summary>Months of 30 days.</summary>
    Months,
}

/// <summary>How often a chore comes round and when it's due, in the words of the approved Upkeep page (2026-12-23).</summary>
public static class ChoreText
{
    private static readonly (ChoreUnit Unit, int Hours, string Name)[] Units =
    [
        (ChoreUnit.Months, 24 * 30, "month"),
        (ChoreUnit.Weeks, 24 * 7, "week"),
        (ChoreUnit.Days, 24, "day"),
        (ChoreUnit.Hours, 1, "hour"),
    ];

    /// <summary>Gets what a chore's state means for the player.</summary>
    public static Tone ToneOf(ChoreState state) => state switch
    {
        ChoreState.Due => Tone.Attention,
        ChoreState.Done => Tone.Good,
        _ => Tone.Plain,
    };

    /// <summary>Gets a chore's round from a number of units.</summary>
    public static TimeSpan Round(int number, ChoreUnit unit) => TimeSpan.FromHours(number * Array.Find(Units, u => u.Unit == unit).Hours);

    /// <summary>Gets a round as a number of the largest unit that divides it.</summary>
    public static (int Number, ChoreUnit Unit) Split(TimeSpan every)
    {
        var hours = Math.Max(1, (int)Math.Round(every.TotalHours));
        var unit = Array.Find(Units, u => hours % u.Hours == 0);
        return (hours / unit.Hours, unit.Unit);
    }

    /// <summary>Says how often a chore comes round, such as "every day" or "every 3 days".</summary>
    public static string Every(TimeSpan every)
    {
        var (number, unit) = Split(every);
        var name = Array.Find(Units, u => u.Unit == unit).Name;
        return number == 1 ? $"every {name}" : $"every {number} {name}s";
    }

    /// <summary>
    /// Says when a chore is due, or when it was done. It says that it was done for a third of its round, and after that when
    /// it comes round again. Its box stays ticked until then.
    /// </summary>
    /// <param name="chore">The chore.</param>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    /// <returns>How it stands, and the words, such as "due tomorrow" or "done Sunday".</returns>
    public static (ChoreState State, string Words) When(Chore chore, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(chore);
        ArgumentNullException.ThrowIfNull(zone);
        if (chore.LastDoneAt is not { } done)
        {
            return (ChoreState.Due, "not done yet");
        }

        var hourly = chore.Every < TimeSpan.FromDays(1);
        var due = done + chore.Every;
        if (due <= now)
        {
            return (ChoreState.Due, hourly ? "due now" : Day(due, now, zone) is "today" ? "due today" : $"due since {Day(due, now, zone)}");
        }

        if (now - done < chore.Every / 3)
        {
            return (ChoreState.Done, $"done {Day(done, now, zone)}");
        }

        var day = Day(due, now, zone);
        return (ChoreState.Waiting, hourly || day == "today" ? $"due in {Left(due - now)}" : $"due {day}");
    }

    /// <summary>
    /// Gets the small line under a chore's name: how it's ticked, and what EstateKeeper saw. Every chore has one, so that all
    /// of them read the same way (Renomaly, 2026-12-27: "users shouldn't have to think about whether a chore is automated").
    /// </summary>
    /// <param name="chore">The chore.</param>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    /// <returns>The words, and whether they ask the player to tick it.</returns>
    public static (string Words, bool Asks) About(Chore chore, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(chore);
        ArgumentNullException.ThrowIfNull(zone);
        if (ChoreTicks.LooksDone(chore, now) is { } seen)
        {
            return ($"{Did(seen.Work)} {Moment(seen.At)}. Was that it?", true);
        }

        var every = Every(chore.Every);
        if (ChoreTicks.WorkOf(chore) == Housework.None)
        {
            return (char.ToUpperInvariant(every[0]) + every[1..], false);
        }

        return (!chore.IsDue(now) && chore.LastDoneAt is { } done ? $"Automatic, done {Moment(done)}" : $"Automatic, {every}", false);

        string Moment(DateTimeOffset at)
        {
            var time = TimeZoneInfo.ConvertTime(at, zone).ToString("h:mm tt", CultureInfo.InvariantCulture);
            return Day(at, now, zone) is var day && day == "today" ? $"at {time}" : $"{day} at {time}";
        }
    }

    /// <summary>The same for a chore the game counts by the day: "1 of 3 done", and which roulettes are left.</summary>
    public static (ChoreState State, string Words, string About) Counted((int Done, int Of, IReadOnlyList<string> Left) progress, DateTimeOffset now, TimeZoneInfo zone)
    {
        var (done, of, left) = progress;
        var reset = TimeZoneInfo.ConvertTime(GameDay.After(now), zone).ToString("h:mm tt", CultureInfo.InvariantCulture);
        return done >= of ? (ChoreState.Done, "done today", $"Automatic, starts over at {reset}")
            : (ChoreState.Due, $"{done} of {of} done", left.Count == 0 ? $"Automatic, until {reset}" : $"Automatic, {And(left)} left");
    }

    private static string And(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        > 3 => $"{names[0]}, {names[1]} and {names.Count - 2} more",
        _ => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
    };

    private static string Did(Housework work) => work switch
    {
        Housework.Garden => "You tended a crop",
        Housework.Chocobo => "You looked after a chocobo",
        Housework.Stable => "You cleaned the stable",
        Housework.Mail => "You opened your mail",
        Housework.Retainers => "You opened your retainers",
        _ => "You were here",
    };

    private static string Left(TimeSpan left)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
        var hours = (int)Math.Round(left.TotalHours);
        return minutes < 60 ? minutes == 1 ? "a minute" : $"{minutes} minutes" : hours <= 1 ? "an hour" : $"{hours} hours";
    }

    // "today", "yesterday", "tomorrow", a day of the same week such as "Sunday", or "14 Jan".
    private static string Day(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        var day = TimeZoneInfo.ConvertTime(at, zone).Date;
        return (day - TimeZoneInfo.ConvertTime(now, zone).Date).Days switch
        {
            0 => "today",
            1 => "tomorrow",
            -1 => "yesterday",
            > -7 and < 7 => day.ToString("dddd", CultureInfo.InvariantCulture),
            _ => day.ToString("d MMM", CultureInfo.InvariantCulture),
        };
    }
}
