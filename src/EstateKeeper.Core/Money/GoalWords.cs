using System.Globalization;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Money;

/// <summary>The words on House Hunt's Plan about the goals and the gil for them.</summary>
public static class GoalWords
{
    /// <summary>Gets the word at the end of a goal's line, such as "Ready" or "1.5M to go".</summary>
    public static StatusText State(GoalStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        return stand.State switch
        {
            GoalState.Ready => new("Ready", Tone.Good),
            GoalState.Won => new("Won", Tone.Good),
            GoalState.ToGo => new($"{Gil.Short(stand.ToGo)} to go", Tone.Attention),
            GoalState.ToCollect => new($"{Gil.Short(stand.ToCollect)} refund to collect", Tone.Attention, Short: $"{Gil.Short(stand.ToCollect)} refund"),
            GoalState.InDraw => new("In the lottery", Tone.Pending),
            GoalState.Paused => new("Paused", Tone.Plain),
            GoalState.Done => new("Done", Tone.Good),
            _ => new("Archived", Tone.Plain),
        };
    }

    /// <summary>
    /// Gets the line under a goal: what it needs, or else what there is towards it, such as "Needs 4.1M: a 3.2M plot, 450,000
    /// permit" or "Needs 3.9M, and 2.4M is left after the two goals above".
    /// </summary>
    public static string Note(GoalStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        var total = Gil.Short(stand.Cost.Total);
        if (stand.Win is { } win)
        {
            var place = $"{stand.Winner?.Name.Split(' ')[0] ?? "Somebody"} won {HousingInfo.PlainAddress(win.District, win.Ward, win.Plot)}";
            return stand.Cost.Total == 0 ? place : $"{place}. It still needs {Listed([.. Extras(stand, "the ")])}";
        }

        if (stand.State == GoalState.ToGo && stand.NothingRead)
        {
            return $"Needs {total}, and {(stand.Payer is { } payer ? $"{First(payer)}'s" : "your")} gil hasn't been read yet";
        }

        if (stand.Goal.IsActive && stand.InDraw + stand.ToCollect > 0)
        {
            return stand.InDraw > 0 ? $"Needs {total}, and {Gil.Short(stand.InDraw)} of it is in the lottery" : $"Needs {total}, and {Gil.Short(stand.ToCollect)} of it waits at the placard";
        }

        if (stand.State == GoalState.ToGo && stand.Above > 0)
        {
            var above = !stand.AfterAllAbove ? "your other goals" : stand.Above == 1 ? "the goal above" : $"the {HeaderWords.Spelled(stand.Above)} goals above";
            return $"Needs {total}, and {(stand.Have > 0 ? Gil.Short(stand.Have) : "nothing")} is left after {above}";
        }

        return stand.State == GoalState.ToGo && stand.Have > 0
            ? $"Needs {total}, and {(stand.Payer is { } one ? First(one) : "you")} can spend {Gil.Short(stand.Have)}"
            : Needs(stand);
    }

    /// <summary>Gets what a goal costs, such as "Needs 15.5M: a 16M plot, less 495,000 back for the old one".</summary>
    public static string Needs(GoalStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        var cost = stand.Cost;
        var price = Gil.Short(cost.Plot);
        var extras = Extras(stand, string.Empty).ToList();
        if (cost.Back == 0 && extras.Count == 0)
        {
            return stand.Goal.IsHouse ? $"Needs {Article(price)} {price} plot" : IsApartment(stand.Goal) ? $"Needs {price} for an apartment" : $"Needs {price}";
        }

        var plot = stand.Goal.IsHouse ? $"{Article(price)} {price} plot" : IsApartment(stand.Goal) ? $"{Article(price)} {price} apartment" : $"{price} to buy it";
        return $"Needs {Gil.Short(cost.Total)}: {string.Join(", ", [plot, .. cost.Back > 0 ? [$"less {Gil.Short(cost.Back)} back for the old one"] : Array.Empty<string>(), .. extras])}";
    }

    /// <summary>Gets what there is to do for a goal, in a sentence or two; empty when there's nothing to say.</summary>
    /// <param name="stand">Where the goal stands.</param>
    /// <param name="state">The lottery now.</param>
    /// <param name="zone">The player's time zone.</param>
    public static string Advice(GoalStand stand, LotteryState state, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(stand);
        ArgumentNullException.ThrowIfNull(state);
        string Day(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, zone).ToString("ddd d MMM 'at' h:mm tt", CultureInfo.InvariantCulture);
        return GoalNextStep.For(stand, state.Phase) switch
        {
            NextStepKind.FinishEarlierStep => $"{stand.Earlier!.Name} comes first.",
            NextStepKind.EnterNow => $"The gil is there. Entries close {Day(state.Cycle.ResultsStartAt)}.",
            NextStepKind.WaitForEntries => $"The gil is there. Entries open {Day(state.Cycle.EndsAt)}.",
            NextStepKind.WaitForDraw => state.Phase == LotteryPhase.Entry
                ? $"The deposit is in the lottery. Results are out {Day(state.Cycle.ResultsStartAt)}."
                : "The deposit is in the lottery, and results are out. Look at the placard.",
            NextStepKind.CollectRefunds => $"Collect {Gil.Short(stand.ToCollect)} at the placard, and the gil is there.",
            NextStepKind.BuyApartment => "The gil is there. Every apartment building sells them for the same price.",
            NextStepKind.FinishGoal => "The plot is won, and there's gil for the rest.",
            NextStepKind.SaveGil when GoalPace.DaysToGo(stand.Goal.Progress, stand.ToGo, state.At) is { } days =>
                $"At the pace of your last 30 days, that takes {(days == 1 ? "another day" : $"about {days.ToString("N0", CultureInfo.InvariantCulture)} days")}.",
            _ => string.Empty,
        };
    }

    /// <summary>Gets how many plots there are for a goal, such as "7 open plots fit this goal, and 2 more are expected.".</summary>
    /// <param name="open">Those taking entries now.</param>
    /// <param name="expected">Those expected in the next lottery.</param>
    /// <param name="phase">The lottery period.</param>
    public static string Plots(int open, int expected, LotteryPhase phase)
    {
        static string Count(int plots, string kind) => $"{plots.ToString("N0", CultureInfo.InvariantCulture)} {kind}{(plots == 1 ? "plot" : "plots")}";
        if (phase != LotteryPhase.Entry)
        {
            return expected == 0 ? "No plot that fits this goal is expected in the next lottery yet." : $"{Count(expected, string.Empty)} for this goal {(expected == 1 ? "is" : "are")} expected in the next lottery.";
        }

        var now = open == 0 ? "No open plot fits this goal right now" : $"{Count(open, "open ")} {(open == 1 ? "fits" : "fit")} this goal";
        return expected == 0 ? $"{now}." : $"{now}, and {expected.ToString("N0", CultureInfo.InvariantCulture)} {(open == 0 ? string.Empty : "more ")}{(expected == 1 ? "is" : "are")} expected next time.";
    }

    /// <summary>Gets whose gil isn't counted for a goal because it was never read, or nothing when it's all known.</summary>
    public static string Unread(GoalStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        return stand.Unread.Count switch
        {
            0 => string.Empty,
            <= 3 => $"{Listed([.. stand.Unread.Select(c => $"{First(c)}'s")])} gil isn't counted, because it hasn't been read yet. Log in there once.",
            var many => $"The gil of {many.ToString(CultureInfo.InvariantCulture)} characters isn't counted, because it hasn't been read yet. Log in there once.",
        };
    }

    /// <summary>Gets whose gil it is, such as "Kai, Rho and Ari" or "Your 8 characters".</summary>
    /// <param name="purses">The gil of each character. Those it was never read of aren't named.</param>
    public static string Holders(IReadOnlyList<Purse> purses)
    {
        ArgumentNullException.ThrowIfNull(purses);
        var known = purses.Where(p => p.Seen is not null).Select(p => First(p.Character)).ToList();
        return known.Count switch
        {
            0 => "Your characters",
            <= 3 => Listed(known),
            var many => $"Your {many.ToString(CultureInfo.InvariantCulture)} characters",
        };
    }

    /// <summary>Gets whose deposits wait for the draw, such as "Rho's deposit, back if Rho loses".</summary>
    /// <param name="entries">The entries.</param>
    /// <param name="characters">The player's characters.</param>
    /// <param name="drawn">Whether results are out.</param>
    public static string InDraw(IReadOnlyList<LotteryEntry> entries, IReadOnlyList<TrackedCharacter> characters, bool drawn)
    {
        var (whose, names) = Whose(entries, characters);
        return names is [var one]
            ? $"{whose}, back if {one} {(drawn ? "didn't win" : "loses")}"
            : $"{whose}, back if they {(drawn ? "didn't win" : "lose")}";
    }

    /// <summary>Gets whose deposits wait at the placard, such as "Rho's deposit, until 28 Mar".</summary>
    /// <param name="entries">The entries.</param>
    /// <param name="characters">The player's characters.</param>
    /// <param name="until">Gets when a deposit can no longer be collected.</param>
    /// <param name="zone">The player's time zone.</param>
    public static string ToCollect(IReadOnlyList<LotteryEntry> entries, IReadOnlyList<TrackedCharacter> characters, Func<LotteryEntry, DateTimeOffset> until, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(until);
        var (whose, _) = Whose(entries, characters);
        var days = entries.Select(until).Distinct().Order().ToList();
        return days.Count == 0 ? whose
            : $"{whose}, {(days.Count > 1 ? "the first " : string.Empty)}until {TimeZoneInfo.ConvertTime(days[0], zone).ToString("d MMM", CultureInfo.InvariantCulture)}";
    }

    /// <summary>Gets a few names or parts as a list, such as "Kai, Rho and Ari".</summary>
    public static string Listed(IReadOnlyList<string> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return parts.Count switch
        {
            0 => string.Empty,
            1 => parts[0],
            _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
        };
    }

    private static (string Whose, IReadOnlyList<string> Names) Whose(IReadOnlyList<LotteryEntry> entries, IReadOnlyList<TrackedCharacter> characters)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(characters);
        var names = entries.Select(e => characters.FirstOrDefault(c => c.ContentId == e.CharacterId)).OfType<TrackedCharacter>().Select(First).Distinct().ToList();
        var whose = names.Count is 1 or 2 && names.Count == entries.Count
            ? $"{Listed([.. names.Select(n => $"{n}'s")])} {(names.Count == 1 ? "deposit" : "deposits")}"
            : $"{entries.Count.ToString(CultureInfo.InvariantCulture)} {(entries.Count == 1 ? "deposit" : "deposits")}";
        return (whose, names);
    }

    // What a goal needs besides its plot.
    private static IEnumerable<string> Extras(GoalStand stand, string the)
    {
        var cost = stand.Cost;
        if (cost.Permit > 0)
        {
            yield return $"{the}{Gil.Short(cost.Permit)} permit";
        }

        if (cost.Furnishing > 0)
        {
            yield return $"{Gil.Short(cost.Furnishing)} to furnish";
        }

        if (cost.Other > 0)
        {
            var lines = stand.Goal.Lines.Where(l => !GoalPathMath.IsPermit(l) && l.Amount > 0).ToList();
            yield return lines is [var only] ? $"{Gil.Short(cost.Other)} for {only.Title}" : $"{Gil.Short(cost.Other)} in other costs";
        }
    }

    private static bool IsApartment(Budget goal) => !goal.IsHouse && goal.GoalGil == HousingCosts.Apartment;

    // "an 18M plot", "an 8M plot", "a 16M plot".
    private static string Article(string amount) =>
        amount.StartsWith('8') || amount.Split('.', ',', 'M', 'B')[0] is "11" or "18" ? "an" : "a";

    private static string First(TrackedCharacter character) => character.Name.Split(' ')[0];
}
