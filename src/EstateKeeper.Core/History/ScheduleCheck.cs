using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.History;

/// <summary>
/// Spots a lottery schedule that has moved (for example after long maintenance): when several plots seen in the
/// current period agree on a phase end that differs from the schedule, it suggests the new entry-period start.
/// </summary>
public static class ScheduleCheck
{
    /// <summary>Plots that must agree before the schedule is moved.</summary>
    public const int Agreeing = 5;

    /// <summary>Suggests a new entry-period start, or null when the schedule looks right or the evidence is thin.</summary>
    public static (LotteryPhase Phase, DateTimeOffset EndsAt)? Suggest(IEnumerable<LivePlot> plots, LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plots);
        ArgumentNullException.ThrowIfNull(clock);
        var votes = plots
            .Where(p => p.IsLottery && p.PhaseUntil is not null && p.Phase is LottoPhase.Entry or LottoPhase.Results)
            .Where(p => p.LastUpdated <= now && now - p.LastUpdated < TimeSpan.FromDays(1) && p.PhaseUntil!.Value > now)
            .Select(p => (Phase: p.Phase == LottoPhase.Entry ? LotteryPhase.Entry : LotteryPhase.Results, EndsAt: RoundToMinute(p.PhaseUntil!.Value)))
            .GroupBy(v => v)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();
        if (votes is null || votes.Count() < Agreeing)
        {
            return null;
        }

        var state = clock.StateAt(now);
        var (phase, endsAt) = votes.Key;
        var differs = phase != state.Phase || (endsAt - state.PhaseEndsAt).Duration() > ObservationCheck.ScheduleTolerance;
        return differs ? (phase, endsAt) : null;
    }

    private static DateTimeOffset RoundToMinute(DateTimeOffset t) =>
        new(t.UtcTicks - (t.UtcTicks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
}
