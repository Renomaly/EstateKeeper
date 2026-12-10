using System.Globalization;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Estates;

/// <summary>
/// Player-facing wording for demolition timers. It never says a house is safe: EstateKeeper only knows the visits it
/// saw, so every date is the earliest the game could act, and a timer it had to assume says so.
/// </summary>
public static class DemolitionText
{
    /// <summary>Where the game's own notice appears.</summary>
    public const string GameTimers = "the game's Timers window (Duty > Timers)";

    /// <summary>Gets who has to go inside, such as "Mira Sol" or "a member of the company".</summary>
    public static string Who(Estate estate, string? ownerName) =>
        estate.Kind == EstateKind.FreeCompanyHouse ? "a member of the company" : ownerName ?? "its owner";

    /// <summary>Gets the one-line state for cards and lists.</summary>
    public static string Summary(DemolitionStatus status, DateTimeOffset now, TimeZoneInfo zone, string? ownerName = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        var estate = status.Estate;
        var left = AlertMessages.Duration(status.Remaining);
        return status.State switch
        {
            DemolitionState.Exempt => "Never demolished for staying away.",
            _ when status.Official && status.Remaining <= TimeSpan.Zero => $"The game scheduled demolition for {When(status.EarliestAt!.Value, zone)}. Go inside now if it's still standing.",
            _ when status.Official => $"The game's Timers window shows demolition on {When(status.EarliestAt!.Value, zone)} · {left} left unless {Who(estate, ownerName)} goes inside",
            DemolitionState.NotListed => $"The game hasn't listed this house for {Who(estate, ownerName)} since {Day(estate.NotListedSince!.Value, zone)}. It may have been demolished, sold or given up.",
            DemolitionState.NoMembers => "None of your characters is in the company that owns this house now, so EstateKeeper can't see visits to it.",
            DemolitionState.Suspended => status.Pause?.Until is { } until
                ? $"Auto-demolition suspended until {Day(until, zone)} · {left} left on the timer when it resumes"
                : $"Auto-demolition suspended · {left} left on the timer when it resumes",
            DemolitionState.PastDeadline => $"{(int)status.Days} days since the last visit EstateKeeper saw. Go inside now if it's still standing.",
            DemolitionState.Unconfirmed => $"Timer not confirmed: no visit seen yet. Could be demolished in {left} or sooner.",
            _ when !status.Confirmed => $"No visit seen for {(int)status.Days} days · could be demolished in {left} or sooner",
            _ when estate.LastVisitSource == VisitSource.Game => $"Last visit {AlertMessages.Ago(now - estate.LastVisitAt)} (from the game's timer) · could be demolished in {left} without a visit",
            _ => $"Last visit seen {AlertMessages.Ago(now - estate.LastVisitAt)} · could be demolished in {left} without a visit",
        };
    }

    /// <summary>Gets the caveat that explains how sure the timer is, or null for a home with no timer.</summary>
    public static string? Caveat(DemolitionStatus status, TimeZoneInfo zone, string? ownerName = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        var estate = status.Estate;
        if (status.State == DemolitionState.Exempt)
        {
            return null;
        }

        if (status.State == DemolitionState.NotListed)
        {
            return $"Check the house in game. If {Who(estate, ownerName)} still owns it, it will be listed again at the next login and the timer carries on.";
        }

        if (status.State == DemolitionState.NoMembers)
        {
            return "Log in on a character in the company so EstateKeeper can count its visits again.";
        }

        if (status.Official)
        {
            return $"This date is the game's own, read from {GameTimers}{(estate.GameNoticeSeenAt is { } seen ? $" on {When(seen, zone)}" : string.Empty)}. Going inside on {Who(estate, ownerName)} cancels it.";
        }

        var why = !status.Confirmed
            ? $"EstateKeeper started counting when it found the house on {Day(estate.AddedAt, zone)}. The real last visit may be earlier, so the deadline may be closer. Go inside once on {Who(estate, ownerName)} to confirm it."
            : estate.LastVisitSource == VisitSource.Game
                ? "Worked out from the game's own demolition notice, counting from the last time EstateKeeper saw it."
            : status.OthersMayReset
                ? "Counted from the last visit by your characters that EstateKeeper saw. Other members' visits also reset it, but EstateKeeper can't see them."
                : "Counted from the last visit EstateKeeper saw.";
        var suspended = status.State == DemolitionState.Suspended
            ? " The suspension is the one you recorded: check the official announcement for when counting resumes."
            : string.Empty;
        return $"{why}{suspended} The game shows its own notice in {GameTimers} from 30 days.";
    }

    /// <summary>Gets the title for the Overview's "Needs your attention" row.</summary>
    public static string Action(DemolitionStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.State switch
        {
            DemolitionState.NotListed => "Check your house still stands",
            DemolitionState.NoMembers => "Company house: no visits counted",
            DemolitionState.Unconfirmed => "Confirm your house's demolition timer",
            DemolitionState.Suspended => "Visit your house before demolition resumes",
            _ => "Visit your house",
        };
    }

    /// <summary>Gets the short status for the right of an attention row.</summary>
    public static string Due(DemolitionStatus status, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.State switch
        {
            DemolitionState.NotListed => "May be gone",
            DemolitionState.NoMembers => "Can't track visits",
            DemolitionState.PastDeadline => "Past 45 days",
            DemolitionState.Suspended => status.Pause?.Until is { } until ? $"Resumes {Day(until, zone)}" : "Suspended for now",
            DemolitionState.Unconfirmed => $"{AlertMessages.Duration(status.Remaining)} or sooner",
            _ when status.Official => $"Game notice: {AlertMessages.Duration(status.Remaining)} left",
            _ => $"Within {AlertMessages.Duration(status.Remaining)}",
        };
    }

    /// <summary>Gets the alert pop-up's title and body for a warning.</summary>
    public static (string Title, string Body) Warning(DemolitionWarning warning, DemolitionStatus status, string? ownerName = null)
    {
        ArgumentNullException.ThrowIfNull(warning);
        ArgumentNullException.ThrowIfNull(status);
        var estate = warning.Estate;
        var days = (int)Math.Ceiling(status.Remaining.TotalDays);
        var left = days <= 0 ? "any time now" : $"in as little as {days} {(days == 1 ? "day" : "days")}";
        if (status.Official)
        {
            return ("The game has scheduled demolition", $"{estate.Label} will be demolished in {Math.Max(days, 0)} {(days == 1 ? "day" : "days")} unless {Who(estate, ownerName)} goes inside. This is the game's own notice.");
        }

        var title = status.Confirmed
            ? $"No visit seen for {warning.Days} days"
            : $"House timer not confirmed: {warning.Days} days counted";
        var others = status.OthersMayReset ? " Another member may have visited, but EstateKeeper can't tell." : string.Empty;
        return (title, $"{estate.Label} could be demolished {left} unless {Who(estate, ownerName)} goes inside.{others}");
    }

    private static string When(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("d MMM, h:mm tt", CultureInfo.InvariantCulture);

    private static string Day(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("d MMM", CultureInfo.InvariantCulture);
}
