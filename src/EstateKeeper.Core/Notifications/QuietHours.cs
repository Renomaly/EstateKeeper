using System.Globalization;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Notifications;

/// <summary>The days of the week quiet hours start on. A window belongs to the day it starts: Friday 22:00 to Saturday 08:00 is Friday's.</summary>
[Flags]
public enum QuietDays
{
    /// <summary>No days.</summary>
    None = 0,

    /// <summary>Monday.</summary>
    Monday = 1,

    /// <summary>Tuesday.</summary>
    Tuesday = 2,

    /// <summary>Wednesday.</summary>
    Wednesday = 4,

    /// <summary>Thursday.</summary>
    Thursday = 8,

    /// <summary>Friday.</summary>
    Friday = 16,

    /// <summary>Saturday.</summary>
    Saturday = 32,

    /// <summary>Sunday.</summary>
    Sunday = 64,

    /// <summary>Every day.</summary>
    All = 127,
}

/// <summary>Kinds of alert the player lets through quiet hours: they still play a sound and pop up.</summary>
[Flags]
public enum QuietPass
{
    /// <summary>An alert quiet hours always hold back.</summary>
    None = 0,

    /// <summary>A home close to demolition.</summary>
    HomeAtRisk = 1,

    /// <summary>The last hour to enter the lottery.</summary>
    LastHourToEnter = 2,

    /// <summary>Someone arrived at or left your home.</summary>
    Visitors = 4,
}

/// <summary>The player's quiet hours, in minutes after local midnight.</summary>
/// <param name="Enabled">Whether quiet hours are on.</param>
/// <param name="StartMinute">When quiet starts, 0-1439.</param>
/// <param name="EndMinute">When quiet ends, 0-1439. Earlier than the start runs past midnight; the same as the start is a whole day.</param>
/// <param name="Days">The days a quiet window starts on.</param>
/// <param name="SkippedUntil">"Not tonight": quiet hours don't apply before this time.</param>
public sealed record QuietSchedule(bool Enabled, int StartMinute, int EndMinute, QuietDays Days, DateTimeOffset? SkippedUntil = null);

/// <summary>
/// Notification quiet hours (Renomaly approved estatekeeper/quiet-hours-concept.png, 2026-12-18): during the hours the
/// player sets, background alerts make no sound and don't pop up. Chat lines still print.
/// </summary>
public static class QuietHours
{
    /// <summary>Minutes in a day.</summary>
    public const int Day = 24 * 60;

    /// <summary>Gets the day flag for a day of the week.</summary>
    public static QuietDays DayOf(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => QuietDays.Monday,
        DayOfWeek.Tuesday => QuietDays.Tuesday,
        DayOfWeek.Wednesday => QuietDays.Wednesday,
        DayOfWeek.Thursday => QuietDays.Thursday,
        DayOfWeek.Friday => QuietDays.Friday,
        DayOfWeek.Saturday => QuietDays.Saturday,
        _ => QuietDays.Sunday,
    };

    /// <summary>The quiet window (local start and end) that contains <paramref name="local"/>, ignoring "Not tonight", or null.</summary>
    public static (DateTime Start, DateTime End)? WindowAt(QuietSchedule schedule, DateTime local)
    {
        if (!schedule.Enabled || schedule.Days == QuietDays.None)
        {
            return null;
        }

        var start = Math.Clamp(schedule.StartMinute, 0, Day - 1);
        var end = Math.Clamp(schedule.EndMinute, 0, Day - 1);
        var length = end - start;
        if (length <= 0)
        {
            length += Day;
        }

        // A window can only have started today or yesterday.
        for (var back = 0; back <= 1; back++)
        {
            var day = local.Date.AddDays(-back);
            if (!schedule.Days.HasFlag(DayOf(day.DayOfWeek)))
            {
                continue;
            }

            var from = day.AddMinutes(start);
            var to = from.AddMinutes(length);
            if (local >= from && local < to)
            {
                return (from, to);
            }
        }

        return null;
    }

    /// <summary>When the quiet hours <paramref name="now"/> is in end (local time), or null when it isn't quiet now.</summary>
    public static DateTime? QuietUntil(QuietSchedule schedule, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (schedule.SkippedUntil is { } skipped && now < skipped)
        {
            return null;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        return WindowAt(schedule, local)?.End;
    }

    /// <summary>Whether it's quiet now.</summary>
    public static bool IsQuiet(QuietSchedule schedule, DateTimeOffset now, TimeZoneInfo zone) => QuietUntil(schedule, now, zone) is not null;

    /// <summary>"Not tonight": the moment the current quiet window ends, to store as <see cref="QuietSchedule.SkippedUntil"/>.</summary>
    public static DateTimeOffset? SkipUntil(QuietSchedule schedule, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        if (WindowAt(schedule, local) is not { } window)
        {
            return null;
        }

        var end = DateTime.SpecifyKind(window.End, DateTimeKind.Unspecified);
        return new DateTimeOffset(end, zone.GetUtcOffset(end));
    }

    /// <summary>Whether an alert of this kind makes a sound and pops up now.</summary>
    public static bool Allows(bool quiet, QuietPass letThrough, QuietPass kind) => !quiet || (kind != QuietPass.None && letThrough.HasFlag(kind));

    /// <summary>The pass a lottery deadline alert has: entries closing within the hour can be let through.</summary>
    public static QuietPass For(DeadlineAlert alert) =>
        alert.Kind == DeadlineKind.EntryCloses && alert.Lead <= TimeSpan.FromHours(1) ? QuietPass.LastHourToEnter : QuietPass.None;

    /// <summary>A time of day as the player's clock writes it, such as "22:00" or "10:00 pm".</summary>
    public static string Clock(int minute, CultureInfo culture) =>
        DateTime.MinValue.AddMinutes(Math.Clamp(minute, 0, Day - 1)).ToString("t", culture);

    /// <summary>The catch-up card's title and lines for the alerts held back during quiet hours. Shows at most <paramref name="max"/> lines.</summary>
    public static (string Title, string Body) CatchUp(IReadOnlyList<(string Kind, string Title)> held, int max = 6)
    {
        var title = held.Count == 1 ? "1 alert while it was quiet" : $"{held.Count} alerts while it was quiet";
        var lines = held.Take(max).Select(h => $"• {h.Title} · {h.Kind}").ToList();
        if (held.Count > max)
        {
            lines.Add($"and {held.Count - max} more");
        }

        return (title, string.Join("\n", lines));
    }
}
