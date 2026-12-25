using System.Globalization;

namespace EstateKeeper.Core.Lottery;

/// <summary>Turns deadline alerts and durations into short, player-facing text.</summary>
public static class AlertMessages
{
    /// <summary>Gets the title for an alert.</summary>
    public static string Title(DeadlineAlert alert) => alert.Kind switch
    {
        DeadlineKind.EntryCloses => "Lottery entries closing",
        DeadlineKind.ResultsClose => "Lottery results closing",
        DeadlineKind.EntryOpens => "Lottery entries are open",
        DeadlineKind.ResultsOpen => "Lottery results are in",
        _ => "Lottery deadline",
    };

    /// <summary>Gets the body for an alert, with the deadline shown in <paramref name="zone"/>.</summary>
    public static string Body(DeadlineAlert alert, TimeZoneInfo zone, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var local = TimeZoneInfo.ConvertTime(alert.DueAt, zone);
        var when = local.ToString("ddd d MMM, h:mm tt", culture);
        var lead = Duration(alert.Lead);

        return alert.Kind switch
        {
            DeadlineKind.EntryCloses =>
                $"Entries close in {lead} ({when}). Place any remaining entries before then.",
            DeadlineKind.ResultsClose =>
                $"Results close in {lead} ({when}). Winners must claim their plot by then or forfeit it with a 50% fee.",
            DeadlineKind.EntryOpens =>
                $"A new entry period began {when}. Entries are open for 5 days.",
            DeadlineKind.ResultsOpen =>
                $"The results period began {when}. Check your placards: winners have 4 days to claim, and everybody else can collect their deposit.",
            _ => $"Deadline in {lead} ({when}).",
        };
    }

    /// <summary>Formats a duration as "2d 4h", "3h 15m" or "12m".</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span.TotalDays >= 1)
        {
            return $"{(int)span.TotalDays}d {span.Hours}h";
        }

        if (span.TotalHours >= 1)
        {
            return $"{(int)span.TotalHours}h {span.Minutes}m";
        }

        return $"{Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))}m";
    }

    /// <summary>Formats a live countdown: "4d 12h 03m", "12h 03m" or "3m 12s".</summary>
    public static string Countdown(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span.TotalDays >= 1)
        {
            return $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes:00}m";
        }

        if (span.TotalHours >= 1)
        {
            return $"{(int)span.TotalHours}h {span.Minutes:00}m";
        }

        return $"{span.Minutes}m {span.Seconds:00}s";
    }

    /// <summary>
    /// Formats how long ago something happened: "just now", "5m ago", "3h ago", "2d ago". Rounds down, and counts in
    /// hours until two days, the same as the entry-count ages, so the same moment never reads 23h in one place and
    /// 1d in another.
    /// </summary>
    public static string Ago(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        if (span.TotalHours < 1)
        {
            return $"{(int)span.TotalMinutes}m ago";
        }

        return span.TotalDays < 2 ? $"{(int)span.TotalHours}h ago" : $"{(int)span.TotalDays}d ago";
    }
}
