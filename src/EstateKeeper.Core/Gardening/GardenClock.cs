using System.Globalization;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// Says when something happens in a garden. A crop's time is the full hour after the game is sure to show it as ripe
/// (<see cref="Bed.RipeBy"/>), so that nobody comes too early. When the game is sure to show a crop wilting is told to the minute
/// today, and as the full hour before it on other days.
/// </summary>
/// <param name="now">The time now.</param>
/// <param name="zone">The player's time zone.</param>
public sealed class GardenClock(DateTimeOffset now, TimeZoneInfo zone)
{
    // From this hour on, today is tonight.
    private const int Evening = 17;

    /// <summary>Gets the time now.</summary>
    public DateTimeOffset Now => now;

    /// <summary>Gets "today" or "tonight".</summary>
    public string Today => Local(now).Hour >= Evening ? "tonight" : "today";

    /// <summary>Gets how many days from today a moment is, in the player's time zone.</summary>
    public int Days(DateTimeOffset at) => (Local(at).Date - Local(now).Date).Days;

    /// <summary>Gets when a crop is ready: the full hour after it.</summary>
    public DateTimeOffset Ripe(DateTimeOffset at) => Hour(at) is var hour && hour == at ? at : hour.AddHours(1);

    /// <summary>Gets when something has to be done by: to the minute today, and the full hour before it on other days.</summary>
    public DateTimeOffset Due(DateTimeOffset at) => Days(at) <= 0 ? at : Hour(at);

    /// <summary>Says a time after a verb: "at 8:10 PM", "tomorrow, 9 AM" or "Wed 30 Dec, 1 PM".</summary>
    public string When(DateTimeOffset at) => Days(at) switch
    {
        <= 0 => $"at {Time(at)}",
        1 => $"tomorrow, {Time(at)}",
        _ => $"{Date(at)}, {Time(at)}",
    };

    /// <summary>Says a time that isn't sure to the hour: "about 8 PM", "about tomorrow, 9 AM" or "about Sat 2 Jan, 1 PM".</summary>
    public string About(DateTimeOffset at) => $"about {(Days(at) <= 0 ? Time(at) : When(at))}";

    /// <summary>
    /// Says when a crop wilts, after that verb: "by 8:10 PM" today, as the game can show it up to an hour sooner. Other days have the
    /// full hour, "tomorrow, 9 AM", which is never before the crop's own time.
    /// </summary>
    public string Wilts(DateTimeOffset at) => Days(at) <= 0 ? By(at) : When(Due(at));

    /// <summary>Says a time as a limit: "by 8 PM", "by tomorrow, 9 AM" or "by Wed 30 Dec".</summary>
    public string By(DateTimeOffset at) => Days(at) switch
    {
        <= 0 => $"by {Time(at)}",
        1 => $"by tomorrow, {Time(at)}",
        _ => $"by {Date(at)}",
    };

    /// <summary>Says a time as people speak: "tonight at 8 PM", "tomorrow at 9 AM", "on Wednesday at 1 PM", or "on Sat 9 Jan" from a week on.</summary>
    public string Spoken(DateTimeOffset at) => Days(at) switch
    {
        1 when Midnight(at) => "tonight at midnight",
        <= 0 => $"{(Local(at).Hour >= Evening ? "tonight" : "today")} at {Time(at)}",
        1 => $"tomorrow at {Time(at)}",
        < 7 => $"on {Weekday(at)} at {Time(at)}",
        _ => $"on {Date(at)}",
    };

    /// <summary>Says a limit as people speak: "by 8 PM tonight", "by tomorrow at 9 AM", "by Wednesday at 1 PM", or "by Sat 9 Jan" from a week on.</summary>
    public string SpokenBy(DateTimeOffset at) => Days(at) switch
    {
        1 when Midnight(at) => "by midnight tonight",
        > 1 and < 7 when Midnight(at) => $"by the end of {Weekday(at.AddHours(-1))}",
        <= 0 => $"by {Time(at)} {(Local(at).Hour >= Evening ? "tonight" : "today")}",
        1 => $"by tomorrow at {Time(at)}",
        < 7 => $"by {Weekday(at)} at {Time(at)}",
        _ => $"by {Date(at)}",
    };

    // The first moment of a day, which people count to the evening before it.
    private bool Midnight(DateTimeOffset at) => Local(at).TimeOfDay < TimeSpan.FromMinutes(1);

    /// <summary>Says a time where there's little room: "8:10 PM", "Tue, 9 AM", or "2 Jan" from a week on.</summary>
    /// <param name="at">The time.</param>
    /// <param name="comma">Whether there's room for the comma.</param>
    public string Brief(DateTimeOffset at, bool comma = true) => Days(at) switch
    {
        <= 0 => Time(at),
        < 7 => $"{Local(at).ToString("ddd", CultureInfo.InvariantCulture)}{(comma ? "," : string.Empty)} {Time(at)}",
        _ => Local(at).ToString("d MMM", CultureInfo.InvariantCulture),
    };

    /// <summary>Says a time as short as it can be: "8 PM" today, "Tue", or "2 Jan" from a week on.</summary>
    public string Shortest(DateTimeOffset at) => Days(at) switch
    {
        <= 0 => Time(at),
        < 7 => Local(at).ToString("ddd", CultureInfo.InvariantCulture),
        _ => Local(at).ToString("d MMM", CultureInfo.InvariantCulture),
    };

    /// <summary>Says a limit as short as it can be. The first moment of a day belongs to the evening before it: "Midnight" today, or "Mon".</summary>
    public string ShortestBy(DateTimeOffset at) => !Midnight(at) || Days(at) <= 0 ? Shortest(at) : Days(at) == 1 ? "Midnight" : Shortest(at.AddHours(-1));

    /// <summary>Gets the name of a day, such as "Monday".</summary>
    /// <param name="at">The time.</param>
    public string Weekday(DateTimeOffset at) => Local(at).ToString("dddd", CultureInfo.InvariantCulture);

    /// <summary>Says a day without its name, such as "30 Dec".</summary>
    public string ShortDate(DateTimeOffset at) => Local(at).ToString("d MMM", CultureInfo.InvariantCulture);

    /// <summary>Says a time that has passed: "today, 8:10 PM", "yesterday, 8:10 PM" or "Sun 20 Dec, 8:10 PM".</summary>
    public string Past(DateTimeOffset at) => Days(at) switch
    {
        >= 0 => $"today, {Time(at)}",
        -1 => $"yesterday, {Time(at)}",
        _ => $"{Date(at)}, {Time(at)}",
    };

    /// <summary>Says a day, such as "Wed 30 Dec".</summary>
    public string Date(DateTimeOffset at) => Local(at).ToString("ddd d MMM", CultureInfo.InvariantCulture);

    /// <summary>Gets when a day starts.</summary>
    /// <param name="day">How many days from today it is.</param>
    public DateTimeOffset Start(int day)
    {
        var date = Local(now).Date.AddDays(day);
        return new(date, zone.GetUtcOffset(date));
    }

    /// <summary>Says a day on its tile: "Today" or "Tonight", "Tue 29", or "Fri 1 Jan" when another month begins.</summary>
    /// <param name="day">How many days from today it is.</param>
    public string Day(int day)
    {
        var date = Local(now).Date.AddDays(day);
        return day == 0 ? $"{char.ToUpperInvariant(Today[0])}{Today[1..]}" : date.ToString(date.Day == 1 ? "ddd d MMM" : "ddd d", CultureInfo.InvariantCulture);
    }

    /// <summary>Says another day over a calendar, such as "Sat 13", and "Sat 6 Feb" when its month hasn't been said yet.</summary>
    /// <param name="day">How many days from today it is.</param>
    /// <param name="said">The month of the day before it there, or 0.</param>
    public string DayOver(int day, int said) => Local(now).Date.AddDays(day) is var date && date.Month != said ? date.ToString("ddd d MMM", CultureInfo.InvariantCulture) : date.ToString("ddd d", CultureInfo.InvariantCulture);

    /// <summary>Gets the month of a day.</summary>
    /// <param name="day">How many days from today it is.</param>
    public int Month(int day) => Local(now).Date.AddDays(day).Month;

    /// <summary>Says the month of a moment, such as "December".</summary>
    public string MonthName(DateTimeOffset at) => Local(at).ToString("MMMM", CultureInfo.InvariantCulture);

    /// <summary>Gets how many weeks from this one a moment is. A week begins on Sunday.</summary>
    public int Week(DateTimeOffset at) => (int)Math.Floor((Days(at) + (int)Local(now).DayOfWeek) / 7.0);

    /// <summary>Says on which day a week begins, such as "25", or "1 Nov" when it's the first one in its month.</summary>
    /// <param name="week">How many weeks from this one it is.</param>
    /// <param name="named">Whether its month is said anyhow.</param>
    public string WeekFrom(int week, bool named = false)
    {
        var day = Local(now).Date.AddDays((7 * week) - (int)Local(now).DayOfWeek);
        return day.ToString(named || day.Day <= 7 ? "d MMM" : "%d", CultureInfo.InvariantCulture);
    }

    /// <summary>Says a day in full, such as "Friday 1 January".</summary>
    /// <param name="day">How many days from today it is.</param>
    public string FullDay(int day) => Local(now).Date.AddDays(day).ToString("dddd d MMMM", CultureInfo.InvariantCulture);

    /// <summary>Says from which day to which something lasts, such as "Sat 2 to Thu 7 Jan" or "Wed 30 Dec to Mon 4 Jan".</summary>
    public string Dates(DateTimeOffset from, DateTimeOffset to)
    {
        var (first, last) = (Local(from), Local(to));
        return first.Date == last.Date ? Date(from)
            : $"{first.ToString((first.Year, first.Month) == (last.Year, last.Month) ? "ddd d" : "ddd d MMM", CultureInfo.InvariantCulture)} to {Date(to)}";
    }

    /// <summary>Says a likely time, such as "13 to 24 Feb" or "28 Mar to 12 Apr", and a single day in full: "Tue 12 Jan".</summary>
    /// <param name="early">The first day.</param>
    /// <param name="late">The last day.</param>
    public string Between(DateTimeOffset early, DateTimeOffset late)
    {
        var (first, last) = (Local(early), Local(late));
        return first.Date == last.Date ? Date(early)
            : $"{first.ToString((first.Year, first.Month) == (last.Year, last.Month) ? "%d" : "d MMM", CultureInfo.InvariantCulture)} to {last.ToString("d MMM", CultureInfo.InvariantCulture)}";
    }

    /// <summary>Says a time of the day, such as "8:10 PM" or "9 AM".</summary>
    public string Time(DateTimeOffset at)
    {
        var local = Local(at);
        return local.ToString(local.Minute == 0 ? "h tt" : "h:mm tt", CultureInfo.InvariantCulture);
    }

    private DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, zone);

    // The full hour where the player is: some time zones are half an hour off.
    private DateTimeOffset Hour(DateTimeOffset at)
    {
        var local = Local(at);
        return local.AddTicks(-(local.TimeOfDay.Ticks % TimeSpan.TicksPerHour));
    }
}
