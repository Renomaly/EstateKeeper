using System.Globalization;
using System.Text.RegularExpressions;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Asking;

/// <summary>
/// A time as the player says it: "in two hours", "tomorrow at 9am", "on Friday evening", "at half past 8". The words alone
/// don't settle it, so <see cref="At"/> works it out from the time now.
/// </summary>
public sealed partial record AskedTime
{
    // The hours that parts of a day stand for when no other is given.
    private const int Morning = 9;
    private const int Afternoon = 15;
    private const int Evening = 19;
    private const int Tonight = 20;

    // Nobody is reminded of anything later than that.
    private static readonly TimeSpan Longest = TimeSpan.FromDays(366);

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private static readonly string[] Weekdays = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    /// <summary>Gets how long from now it is, as in "in two hours", or null when it's a day or a time of day.</summary>
    public TimeSpan? In { get; private init; }

    /// <summary>Gets how many days from today it is, or null when no day was named.</summary>
    public int? Days { get; private init; }

    /// <summary>Gets the day of the week, or null.</summary>
    public DayOfWeek? Weekday { get; private init; }

    /// <summary>Gets a value indicating whether it was "next Tuesday", which is never today.</summary>
    public bool Next { get; private init; }

    /// <summary>Gets the day of a year, or null.</summary>
    public (int Month, int Day)? Date { get; private init; }

    /// <summary>Gets the part of the day: "morning", "noon", "afternoon", "evening", "night" or "midnight", or null.</summary>
    public string? Part { get; private init; }

    /// <summary>Gets the time of day as it was said, or null. "At 9" can be either half of the day.</summary>
    public (int Hour, int Minute, string? Half)? Clock { get; private init; }

    /// <summary>Gets a value indicating whether it's the game's server time, which is UTC, and not the player's own.</summary>
    public bool Server { get; private init; }

    /// <summary>Gets a value indicating whether it should come again and again: "every day at 9am".</summary>
    public bool Again { get; private init; }

    /// <summary>Gets a value indicating whether a time of day was named, so it's said along with a day that's far off.</summary>
    public bool Exact => Clock is not null || Part is not null;

    /// <summary>Finds a time in what the player wrote.</summary>
    /// <param name="text">The words in small letters, with typing mistakes corrected.</param>
    /// <returns>The time, or null when there's none, and where its words stand in the text.</returns>
    public static (AskedTime? Time, IReadOnlyList<(int From, int To)> Words) Find(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<(int From, int To)> words = [];
        AskedTime time = new();

        // What was found is blanked out, so that nothing is read twice.
        void Take(Match match)
        {
            words.Add((match.Index, match.Index + match.Length));
            text = string.Concat(text.AsSpan(0, match.Index), new string('#', match.Length), text.AsSpan(match.Index + match.Length));
        }

        if (Spans().Match(text) is { Success: true } span)
        {
            time = Of(span);
            Take(span);
        }

        if (Repeats().Match(text) is { Success: true } again)
        {
            time = time with { Again = true, Part = PartOf(again) ?? time.Part, Weekday = WeekdayOf(again) };
            Take(again);
        }

        if (time.In is null && time.Days is null && time.Weekday is null)
        {
            if (Named().Match(text) is { Success: true } day)
            {
                time = time with
                {
                    Days = day.Groups["after"].Success ? 2 : day.Groups["tomorrow"].Success ? 1 : day.Groups["week"].Success ? 7 : day.Groups["today"].Success ? 0 : null,
                    Weekday = WeekdayOf(day),
                    Next = day.Groups["next"].Success,
                    Part = PartOf(day) ?? (day.Groups["today"].Value == "tonight" ? "tonight" : time.Part),
                };
                Take(day);
            }
            else if (Dated().Match(text) is { Success: true } date && Array.FindIndex(Months, m => date.Groups["month"].Value.StartsWith(m, StringComparison.Ordinal)) is >= 0 and var month
                && int.Parse(date.Groups["d"].Value, CultureInfo.InvariantCulture) is >= 1 and var number && number <= DateTime.DaysInMonth(2024, month + 1))
            {
                time = time with { Date = (month + 1, number) };
                Take(date);
            }
        }

        if (time.In is null)
        {
            foreach (Match clock in Clocks().Matches(text))
            {
                if (ClockOf(clock, time.Days is not null || time.Weekday is not null || time.Date is not null || time.Part is not null || time.Again) is { } at)
                {
                    time = time with { Clock = at, Server = clock.Groups["server"].Success };
                    Take(clock);
                    break;
                }
            }

            if (time.Part is null && Parts().Match(text) is { Success: true } part)
            {
                time = time with { Part = PartOf(part) };
                Take(part);
            }
        }

        // "Every day" alone says no time.
        return time is { In: null, Days: null, Weekday: null, Date: null, Part: null, Clock: null } ? (null, []) : (time, [.. words.OrderBy(w => w.From)]);
    }

    /// <summary>Works out when it is.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    /// <returns>When it is, and whether it's a day later than asked, because that time is over already.</returns>
    public (DateTimeOffset Time, bool Over) At(DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (In is { } span)
        {
            return (now + (span < Longest ? span : Longest), false);
        }

        var there = Server ? TimeZoneInfo.Utc : zone;
        var local = TimeZoneInfo.ConvertTime(now, there).DateTime;
        DateTimeOffset On(DateTime day)
        {
            // An hour that a clock change leaves out comes an hour later.
            var real = there.IsInvalidTime(day) ? day.AddHours(1) : day;
            return new DateTimeOffset(real, there.GetUtcOffset(real)).ToOffset(now.Offset);
        }

        var named = Days ?? (Weekday is { } wanted ? ((int)wanted - (int)local.DayOfWeek + 7) % 7 is > 0 and var ahead ? ahead : Next ? 7 : 0 : Date is { } date ? DaysTo(date, local) : (int?)null);
        if (named > Longest.Days)
        {
            return (now + Longest, false);
        }

        var first = local.Date.AddDays(named ?? 0);
        if (TimesOf(named) is not { Count: > 0 } times)
        {
            // Only a day: the same time as now on it. Today that's in an hour.
            return named switch
            {
                null or 0 when Weekday is null => (now.AddHours(1), false),
                0 => (On(local.AddDays(7)), false),
                _ => (On(local.AddDays(named!.Value)), false),
            };
        }

        if (times.Select(t => On(first + t)).Where(t => t > now).Order().FirstOrDefault() is { Ticks: > 0 } next)
        {
            return (next, false);
        }

        return Weekday is not null ? (On(first.AddDays(7) + times[0]), false)
            : Date is not null ? (On(first.AddYears(1) + times[0]), false)

            // "Tonight" at nine in the evening means later this evening.
            : Clock is null && Part == "tonight" ? (now.AddHours(1), false)
            : (On(first.AddDays(1) + times[0]), named is not null || Part == "tonight" || (Clock is not null && times.Count == 1));
    }

    /// <summary>Says when it is: "tomorrow at 9 AM", and with the time of day too when that was asked for a day far off.</summary>
    /// <param name="at">When it is.</param>
    /// <param name="clock">The time now.</param>
    public string Spoken(DateTimeOffset at, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.Spoken(at) + (Exact && clock.Days(at) >= 7 ? $" at {clock.Time(at)}" : string.Empty);
    }

    // The times of day it can mean, the likeliest first. Those after midnight lie beyond the day.
    private List<TimeSpan> TimesOf(int? day)
    {
        if (Clock is not { } said)
        {
            return Part switch
            {
                "morning" => [TimeSpan.FromHours(Morning)],
                "noon" => [TimeSpan.FromHours(12)],
                "afternoon" => [TimeSpan.FromHours(Afternoon)],
                "evening" => [TimeSpan.FromHours(Evening)],
                "night" or "tonight" => [TimeSpan.FromHours(Tonight)],
                "midnight" => [TimeSpan.FromHours(24)],
                _ => [],
            };
        }

        var (hour, minute, half) = said;
        TimeSpan Time(int h) => new(h, minute, 0);
        var late = Part is "night" or "tonight";
        if (half is null && hour is >= 1 and <= 12)
        {
            return Part switch
            {
                "morning" => [Time(hour % 12)],
                "noon" => [Time(hour is 11 or 12 ? hour : hour + 12)],
                "afternoon" or "evening" => [Time((hour % 12) + 12)],

                // "Tonight at 1" is after midnight, and "tonight at 12" is midnight.
                "night" or "tonight" or "midnight" => [Time(hour == 12 ? 24 : hour < 5 ? hour + 24 : hour + 12)],

                // Today or on no day, whichever comes first. On another day people are up: from seven in the morning on.
                _ when day is null or 0 => [Time(hour % 12), Time((hour % 12) + 12)],
                _ => [Time(hour is >= 7 and <= 12 ? hour : hour + 12)],
            };
        }

        var sure = half switch
        {
            "am" => hour % 12,
            "pm" => (hour % 12) + 12,
            _ => hour,
        };
        return [Time(late && sure < 5 ? sure + 24 : sure)];
    }

    private static int DaysTo((int Month, int Day) date, DateTime today)
    {
        // The 29th of February is the 1st of March in most years.
        DateTime In(int year) => new DateTime(year, date.Month, 1, 0, 0, 0, DateTimeKind.Unspecified).AddDays(date.Day - 1);
        var there = In(today.Year);
        return ((there < today.Date ? In(today.Year + 1) : there) - today.Date).Days;
    }

    private static AskedTime Of(Match span)
    {
        var number = span.Groups["n"].Value switch
        {
            "" => 0.5,
            ['a', ..] or "one" => 1,
            "fifteen" => 15,
            "twenty" => 20,
            "thirty" => 30,
            "forty" => 40,
            "fortyfive" or "forty five" => 45,
            "fifty" => 50,
            "ninety" => 90,
            var n when n.Contains("couple", StringComparison.Ordinal) => 2,
            "few" => 3,
            var n => double.Parse(n, CultureInfo.InvariantCulture),
        };
        number = Math.Min(number + (span.Groups["half"].Success ? 0.5 : 0), 100_000);
        var more = span.Groups["more"] is { Success: true } minutes ? TimeSpan.FromMinutes(int.Parse(minutes.Value, CultureInfo.InvariantCulture)) : TimeSpan.Zero;
        return span.Groups["unit"].Value switch
        {
            ['m', 'o', ..] => new() { Days = (int)Math.Round(number * 30) },
            ['m', ..] => new() { In = TimeSpan.FromMinutes(span.Groups["n"].Value == "few" ? 5 : number) },
            ['h', ..] => new() { In = TimeSpan.FromHours(number) + more },
            ['w', ..] => new() { Days = (int)Math.Round(number * 7) },

            // Half a day is no other day.
            _ => number < 1 ? new() { In = TimeSpan.FromHours(12) } : new() { Days = (int)Math.Round(number) },
        };
    }

    private static (int Hour, int Minute, string? Half)? ClockOf(Match clock, bool day)
    {
        var hour = int.Parse(clock.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minute = clock.Groups["m"] is { Success: true } m ? int.Parse(m.Value, CultureInfo.InvariantCulture) : 0;
        var half = clock.Groups["half"] is { Success: true } h ? h.Value : null;
        var part = clock.Groups["part"].Value;
        if (part.Length > 0)
        {
            (hour, minute) = part switch
            {
                "half past" => (hour, 30),
                "quarter past" => (hour, 15),
                _ => (hour == 1 ? 12 : hour - 1, 45),
            };
        }

        // "9" alone is any number. It takes an "at" before it, or something after it that only times have.
        var sure = half is not null || clock.Groups["oclock"].Success || part.Length > 0;
        return hour > 24 || (hour == 24 && minute > 0) || (half is not null && hour is 0 or > 12) || !(sure || clock.Groups["at"].Success || (day && clock.Groups["m"].Success)) ? null : (hour, minute, half);
    }

    private static DayOfWeek? WeekdayOf(Match match) =>
        match.Groups["day"] is { Success: true } name ? (DayOfWeek)Array.FindIndex(Weekdays, d => name.Value.StartsWith(d, StringComparison.Ordinal)) : null;

    private static string? PartOf(Match match) => match.Groups["part"] is { Success: true } part ? part.Value switch
    {
        "midday" => "noon",
        "lunch" or "lunchtime" => "noon",
        var name => name,
    }
    : null;

    private const string Span = @"(?:half an?|(?:(?:a |the )?(?<n>\d{1,6}(?:\.\d+)?|couple(?: of)?|few|fifteen|twenty|thirty|forty ?five|forty|fifty|ninety|one)|(?<n>an?))(?<half> and a half)?)\s*(?<unit>minutes?|mins?|m|hours?|hrs?|h|days?|weeks?|months?)\b(?<half> and a half\b)?(?:\s*(?:and )?(?<more>\d{1,2})\s*(?:minutes?|mins?|m)\b)?";

    // "In two hours", "in an hour and a half", "2 days from now", "a timer for 20 minutes", "a 20 minute timer".
    [GeneratedRegex(@"\b(?:in|after) " + Span + @"|(?<=\b(?:timer|alarm) (?:for |of )?)\b" + Span + @"|\b" + Span + @"(?= (?:timer|alarm|reminder|nudge)\b)" + "|(?:\\bin )?\\b" + Span + " from now\\b", RegexOptions.CultureInvariant)]
    private static partial Regex Spans();

    [GeneratedRegex(@"\b(?:(?:every|each) (?:single )?(?:day|(?<part>morning|afternoon|evening|night)|week|hour|month|(?<day>(?:sun|mon|tues|wednes|thurs|fri|satur)day))|daily|weekly|hourly|(?:once|twice|\d times) a (?:day|week))\b", RegexOptions.CultureInvariant)]
    private static partial Regex Repeats();

    [GeneratedRegex(@"\b(?:(?<after>(?:the )?day after tomorrow)|(?<tomorrow>tomorrow|tmrw|tmr)|(?:later )?(?<today>today|tonight)|(?<week>next week)|(?:(?:on|(?<next>next)|this|this coming|by) )?(?<day>(?:sun|mon|tues|wednes|thurs|fri|satur)day)|(?<day>mon|tues?|wed|thur?s?|fri)|(?:on|(?<next>next)|this) (?<day>sun|sat))(?: (?:in the |at )?(?<part>morning|noon|midday|afternoon|evening|night|midnight|lunchtime|lunch))?\b", RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    // "On 5 January", "on the 5th of January", "on January 5th".
    [GeneratedRegex(@"\b(?:on )?(?:the )?(?:(?<d>\d{1,2})(?:st|nd|rd|th)? (?:of )?(?<month>january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept?|oct|nov|dec)|(?<month>january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept?|oct|nov|dec) (?:the )?(?<d>\d{1,2})(?:st|nd|rd|th)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Dated();

    // "At 9am", "9.30 pm", "at half past 8", "at 21.00 server time". Not "at 9 million".
    [GeneratedRegex(@"\b(?:(?<at>at|by|around|before) (?:about |around )?|about |for |from |until )?(?:(?<part>half past|quarter past|quarter to) )?(?<![\d.,])(?<h>\d{1,2})(?:\.(?<m>[0-5]\d))?(?![\d.,])(?:\s*(?<oclock>oclock))?(?:\s*(?<half>am|pm))?\b(?!\s*(?:gil|k|m|x|mil|mill|millions?|thousand|percent|entry|entries|bids?|people|plots?|wards?|beds?|seeds?|pieces?|each|or (?:less|fewer|more))\b)(?<server>(?: in)? (?:server time|server|st|utc|gmt)\b)?", RegexOptions.CultureInvariant)]
    private static partial Regex Clocks();

    [GeneratedRegex(@"\b(?:(?:later )?(?:in the|this|at) )(?<part>morning|noon|midday|afternoon|evening|night|midnight|lunchtime|lunch)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Parts();
}
