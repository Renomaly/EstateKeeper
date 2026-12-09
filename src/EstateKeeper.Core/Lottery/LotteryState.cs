namespace EstateKeeper.Core.Lottery;

/// <summary>A snapshot of the lottery schedule at one instant.</summary>
/// <param name="Cycle">The cycle containing the instant.</param>
/// <param name="Phase">The active phase.</param>
/// <param name="PhaseEndsAt">When the active phase ends.</param>
/// <param name="At">The instant the snapshot describes.</param>
public sealed record LotteryState(LotteryCycle Cycle, LotteryPhase Phase, DateTimeOffset PhaseEndsAt, DateTimeOffset At)
{
    /// <summary>Gets the time left in the active phase.</summary>
    public TimeSpan Remaining => PhaseEndsAt - At;

    /// <summary>Gets when the active phase started.</summary>
    public DateTimeOffset PhaseStartedAt => Phase == LotteryPhase.Entry ? Cycle.EntryStartsAt : Cycle.ResultsStartAt;

    /// <summary>Gets how far through the active phase the snapshot is, from 0 to 1.</summary>
    public float Progress
    {
        get
        {
            var length = (PhaseEndsAt - PhaseStartedAt).Ticks;
            if (length <= 0)
            {
                return 1f;
            }

            return (float)Math.Clamp((double)(At - PhaseStartedAt).Ticks / length, 0d, 1d);
        }
    }
}
