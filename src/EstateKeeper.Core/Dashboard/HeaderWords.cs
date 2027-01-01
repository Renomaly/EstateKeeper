using System.Globalization;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Dashboard;

/// <summary>The words that stand on a page's picture.</summary>
/// <param name="Title">The large ones: the page's name, or the time left.</param>
/// <param name="Line">The line about it.</param>
/// <param name="Short">The line for a narrow window.</param>
public sealed record HeaderWords(string Title, string Line, string Short)
{
    /// <summary>
    /// Gets a value indicating whether the title is a number or the time left, which stands large beside the line about it
    /// (Renomaly chose "A. Large number", 2026-12-25).
    /// </summary>
    public bool Counts => Title.Length > 0 && char.IsAsciiDigit(Title[0]);

    /// <summary>Gets the names of the two ends of the lottery's period, such as "Results out" and "Entries open in 15h".</summary>
    /// <param name="state">The lottery now.</param>
    /// <param name="waiting">Whether an entry of the player's waits for a result, or for something to be done about one.</param>
    /// <param name="counts">Whether the end says how long it is until then, or only what happens.</param>
    public static (string From, string To) Ends(LotteryState state, bool waiting, bool counts)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (from, to) = (state.Phase, waiting) switch
        {
            (LotteryPhase.Entry, _) => ("Entries opened", "Entries close"),
            (_, true) => ("Results out", "Results close"),
            _ => ("Results out", "Entries open"),
        };
        return (from, counts ? $"{to} in {PlaceNotes.Left(state.Remaining)}" : to);
    }

    private static readonly string[] Numbers = ["no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    /// <summary>Gets the time left in the lottery's period, such as "2d 4h" and "until entries close, Thu 31 Dec at 1:59 AM".</summary>
    /// <param name="state">The lottery now.</param>
    /// <param name="waiting">Whether an entry of the player's waits for a result, or for something to be done about one.</param>
    /// <param name="zone">The player's time zone.</param>
    public static HeaderWords Cycle(LotteryState state, bool waiting, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(state);
        var at = TimeZoneInfo.ConvertTime(state.PhaseEndsAt, zone);
        var date = at.ToString("ddd d MMM 'at' h:mm tt", CultureInfo.InvariantCulture);
        var day = at.ToString("ddd h:mm tt", CultureInfo.InvariantCulture);
        var (line, brief) = (state.Phase, waiting) switch
        {
            (LotteryPhase.Entry, _) => ($"until entries close, {date}", $"to enter, until {day}"),
            (_, true) => ($"until results close, {date}", $"to check results, until {day}"),
            _ => ($"until entries open again, {date}", $"until entries open, {day}"),
        };
        return new HeaderWords(PlaceNotes.Left(state.Remaining), line, brief);
    }

    /// <summary>Gets the words for wins that are still to claim, such as "Kai won" and "2d 6h left to claim it, by Mon 4 Jan at 1:59 AM".</summary>
    /// <param name="winners">The first names of the characters who won.</param>
    /// <param name="state">The lottery now.</param>
    /// <param name="zone">The player's time zone.</param>
    public static HeaderWords Won(IReadOnlyList<string> winners, LotteryState state, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(winners);
        ArgumentNullException.ThrowIfNull(state);
        var title = winners.Count switch
        {
            1 => $"{winners[0]} won",
            2 => $"{winners[0]} and {winners[1]} won",
            _ => $"{Capital(Spelled(winners.Count))} wins",
        };
        var until = state.Cycle.EndsAt;
        var brief = $"{PlaceNotes.Left(until - state.At)} left to claim {(winners.Count == 1 ? "it" : "them")}";
        var date = TimeZoneInfo.ConvertTime(until, zone).ToString("ddd d MMM 'at' h:mm tt", CultureInfo.InvariantCulture);
        return new HeaderWords(title, $"{brief}, by {date}", brief);
    }

    /// <summary>
    /// Gets the words for the plots for sale, such as "63 plots taking entries, until Thu 31 Dec at 1:59 AM", or "36 plots
    /// expected, Sat 26 Dec at 1:59 AM" while results are out. Those nobody has seen in this lottery come at the end.
    /// </summary>
    /// <param name="world">The world they're on, or null before the player has picked one.</param>
    /// <param name="open">The plots seen taking entries, or null while nothing is known about that world.</param>
    /// <param name="next">The plots seen that join the next lottery.</param>
    /// <param name="expected">The plots that should be taking entries.</param>
    /// <param name="unconfirmed">The plots that may have been claimed.</param>
    /// <param name="state">The lottery now.</param>
    /// <param name="zone">The player's time zone.</param>
    public static HeaderWords Plots(string? world, int? open, int next, int expected, int unconfirmed, LotteryState state, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (world is null)
        {
            return new HeaderWords("Choose", "a world to see its plots", "a world to see its plots");
        }

        if (open is not { } taking)
        {
            return new HeaderWords("Looking", $"for plots on {world}", $"for plots on {world}");
        }

        var date = TimeZoneInfo.ConvertTime(state.PhaseEndsAt, zone).ToString("ddd d MMM 'at' h:mm tt", CultureInfo.InvariantCulture);
        var entries = state.Phase == LotteryPhase.Entry;

        // While nothing was seen taking entries, the ones that should be are the number to give.
        var guessed = entries ? taking == 0 && expected > 0 : expected > 0;
        var count = !entries ? next + expected : guessed ? expected : taking;
        var plots = count == 1 ? "plot" : "plots";
        var rest = (!entries || guessed ? string.Empty : expected > 0 ? $", {expected} expected" : string.Empty) + (unconfirmed > 0 ? $", {unconfirmed} unconfirmed" : string.Empty);
        var title = count == 0 ? "No" : count.ToString("N0", CultureInfo.InvariantCulture);
        return (entries, count) switch
        {
            (true, 0) => new HeaderWords(title, "plots taking entries right now", "plots taking entries"),
            (true, _) => Said(guessed ? "expected" : "taking entries", $"until {date}"),
            (false, 0) => new HeaderWords(title, "plots known yet for the next lottery", "plots known yet"),
            _ => Said(guessed ? "expected" : count == 1 ? "opens next cycle" : "open next cycle", date),
        };

        HeaderWords Said(string what, string when) => new(title, $"{plots} {what}, {when}{rest}", $"{plots} {what}");
    }

    /// <summary>Gets the words for what the player is saving for and the entries to come.</summary>
    /// <param name="state">The lottery now.</param>
    public static HeaderWords Plan(LotteryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new HeaderWords("Housing plan", $"What you're saving for, and entry plans for {(state.Phase == LotteryPhase.Entry ? "this" : "the next")} cycle", string.Empty);
    }

    /// <summary>Gets the words for the player's homes, such as "Four you own, one shared with you, and two still on paper".</summary>
    /// <param name="owned">The homes the player's characters own.</param>
    /// <param name="shared">The homes someone shares with them.</param>
    /// <param name="planned">The projects without a home.</param>
    public static HeaderWords Homes(int owned, int shared, int planned)
    {
        List<string> parts = [];
        if (owned > 0)
        {
            parts.Add($"{Spelled(owned)} you own");
        }

        if (shared > 0)
        {
            parts.Add($"{Spelled(shared)} shared with you");
        }

        if (planned > 0)
        {
            parts.Add($"{Spelled(planned)} still on paper");
        }

        if (parts.Count == 0)
        {
            return new HeaderWords("Your homes", "None yet, and you can already plan the first", "None yet");
        }

        var line = parts.Count switch
        {
            1 => parts[0],
            2 => $"{parts[0]} and {parts[1]}",
            _ => $"{parts[0]}, {parts[1]}, and {parts[2]}",
        };
        var brief = string.Join(", ", parts.Take(2)).Replace(" with you", string.Empty, StringComparison.Ordinal);
        return new HeaderWords("Your homes", Capital(line), Capital(brief));
    }

    /// <summary>Gets the words for what's left to buy, such as "184 pieces to buy, for five projects and one list".</summary>
    /// <param name="pieces">The pieces still to buy.</param>
    /// <param name="projects">The projects they're for.</param>
    /// <param name="lists">The player's own lists they're for.</param>
    /// <param name="gil">About what they cost, which the short words say.</param>
    public static HeaderWords Shopping(int pieces, int projects, int lists, long gil)
    {
        if (pieces <= 0)
        {
            return new HeaderWords("Shopping", "Nothing left to buy", "Nothing left to buy");
        }

        var count = pieces.ToString("N0", CultureInfo.InvariantCulture);
        var line = $"{count} {(pieces == 1 ? "piece" : "pieces")} to buy";
        var sources = new[] { (projects, "project"), (lists, "list") }.Where(s => s.Item1 > 0).Select(s => SpelledCount(s.Item1, s.Item2));
        return new HeaderWords("Shopping", $"{line}, for {string.Join(" and ", sources)}", gil > 0 ? $"{count} to buy, about {Gil.Short(gil)} gil" : line);
    }

    /// <summary>Gets the words for the Address Book, such as "Three homes and venues to visit".</summary>
    /// <param name="saved">The houses in it.</param>
    public static HeaderWords AddressBook(int saved)
    {
        var line = saved switch
        {
            0 => "Friends' homes and venues, once you save them",
            1 => "One home or venue to visit",
            _ => $"{Capital(Spelled(saved))} homes and venues to visit",
        };
        return new HeaderWords("Address Book", line, saved == 0 ? "Nothing saved yet" : line);
    }

    /// <summary>Gets the words for everything the player owns, such as "1,204 pieces of 186 kinds, on five characters and seven retainers".</summary>
    /// <param name="pieces">The pieces.</param>
    /// <param name="kinds">The different furnishings among them.</param>
    /// <param name="characters">The characters who carry some.</param>
    /// <param name="retainers">The retainers who keep some.</param>
    public static HeaderWords Owned(int pieces, int kinds, int characters, int retainers)
    {
        if (pieces <= 0)
        {
            return new HeaderWords("Everything you own", "Counted as you open bags, retainers and storerooms", "Nothing seen yet");
        }

        var (all, different) = (Counted(pieces, "piece"), Counted(kinds, "kind"));
        var holders = string.Join(" and ", new[] { (characters, "character"), (retainers, "retainer") }.Where(h => h.Item1 > 0).Select(h => SpelledCount(h.Item1, h.Item2)));
        return new HeaderWords("Everything you own", $"{all} of {different}{(holders.Length > 0 ? $", on {holders}" : string.Empty)}", $"{all}, {different}");
    }

    /// <summary>Gets a small number as a word, and a larger one in digits.</summary>
    public static string Spelled(int number) =>
        number >= 0 && number < Numbers.Length ? Numbers[number] : number.ToString("N0", CultureInfo.InvariantCulture);

    private static string SpelledCount(int number, string what) => $"{Spelled(number)} {what}{(number == 1 ? string.Empty : "s")}";

    /// <summary>Gets a number with what it counts, such as "1 crop" or "1,204 pieces".</summary>
    public static string Counted(int number, string what) => $"{number.ToString("N0", CultureInfo.InvariantCulture)} {what}{(number == 1 ? string.Empty : "s")}";

    /// <summary>Gets words with a capital at their start. No words stay none: a reminder can be about nothing.</summary>
    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
