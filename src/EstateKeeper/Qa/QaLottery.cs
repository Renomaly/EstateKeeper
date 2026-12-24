// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Text.Json;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Qa;

/// <summary>
/// Lets a test reach either half of the lottery on any day. Time itself can't move, so the schedule, the recorded
/// entries and the plots picked for them move back by the same amount instead, which is the same thing to everything that
/// compares them with now. The first move sets the QA store's own schedule, entries and picked plots aside, so a test
/// starts with none, and <see cref="PutBack"/> brings them back, so what a test records in between is gone afterwards.
/// Other saved data, such as entry counts, stays where it is.
/// </summary>
internal sealed class QaLottery(LotteryClock clock, List<LotteryEntry> entries, List<PlotChoice> choices)
{
    /// <summary>How long is left of a phase just moved to.</summary>
    public static readonly TimeSpan Left = TimeSpan.FromHours(24);

    private (DateTimeOffset Anchor, string Entries, string Choices)? setAside;

    /// <summary>Gets a value indicating whether the schedule, entries and picked plots are a test's.</summary>
    public bool Moved => setAside is not null;

    /// <summary>Moves on to a phase, with <see cref="Left"/> to go. Stays put when it is that phase already.</summary>
    /// <param name="phase">"entry" or "results"; the next one from now, so a test can follow an entry to its result.</param>
    /// <param name="now">The time.</param>
    /// <returns>Why not, or null.</returns>
    public string? MoveTo(string? phase, DateTimeOffset now)
    {
        LotteryPhase? wanted = phase switch { "entry" => LotteryPhase.Entry, "results" => LotteryPhase.Results, _ => null };
        if (wanted is null)
        {
            return "say entry or results";
        }

        if (setAside is null)
        {
            setAside = (clock.Anchor, JsonSerializer.Serialize(entries), JsonSerializer.Serialize(choices));
            entries.Clear();
            choices.Clear();
        }

        var state = clock.StateAt(now);
        if (state.Phase == wanted)
        {
            return null;
        }

        var cycle = clock.CycleAt(state.PhaseEndsAt);
        var by = (wanted == LotteryPhase.Entry ? cycle.ResultsStartAt : cycle.EndsAt) - Left - now;
        clock.Observe(LotteryPhase.Entry, cycle.EntryStartsAt - by + clock.Rules.EntryLength);
        foreach (var entry in entries)
        {
            entry.CycleStart -= by;
            entry.RecordedAt -= by;
        }

        foreach (var choice in choices)
        {
            choice.CycleStart -= by;
            choice.ChosenAt -= by;
        }

        return null;
    }

    /// <summary>Brings back the schedule, entries and picked plots from before the first move.</summary>
    /// <returns>Whether there was anything to bring back.</returns>
    public bool PutBack()
    {
        if (setAside is not { } before)
        {
            return false;
        }

        setAside = null;
        clock.Observe(LotteryPhase.Entry, before.Anchor + clock.Rules.EntryLength);
        entries.Clear();
        entries.AddRange(JsonSerializer.Deserialize<List<LotteryEntry>>(before.Entries)!);
        choices.Clear();
        choices.AddRange(JsonSerializer.Deserialize<List<PlotChoice>>(before.Choices)!);
        return true;
    }
}
#endif
