using EstateKeeper.Core.History;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Lottery;

/// <summary>A lottery schedule move.</summary>
/// <param name="From">When the current period started by the old schedule.</param>
/// <param name="To">When it starts by the new one.</param>
/// <param name="Entries">The player's entries that moved with it.</param>
public sealed record ScheduleMoved(DateTimeOffset From, DateTimeOffset To, int Entries);

/// <summary>
/// Moves the lottery schedule. Entries, odds assumptions, alert states and counts are filed under their period's start,
/// so when the schedule moves, everything filed under the current period is filed under its new start in the same step.
/// Otherwise this period's entries would look like an earlier period's. Earlier periods keep the start they had.
/// </summary>
public static class ScheduleMove
{
    /// <summary>
    /// Corrects <paramref name="clock"/> from an observed phase end and moves the current period's saved data along.
    /// Returns null when the schedule didn't move.
    /// </summary>
    public static ScheduleMoved? Observe(EstateData data, LotteryHistory history, LotteryClock clock, LotteryPhase phase, DateTimeOffset phaseEndsAt, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        var before = new LotteryClock(clock.Anchor, clock.Rules);
        if (!clock.Observe(phase, phaseEndsAt))
        {
            return null;
        }

        // The old period nearest the new one, not the one containing now: close to a boundary the old schedule may
        // already be in the next period.
        var to = clock.CycleAt(now).EntryStartsAt;
        var old = before.CycleAt(to);
        var from = to - old.EntryStartsAt <= old.EndsAt - to ? old.EntryStartsAt : old.EndsAt;

        var entries = 0;
        foreach (var entry in data.Entries.Where(e => e.CycleStart == from))
        {
            entry.CycleStart = to;
            entries++;
        }

        foreach (var assumption in data.OddsAssumptions ?? [])
        {
            if (assumption.CycleStart == from)
            {
                assumption.CycleStart = to;
            }
        }

        foreach (var state in data.OpportunityAlerts ?? [])
        {
            if (state.CycleStart == from)
            {
                state.CycleStart = to;
            }
        }

        if (data.OpportunityPairsSent is { } pairs)
        {
            var (oldTag, newTag) = (Planning.OpportunityAlerts.CycleTag(from), Planning.OpportunityAlerts.CycleTag(to));
            for (var i = 0; i < pairs.Count; i++)
            {
                if (pairs[i].StartsWith(oldTag, StringComparison.Ordinal))
                {
                    pairs[i] = newTag + pairs[i][oldTag.Length..];
                }
            }
        }

        history.MovePeriod(from, to);
        history.RefreshOutcomes(clock, now);
        return new ScheduleMoved(from, to, entries);
    }
}
