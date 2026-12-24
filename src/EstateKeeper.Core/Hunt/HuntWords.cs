using System.Globalization;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>What a character's status means for the player, which decides its colour.</summary>
public enum HuntTone
{
    /// <summary>There's nothing to do about it.</summary>
    Plain,

    /// <summary>The next thing to do.</summary>
    Next,

    /// <summary>Done.</summary>
    Done,

    /// <summary>Something is missing, and the player has to see to it.</summary>
    Ask,

    /// <summary>It's lost.</summary>
    Stop,

    /// <summary>An estimate, which nobody has seen yet.</summary>
    Guess,
}

/// <summary>The words on House Hunt's first page. An amount has a <see cref="Gil.Coin"/> after it.</summary>
public static class HuntWords
{
    /// <summary>Gets the few words beside a character's name, such as "playing now" or "entered, number 4".</summary>
    /// <param name="row">The character.</param>
    /// <param name="brief">Whether there's little room for them, so that "entered" has to do.</param>
    public static (string Text, HuntTone Tone) Status(HuntRow row, bool brief = false)
    {
        ArgumentNullException.ThrowIfNull(row);
        var (text, shorter, tone) = row.Step switch
        {
            HuntStep.NoPlot when row is { Plot: null, News: PlotNews.Known } => ("nothing fits right now", "nothing fits", HuntTone.Ask),
            HuntStep.NoPlot => ("no plot chosen", "no plot", HuntTone.Ask),
            HuntStep.ToEnter when row is { Plot.Live: null, News: PlotNews.Known } => ("needs another plot", "no plot", HuntTone.Ask),
            HuntStep.ToEnter when row.Short > 0 => ($"needs {Gil.Coined(row.Short)} more", "needs gil", HuntTone.Ask),
            HuntStep.ToEnter when row.Collect > 0 => ($"collect {Gil.Coined(row.Collect)} first", "collect gil", HuntTone.Ask),
            HuntStep.ToEnter when row.Playing => ("playing now", "playing", HuntTone.Next),
            HuntStep.ToEnter when row.Elsewhere => ("on another world", "elsewhere", HuntTone.Ask),
            HuntStep.ToEnter => ("not entered yet", "not entered", HuntTone.Ask),
            HuntStep.Entered when row.Entry?.LotteryNumber is { } number => ($"entered, number {number.ToString(CultureInfo.InvariantCulture)}", "entered", HuntTone.Done),
            HuntStep.Entered => ("entered", "entered", HuntTone.Done),
            HuntStep.ToCheck or HuntStep.ToRecord => ("result not checked", "not checked", HuntTone.Ask),
            HuntStep.Won => ("won", "won", HuntTone.Next),
            HuntStep.ClaimOver => ("won, claim not seen", "won", HuntTone.Ask),
            HuntStep.Claimed => ("claimed", "claimed", HuntTone.Done),
            HuntStep.NotClaimed => ("not claimed in time", "not claimed", HuntTone.Stop),
            HuntStep.RefundGone => ("not collected in time", "not collected", HuntTone.Stop),
            _ => ("not won", "not won", HuntTone.Plain),
        };
        return (brief ? shorter : text, tone);
    }

    /// <summary>Gets what a character's row says when there is no plot for them to enter for.</summary>
    /// <param name="row">The character.</param>
    /// <param name="forGoal">Whether they enter for a goal; without one only plots for a house of their own count.</param>
    public static string NoPlot(HuntRow row, bool forGoal)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Unknown(row.News, row.World) ?? (forGoal ? "Nothing for sale fits this goal" : "No personal plot is for sale");
    }

    /// <summary>Gets that in a sentence or two, with what comes next.</summary>
    /// <param name="row">The character.</param>
    /// <param name="forGoal">Whether they enter for a goal; without one only plots for a house of their own count.</param>
    public static string NoPlotYet(HuntRow row, bool forGoal) => $"{NoPlot(row, forGoal)}. " + row.News switch
    {
        PlotNews.Awaited => $"The plots on {row.World} show here as soon as they arrive.",
        PlotNews.NotWatched => "Add it in Settings to see its plots here.",
        _ => "New plots show here as soon as someone sees them.",
    };

    /// <summary>Gets why nothing can be said about the plots on a world, or null when they are known.</summary>
    /// <param name="news">Whether they are known.</param>
    /// <param name="world">The world.</param>
    public static string? Unknown(PlotNews news, string world) => news switch
    {
        PlotNews.Awaited => "Waiting for PaissaDB",
        PlotNews.NotWatched => $"{world} isn't watched",
        _ => null,
    };

    /// <summary>Gets the tags beside a plot's address, such as "Kai and Rho entered" or "Best for Ari", the firmest first.</summary>
    /// <param name="on">The characters tied to the plot.</param>
    public static IReadOnlyList<(string Text, HuntTone Tone)> Tags(IReadOnlyList<PlotEntrant> on)
    {
        ArgumentNullException.ThrowIfNull(on);
        return [.. on.GroupBy(e => e.Tie).OrderBy(g => g.Key).Select(g => (g.Key, g.Count()) switch
        {
            (PlotTie.Won, _) => ($"{Names(on, g.Key)} won", HuntTone.Next),
            (PlotTie.Entered, _) => ($"{Names(on, g.Key)} entered", HuntTone.Done),
            (PlotTie.Chosen, > 2 and var many) => ($"{Figure(many)} enter here", HuntTone.Next),
            (PlotTie.Chosen, _) => ($"{Names(on, g.Key)}'s choice", HuntTone.Next),
            (_, > 2 and var many) => ($"Best for {Figure(many)} of you", HuntTone.Ask),
            _ => ($"Best for {Names(on, g.Key)}", HuntTone.Ask),
        })];
    }

    /// <summary>Gets the words beside a plot's Travel button, such as "Kai enters here" or "Rho entered", or null when nobody does.</summary>
    /// <param name="on">The characters tied to the plot.</param>
    public static (string Text, HuntTone Tone)? Enters(IReadOnlyList<PlotEntrant> on)
    {
        ArgumentNullException.ThrowIfNull(on);
        int Count(PlotTie tie) => on.Count(e => e.Tie == tie);
        var chosen = Count(PlotTie.Chosen);
        return (Count(PlotTie.Won), Count(PlotTie.Entered)) switch
        {
            (> 0, _) => ($"{Names(on, PlotTie.Won)} won", HuntTone.Next),
            (_, > 0) when chosen > 0 => ($"{Names(on, PlotTie.Entered)} entered, {Names(on, PlotTie.Chosen)} {(chosen == 1 ? "enters" : "enter")} too", HuntTone.Next),
            (_, > 0) => ($"{Names(on, PlotTie.Entered)} entered", HuntTone.Done),
            _ when chosen > 0 => ($"{Names(on, PlotTie.Chosen)} {(chosen == 1 ? "enters" : "enter")} here", HuntTone.Next),
            _ => null,
        };
    }

    /// <summary>Gets the few words beside a character in the list of who enters for a plot, such as "enters here" or "entered at Mist, W14 P7".</summary>
    /// <param name="who">The character.</param>
    public static (string Text, HuntTone Tone) Stand(EntrantOption who)
    {
        ArgumentNullException.ThrowIfNull(who);
        var there = who.Elsewhere is { } plot ? HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Number) : string.Empty;
        return who.Stand switch
        {
            EntrantStand.Entered => (who.Number is { } number ? $"entered, number {Figure(number)}" : "entered", HuntTone.Done),
            EntrantStand.EnteredElsewhere => ($"entered at {there}", HuntTone.Plain),
            _ when who.Short > 0 => ($"needs {Gil.Coined(who.Short)} more", HuntTone.Ask),
            _ when who.Collect > 0 => ($"collect {Gil.Coined(who.Collect)} first", HuntTone.Ask),
            EntrantStand.Chosen => ("enters here", HuntTone.Next),
            EntrantStand.ChosenElsewhere => ($"enters at {there}", HuntTone.Plain),
            _ => (who.Playing ? "playing now" : "no plot yet", HuntTone.Plain),
        };
    }

    /// <summary>Gets what is left to do about an entry once results are out, in a sentence or two.</summary>
    public static string ToDo(HuntRow row, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(row);
        var deposit = Gil.Coined(row.Entry?.Deposit ?? 0);
        return row.Step switch
        {
            HuntStep.Won => $"Claim it at the placard. Miss it and you lose the plot and {Gil.Coined(FeeOf(row))}.",
            HuntStep.NotWon => $"Collect {deposit} back at the placard, any time before {Day(row, zone)}.",
            HuntStep.ToCheck => "Look at the placard and EstateKeeper reads the result.",
            HuntStep.ToRecord => "That lottery is over. Look at the placard, or say how it went yourself.",
            HuntStep.ClaimOver => "The time to claim it is over, and EstateKeeper didn't see it claimed. Say how it went.",
            HuntStep.Claimed => "It's yours, and it's in Homes now.",
            HuntStep.NotClaimed => $"The time to claim it ran out, and {Gil.Coined(FeeOf(row))} went with it.",
            HuntStep.Refunded => $"The {deposit} is back with {row.First}.",
            HuntStep.RefundGone => $"The 90 days for the {deposit} are over.",
            _ => string.Empty,
        };
    }

    /// <summary>Gets what is left to do about an entry once results are out, in a few words for a row.</summary>
    public static string ToDoShort(HuntRow row, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Step switch
        {
            HuntStep.Won => $"Claim by {Day(row, zone)}",
            HuntStep.NotWon => $"Collect {Gil.Coined(row.Entry?.Deposit ?? 0)} by {Day(row, zone)}",
            HuntStep.ToCheck => "Look at the placard",
            HuntStep.ToRecord or HuntStep.ClaimOver => "Say how it went",
            HuntStep.Claimed => "In Homes now",
            _ => string.Empty,
        };
    }

    /// <summary>Gets how an entry of an earlier lottery went, such as "Not won".</summary>
    /// <param name="result">Its result.</param>
    public static (string Text, HuntTone Tone) Past(DrawResult result) => result switch
    {
        DrawResult.Won => ("Won", HuntTone.Done),
        DrawResult.NotWon => ("Not won", HuntTone.Plain),
        _ => ("Result not checked", HuntTone.Ask),
    };

    /// <summary>Gets what became of the deposit of an entry of an earlier lottery, such as "To collect".</summary>
    /// <param name="state">Where the deposit is.</param>
    public static (string Text, HuntTone Tone) Past(DepositState state) => state switch
    {
        DepositState.ClaimDue => ("Claim not seen", HuntTone.Ask),
        DepositState.PaidForPlot => ("Paid for the plot", HuntTone.Plain),
        DepositState.HalfKept => ("Half kept as a fee", HuntTone.Stop),
        DepositState.RefundDue => ("To collect", HuntTone.Ask),
        DepositState.Refunded => ("Collected", HuntTone.Done),
        DepositState.RefundExpired => ("Not collected in time", HuntTone.Stop),
        _ => ("Depends on the result", HuntTone.Plain),
    };

    /// <summary>Gets what a win that isn't claimed costs: half its deposit.</summary>
    public static long FeeOf(HuntRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (long)Math.Round((row.Entry?.Deposit ?? 0) * LotteryStrategy.FeeShare);
    }

    /// <summary>Gets the line at the end of a goal's heading, such as "1 of 2 entered, 18% that one of you wins" or "Kai won it".</summary>
    /// <param name="group">The goal and its characters.</param>
    /// <param name="together">The chance that at least one of them wins (see <see cref="Together"/>), or null.</param>
    /// <param name="brief">Whether there's only room for a few words.</param>
    public static string Note(HuntGroup group, double? together, bool brief)
    {
        ArgumentNullException.ThrowIfNull(group);
        var rows = group.Rows;
        if (rows.Count == 0)
        {
            return "nobody enters yet";
        }

        if (rows.Any(r => r.Step is not (HuntStep.NoPlot or HuntStep.ToEnter or HuntStep.Entered)))
        {
            return Result(rows, brief);
        }

        var entered = rows.Count(r => r.Step == HuntStep.Entered);
        var count = entered == 0 ? "not entered yet"
            : entered < rows.Count ? $"{entered} of {rows.Count} entered"
            : rows.Count switch { 1 => "entered", 2 => "both entered", var all => $"all {all} entered" };
        if (together is not { } chance)
        {
            return count;
        }

        var percent = OddsFormat.Percent(chance);
        return brief ? $"{percent} together" : $"{count}, {percent} that one of {(rows.Any(r => r.Playing) ? "you" : "them")} wins";
    }

    /// <summary>
    /// Gets the chance that at least one of a goal's characters wins, once two or more have entered or chosen a plot; null
    /// while one of their chances isn't known.
    /// </summary>
    /// <param name="group">The goal and its characters.</param>
    /// <param name="chance">Gets the chance that one of the player's entries on a plot wins it, for all of them together.</param>
    public static double? Together(HuntGroup group, Func<HuntPlot, double?> chance)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(chance);
        var sure = group.Rows.Where(r => r.Step is HuntStep.ToEnter or HuntStep.Entered && r.Plot is not null).ToList();
        if (sure.Count < 2)
        {
            return null;
        }

        var plots = sure.Select(r => r.Plot!).DistinctBy(p => p.Key).Select(chance).ToList();
        return plots.Any(p => p is null) ? null : LotteryOdds.AtLeastOne(plots.Select(p => p!.Value));
    }

    // One or two first names, or how many there are.
    private static string Names(IReadOnlyList<PlotEntrant> on, PlotTie tie)
    {
        var names = on.Where(e => e.Tie == tie).Select(e => e.First).ToList();
        return names.Count switch { 1 => names[0], 2 => $"{names[0]} and {names[1]}", var many => Figure(many) };
    }

    private static string Figure(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Result(IReadOnlyList<HuntRow> rows, bool brief)
    {
        var winners = rows.Where(r => r.Step is HuntStep.Won or HuntStep.ClaimOver or HuntStep.Claimed or HuntStep.NotClaimed).Select(r => r.First).ToList();
        if (winners.Count > 0)
        {
            return winners.Count == 1 ? $"{winners[0]} won it" : $"{string.Join(", ", winners.Take(winners.Count - 1))} and {winners[^1]} won";
        }

        var open = rows.Count(r => r.Step is HuntStep.ToCheck or HuntStep.ToRecord);
        return open == 0 ? rows.Count == 1 ? "not won" : "nobody won"
            : open < rows.Count ? $"{rows.Count - open} of {rows.Count} checked"
            : brief ? "not checked"
            : rows.Count == 1 ? "result not checked" : "results not checked";
    }

    private static string Day(HuntRow row, TimeZoneInfo zone) =>
        row.DueAt is { } at ? TimeZoneInfo.ConvertTime(at, zone).ToString("ddd d MMM", CultureInfo.InvariantCulture) : "the end";
}
