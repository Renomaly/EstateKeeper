using System.Globalization;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>The words on House Hunt's first page. An amount has a <see cref="Gil.Coin"/> after it.</summary>
public static class HuntWords
{
    /// <summary>
    /// Gets where a character stands, for beside their name, such as "not entered yet, playing now" or "entered, number 4".
    /// An entry is on its way until the draw, so it isn't green yet, and a lottery someone else won is nobody's mistake, so
    /// it isn't red (Renomaly, 2026-12-24).
    /// </summary>
    /// <param name="row">The character.</param>
    public static StatusText Status(HuntRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        // There are days to enter, so that only needs the player's attention on the last one.
        var open = row.LastDay ? Tone.Attention : Tone.Plain;
        return row.Step switch
        {
            HuntStep.NoPlot when row is { Plot: null, News: PlotNews.Known } => new("nothing fits right now", Tone.Plain, Short: "nothing fits"),
            HuntStep.NoPlot => new("no plot chosen", row.Plot is null ? Tone.Plain : open, Short: "no plot"),
            HuntStep.ToEnter when row is { Plot.Live: null, News: PlotNews.Known } => new("needs another plot", Tone.Attention, Short: "no plot"),
            HuntStep.ToEnter when row.Short > 0 => new($"needs {Gil.Coined(row.Short)} more", Tone.Attention, Short: "needs gil"),
            HuntStep.ToEnter when row.Collect > 0 => new($"{Gil.Coined(row.Collect)} refund to collect first", Tone.Attention, Short: "refund to collect"),
            HuntStep.ToEnter => new("not entered yet" + (row.Playing ? ", playing now" : row.Elsewhere ? ", on another world" : string.Empty), open, Short: "not entered"),
            HuntStep.Entered when row.Entry?.LotteryNumber is { } number => new($"entered, number {Figure(number)}", Tone.Pending, Short: "entered"),
            HuntStep.Entered => new("entered", Tone.Pending),
            HuntStep.ToCheck or HuntStep.ToRecord => new("result not checked", Tone.Attention, Short: "not checked"),
            HuntStep.Won => new("won", Tone.Pick),
            HuntStep.ClaimOver => new("won, claim not seen", Tone.Attention, Short: "won"),
            HuntStep.Claimed => new("claimed", Tone.Good),
            HuntStep.NotClaimed => new("not claimed in time", Tone.Lost, Short: "not claimed"),
            HuntStep.RefundGone => new("refund not collected in time", Tone.Lost, Short: "not collected"),
            _ => new("not won", Tone.Plain),
        };
    }

    /// <summary>Gets what stands in the place of a button once there's nothing left to do for a character, or null while there is.</summary>
    /// <param name="step">Where they stand.</param>
    public static StatusText? Settled(HuntStep step) => step switch
    {
        HuntStep.Entered => new("Entered", Tone.Pending, "The entry is in. The result comes once entries have closed."),
        HuntStep.Claimed => new("Claimed", Tone.Good),
        HuntStep.Refunded => new("Refund collected", Tone.Good, Short: "Collected"),
        _ => null,
    };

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

    /// <summary>
    /// Gets the size and price of a character's plot, such as "Medium, 16M". One EstateKeeper suggests also says why it's
    /// that one: "Best medium plot left, 16M", "Favourite medium plot, 16M" or "Affordable medium plot, 16M".
    /// </summary>
    /// <param name="row">The character.</param>
    /// <param name="size">The plot's size.</param>
    /// <param name="price">The plot's price, or 0 when it isn't known.</param>
    /// <param name="brief">Whether there's only room for the size and price.</param>
    public static string About(HuntRow row, PlotSize size, long price, bool brief = false)
    {
        ArgumentNullException.ThrowIfNull(row);
        var small = size.ToString().ToLowerInvariant();
        var plot = !row.Suggested || brief ? size.ToString() : row.Reason switch
        {
            PickReason.Favourite => $"Favourite {small} plot",
            PickReason.Affordable => $"Affordable {small} plot",
            _ => $"Best {small} plot left",
        };
        return price > 0 ? $"{plot}, {Gil.Short(price)}" : plot;
    }

    /// <summary>Gets why nothing can be said about the plots on a world, or null when they are known.</summary>
    /// <param name="news">Whether they are known.</param>
    /// <param name="world">The world.</param>
    public static string? Unknown(PlotNews news, string world) => news switch
    {
        PlotNews.Awaited => "Waiting for PaissaDB",
        PlotNews.NotWatched => $"{world} isn't watched",
        _ => null,
    };

    /// <summary>
    /// Gets the tags beside a plot's address, such as "Kai and Rho entered" or "Best for Ari", the firmest first. The few
    /// plots the characters go for are the only ones in gold (Renomaly, 2026-12-24: "Be selective").
    /// </summary>
    /// <param name="on">The characters tied to the plot.</param>
    public static IReadOnlyList<(PlotTie Tie, StatusText Text)> Tags(IReadOnlyList<PlotEntrant> on)
    {
        ArgumentNullException.ThrowIfNull(on);
        return [.. on.GroupBy(e => e.Tie).OrderBy(g => g.Key).Select(g => (g.Key, (g.Key, g.Count()) switch
        {
            (PlotTie.Won, _) => new StatusText($"{Names(on, g.Key)} won", Tone.Pick, "They won the lottery for it."),
            (PlotTie.Entered, _) => new($"{Names(on, g.Key)} entered", Tone.Pending, "The entry is in."),
            (PlotTie.Chosen, > 2 and var many) => new($"{Figure(many)} enter here", Tone.Pick, "Picked, and still to enter."),
            (PlotTie.Chosen, _) => new($"{Names(on, g.Key)}'s choice", Tone.Pick, "Picked, and still to enter."),
            (_, > 2 and var many) => new($"Best for {Figure(many)} of you", Tone.Pick, "The best chance EstateKeeper sees right now. Nothing is picked yet."),
            _ => new($"Best for {Names(on, g.Key)}", Tone.Pick, "The best chance EstateKeeper sees right now. Nothing is picked yet."),
        }))];
    }

    /// <summary>Gets the words beside a plot's Travel button, such as "Kai enters here" or "Rho entered", or null when nobody does.</summary>
    /// <param name="on">The characters tied to the plot.</param>
    public static StatusText? Enters(IReadOnlyList<PlotEntrant> on)
    {
        ArgumentNullException.ThrowIfNull(on);
        int Count(PlotTie tie) => on.Count(e => e.Tie == tie);
        var chosen = Count(PlotTie.Chosen);
        return (Count(PlotTie.Won), Count(PlotTie.Entered)) switch
        {
            (> 0, _) => new($"{Names(on, PlotTie.Won)} won", Tone.Pick),
            (_, > 0) when chosen > 0 => new($"{Names(on, PlotTie.Entered)} entered, {Names(on, PlotTie.Chosen)} {(chosen == 1 ? "enters" : "enter")} too", Tone.Pick),
            (_, > 0) => new($"{Names(on, PlotTie.Entered)} entered", Tone.Pending),
            _ when chosen > 0 => new($"{Names(on, PlotTie.Chosen)} {(chosen == 1 ? "enters" : "enter")} here", Tone.Pick),
            _ => null,
        };
    }

    /// <summary>Gets the few words beside a character in the list of who enters for a plot, such as "enters here" or "entered at Mist, W14 P7".</summary>
    /// <param name="who">The character.</param>
    public static StatusText Stand(EntrantOption who)
    {
        ArgumentNullException.ThrowIfNull(who);
        var there = who.Elsewhere is { } plot ? HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Number) : string.Empty;
        return who.Stand switch
        {
            EntrantStand.Entered => new(who.Number is { } number ? $"entered, number {Figure(number)}" : "entered", Tone.Pending),
            EntrantStand.EnteredElsewhere => new($"entered at {there}", Tone.Plain),
            _ when who.Short > 0 => new($"needs {Gil.Coined(who.Short)} more", Tone.Attention),
            _ when who.Collect > 0 => new($"{Gil.Coined(who.Collect)} refund to collect first", Tone.Attention, Short: "refund to collect"),
            EntrantStand.Chosen => new("enters here", Tone.Pick),
            EntrantStand.ChosenElsewhere => new($"enters at {there}", Tone.Plain),
            _ => new(who.Playing ? "playing now" : "no plot yet", Tone.Plain),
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
    public static StatusText Past(DrawResult result) => result switch
    {
        DrawResult.Won => new("Won", Tone.Good),
        DrawResult.NotWon => new("Not won", Tone.Plain),
        _ => new("Result not checked", Tone.Attention),
    };

    /// <summary>
    /// Gets what became of the deposit of an entry of an earlier lottery, such as "Refund to collect". The short words are for
    /// under a heading that speaks of refunds already.
    /// </summary>
    /// <param name="state">Where the deposit is.</param>
    public static StatusText Past(DepositState state) => state switch
    {
        DepositState.ClaimDue => new("Claim not seen", Tone.Attention),
        DepositState.PaidForPlot => new("Paid for the plot", Tone.Plain),
        DepositState.HalfKept => new("Half kept as a fee", Tone.Lost),
        DepositState.RefundDue => new("Refund to collect", Tone.Attention),
        DepositState.Refunded => new("Refund collected", Tone.Good, Short: "Collected"),
        DepositState.RefundExpired => new("Refund not collected in time", Tone.Lost, Short: "Not collected in time"),
        _ => new("Depends on the result", Tone.Plain),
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
