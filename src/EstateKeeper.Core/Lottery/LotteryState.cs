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
}
