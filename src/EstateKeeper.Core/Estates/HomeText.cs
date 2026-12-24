using System.Globalization;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Estates;

/// <summary>What stands on a home's picture.</summary>
/// <param name="Title">Its name, or its address when it has none or the player hides it.</param>
/// <param name="Line">The line under it, such as its address.</param>
/// <param name="About">What kind of home it is, after the line.</param>
public sealed record HomeTitle(string Title, string Line, string About);

/// <summary>When a home is to be visited.</summary>
/// <param name="Line">In full, such as "Visited today, next before Thu 11 Feb".</param>
/// <param name="Short">For a card or a small window, such as "Visit by 11 Feb".</param>
/// <param name="Left">What's left, such as "9 days left", or nothing while there's no hurry.</param>
/// <param name="Soon">Whether the player should do something about it.</param>
public sealed record VisitText(string Line, string Short, string Left, bool Soon);

/// <summary>A home's visit timer, as its Upkeep page explains it.</summary>
/// <param name="Left">What's left, such as "9 days left", or why nothing is counted.</param>
/// <param name="About">Who was there last and what resets it.</param>
/// <param name="More">What else is good to know about the count, or null.</param>
/// <param name="Passed">How much of the time is over, from 0 to 1, or null when nothing is counted.</param>
public sealed record VisitTimer(string Left, string About, string? More, float? Passed);

/// <summary>What a home is called and when it's to be visited, in the words of the approved Homes screens (2026-12-23).</summary>
public static class HomeText
{
    /// <summary>Gets an address, such as "Goblet, Ward 3, Plot 9" or "Mist, Ward 5, Room 12".</summary>
    public static string Address(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Kind switch
        {
            EstateKind.Apartment => $"{HousingInfo.ShortName(home.District)}, Ward {home.Ward}, Room {home.Room}",
            EstateKind.PrivateChamber => $"{HousingInfo.Address(home.District, home.Ward, home.Plot)}, Room {home.Room}",
            _ => HousingInfo.Address(home.District, home.Ward, home.Plot),
        };
    }

    /// <summary>Gets an address for a small window, such as "Goblet, W3 P9" or "Mist, W5 Room 12".</summary>
    public static string ShortAddress(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Kind switch
        {
            EstateKind.Apartment => $"{HousingInfo.ShortName(home.District)}, W{home.Ward} Room {home.Room}",
            EstateKind.PrivateChamber => $"{HousingInfo.ShortAddress(home.District, home.Ward, home.Plot)} Room {home.Room}",
            _ => HousingInfo.ShortAddress(home.District, home.Ward, home.Plot),
        };
    }

    /// <summary>Gets what to call a home in a list: its name, or where it is.</summary>
    public static string Name(Estate home, bool brief = true)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Nickname is { Length: > 0 } name ? name : brief ? ShortAddress(home) : Address(home);
    }

    /// <summary>
    /// Gets what a home is called, and shorter ways to say it where that doesn't fit: "Lavender Beds, Ward 9, Plot 16",
    /// "Lavender Beds, W9 P16" and "Lavender, W9 P16". A name the player gave it has none.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="words">What it's called there: its name or some form of its address.</param>
    /// <returns>The words, and what to write instead, longest first.</returns>
    public static IReadOnlyList<string> Shorter(Estate home, string words)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(words);
        if (words == home.Nickname)
        {
            return [words];
        }

        var brief = words == Address(home) ? ShortAddress(home) : words;
        return [.. new[] { words, brief, brief.Replace(" Beds", string.Empty, StringComparison.Ordinal) }.Distinct()];
    }

    /// <summary>
    /// Gets the two lines of a home's card: its name and where it is, or without a name where it is and what kind of home it
    /// is, such as "Goblet, W3 P9" and "Private chamber, room 27".
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="size">The plot's size, or null when it has none or it isn't known.</param>
    /// <returns>The words.</returns>
    public static (string Name, string About) Card(Estate home, PlotSize? size)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home switch
        {
            { Nickname.Length: > 0 } => (home.Nickname, ShortAddress(home)),
            { Kind: EstateKind.Apartment } => ($"{HousingInfo.ShortName(home.District)}, W{home.Ward}", $"Apartment, room {home.Room}"),
            { Kind: EstateKind.PrivateChamber } => (HousingInfo.ShortAddress(home.District, home.Ward, home.Plot), $"Private chamber, room {home.Room}"),
            _ => (ShortAddress(home), Capital(home.Shared ? House(size) : Brief(home, size))),
        };
    }

    /// <summary>Says what kind of home it is and whose, such as "Small Free Company house" or "Apartment, Kai Vento".</summary>
    /// <param name="home">The home.</param>
    /// <param name="size">The plot's size, or null when it has none or it isn't known.</param>
    /// <param name="nameOf">Gets a character's name, or null when it isn't known.</param>
    /// <returns>The words.</returns>
    public static string About(Estate home, PlotSize? size, Func<ulong, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(nameOf);
        if (home.Shared)
        {
            var with = home.Members.Select(nameOf).OfType<string>().Select(FirstName).ToList();
            return $"{House(size)}, shared with {(with.Count == 0 ? "you" : string.Join(" and ", with))}";
        }

        if (home.Kind == EstateKind.FreeCompanyHouse)
        {
            return size is { } plot ? $"{plot} Free Company house" : "Free Company house";
        }

        var kind = home.Kind switch
        {
            EstateKind.Apartment => "Apartment",
            EstateKind.PrivateChamber => "Private chamber",
            _ => House(size),
        };
        return nameOf(home.OwnerCharacterId) is { Length: > 0 } owner ? $"{kind}, {owner}" : kind;
    }

    /// <summary>Says what kind of home it is in a word or two, such as "FC house", "small house" or "apartment".</summary>
    /// <param name="home">The home.</param>
    /// <param name="size">The plot's size, or null when it has none or it isn't known.</param>
    /// <returns>The words.</returns>
    public static string Brief(Estate home, PlotSize? size)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home switch
        {
            { Shared: true } => "shared",
            { Kind: EstateKind.FreeCompanyHouse } => "FC house",
            { Kind: EstateKind.Apartment } => "apartment",
            { Kind: EstateKind.PrivateChamber } => "private chamber",
            _ => House(size).ToLowerInvariant(),
        };
    }

    /// <summary>
    /// Gets what stands on a home's picture. Without its name the address takes its place, and with neither it only says
    /// what kind of home it is.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="size">The plot's size, or null when it has none or it isn't known.</param>
    /// <param name="look">What the player wants to see on the picture.</param>
    /// <param name="brief">Whether to write the short address and kind, for a small window.</param>
    /// <param name="nameOf">Gets a character's name, or null when it isn't known.</param>
    /// <returns>The words.</returns>
    public static HomeTitle Title(Estate home, PlotSize? size, PageLook look, bool brief, Func<ulong, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(look);
        var about = brief ? Brief(home, size) : About(home, size, nameOf);
        var address = brief ? ShortAddress(home) : Address(home);
        if (look.ShowName && home.Nickname is { Length: > 0 } name)
        {
            return look.ShowAddress ? new HomeTitle(name, address, about) : new HomeTitle(name, Capital(about), string.Empty);
        }

        return look.ShowAddress
            ? new HomeTitle(address, Capital(about), home.World)
            : new HomeTitle(Capital(about), string.Empty, string.Empty);
    }

    /// <summary>Says when a home was visited and until when it has to be again.</summary>
    /// <param name="status">Its timer.</param>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    /// <returns>The words.</returns>
    public static VisitText Visit(DemolitionStatus status, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(zone);
        var home = status.Estate;
        var visited = Visited(home.LastVisitAt, now, zone);
        if (home.Shared)
        {
            return home.NotListedSince is { } ended
                ? new VisitText($"No longer shared with you since {Day(ended, zone)}", "No longer shared", string.Empty, false)
                : new VisitText(home.LastVisitSource == VisitSource.Seen ? $"{visited}, only the owner's visits count" : "Only the owner's visits count", "The owner visits", string.Empty, false);
        }

        var left = Left(status.Remaining);
        var until = status.EarliestAt is { } earliest ? TimeZoneInfo.ConvertTime(earliest, zone).ToString("ddd d MMM", CultureInfo.InvariantCulture) : string.Empty;
        return status.State switch
        {
            DemolitionState.Exempt => new VisitText($"{(home.Kind == EstateKind.PrivateChamber ? "Private chambers" : "Apartments")} have no visit limit", "No visit limit", string.Empty, false),
            DemolitionState.NotListed => new VisitText($"The game hasn't listed it since {Day(home.NotListedSince!.Value, zone)}, check it still stands", $"Not listed since {Day(home.NotListedSince!.Value, zone)}", "not listed", true),
            DemolitionState.NoMembers => new VisitText("None of your characters is in its company now", "Not your company now", "not your company", true),
            DemolitionState.PastDeadline => new VisitText($"{(int)status.Days} days since the last visit, go inside now", "Go inside now", "go inside now", true),
            DemolitionState.Suspended => new VisitText($"Auto-demolition is suspended{(status.Pause?.Until is { } resumes ? $" until {Day(resumes, zone)}" : string.Empty)}, {left} on its timer", "Timer suspended", status.NeedsAttention ? left : string.Empty, status.NeedsAttention),
            _ when status.Official => new VisitText($"The game demolishes it on {until} without a visit", $"{left} to visit", left, true),
            DemolitionState.Unconfirmed => new VisitText("No visit seen yet, go inside once to confirm its timer", "Visit it once", "visit it once", true),
            _ when !status.Confirmed => new VisitText($"No visit seen in {(int)status.Days} days, go inside before {until}", $"{left} to visit", left, true),
            DemolitionState.Counting => new VisitText($"{visited}, next before {until}", $"Visit by {Day(status.EarliestAt!.Value, zone)}", string.Empty, false),
            _ => new VisitText($"{visited}, next before {until}", $"{left} to visit", left, true),
        };
    }

    /// <summary>Explains a home's visit timer: who was there last, what resets it and what happens without a visit.</summary>
    /// <param name="status">Its timer.</param>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    /// <param name="nameOf">Gets a character's name, or null when it isn't known.</param>
    /// <returns>The words.</returns>
    public static VisitTimer Timer(DemolitionStatus status, DateTimeOffset now, TimeZoneInfo zone, Func<ulong, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(nameOf);
        var home = status.Estate;
        var here = $"here {DaysAgo(home.LastVisitAt, now, zone).Words}";
        if (home.Shared)
        {
            return home.NotListedSince is { } ended
                ? new VisitTimer("no longer shared", $"The game hasn't listed this house for you since {Day(ended, zone)}. What you noted here stays until you remove it.", null, null)
                : new VisitTimer("the owner visits", $"{(home.LastVisitSource == VisitSource.Seen ? $"You were {here}. " : string.Empty)}Only the owner's visits reset this house's timer, so EstateKeeper doesn't count it.", null, null);
        }

        if (status.State == DemolitionState.Exempt)
        {
            return new VisitTimer(
                "no visit limit",
                home.Kind == EstateKind.PrivateChamber ? "A private chamber has no limit of its own. The company's house has one." : "An apartment is never demolished for staying away.",
                null,
                null);
        }

        var owner = nameOf(home.OwnerCharacterId);
        var left = Visit(status, now, zone).Left is { Length: > 0 } soon ? LowerFirst(soon)
            : status.State == DemolitionState.Suspended ? "suspended" : Left(status.Remaining);
        float? passed = status.State is DemolitionState.NotListed or DemolitionState.NoMembers ? null : (float)Math.Clamp(status.Days / Estate.DemolitionAfter.TotalDays, 0, 1);
        var caveat = DemolitionText.Caveat(status, zone, owner);
        if (status.Official || !status.Confirmed || status.State is not (DemolitionState.Counting or DemolitionState.Warning or DemolitionState.Urgent))
        {
            // Anything but the plain count needs its own explanation.
            var summary = DemolitionText.Summary(status, now, zone, owner);
            return new VisitTimer(left, $"{summary}{(summary.EndsWith('.') ? string.Empty : ".")}{(caveat is null ? string.Empty : $" {caveat}")}", null, passed);
        }

        var company = home.Kind == EstateKind.FreeCompanyHouse;
        var last = home.LastVisitSource == VisitSource.Game ? $"By the game's own timer, someone was {here}."
            : company ? $"One of your characters was {here}."
            : $"{(owner is { Length: > 0 } ? FirstName(owner) : "Its owner")} was {here}.";
        return new VisitTimer(
            left,
            company
                ? $"{last} Anyone in the company resets the count by walking in, but EstateKeeper only sees your own characters. A house nobody enters for 45 days is demolished."
                : $"{last} Walking in resets the count. A house its owner hasn't entered for 45 days is demolished.",
            caveat,
            passed);
    }

    /// <summary>Gets what's left in whole days, or in hours on the last one: "9 days left", "5 hours left".</summary>
    public static string Left(TimeSpan left) => left.TotalDays >= 1
        ? Count((int)left.TotalDays, "day")
        : left.TotalHours >= 1 ? Count((int)left.TotalHours, "hour") : "Under an hour left";

    private static string Count(int number, string what) => $"{number} {what}{(number == 1 ? string.Empty : "s")} left";

    // "Visited today", "Visited yesterday", "Visited on Sunday", "Last visit 36 days ago".
    private static string Visited(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        var (days, words) = DaysAgo(at, now, zone);
        return $"{(days < 7 ? "Visited" : "Last visit")} {words}";
    }

    private static (int Days, string Words) DaysAgo(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        var day = TimeZoneInfo.ConvertTime(at, zone).Date;
        var days = (TimeZoneInfo.ConvertTime(now, zone).Date - day).Days;
        return (days, days switch
        {
            <= 0 => "today",
            1 => "yesterday",
            < 7 => $"on {day.ToString("dddd", CultureInfo.InvariantCulture)}",
            _ => $"{days} days ago",
        });
    }

    private static string House(PlotSize? size) => size is { } plot ? $"{plot} house" : "House";

    private static string FirstName(string name) => name.Split(' ')[0];

    private static string Day(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("d MMM", CultureInfo.InvariantCulture);

    private static string LowerFirst(string text) => char.ToLowerInvariant(text[0]) + text[1..];

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
