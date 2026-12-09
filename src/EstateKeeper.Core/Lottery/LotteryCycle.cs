namespace EstateKeeper.Core.Lottery;

/// <summary>One lottery cycle: an entry period followed by a results period.</summary>
/// <param name="EntryStartsAt">When the entry period opens.</param>
/// <param name="ResultsStartAt">When entries close and the results period opens.</param>
/// <param name="EndsAt">When the results period closes and the next cycle begins.</param>
public readonly record struct LotteryCycle(DateTimeOffset EntryStartsAt, DateTimeOffset ResultsStartAt, DateTimeOffset EndsAt)
{
    /// <summary>Gets the phase that is active at <paramref name="instant"/>.</summary>
    public LotteryPhase PhaseAt(DateTimeOffset instant) =>
        instant < ResultsStartAt ? LotteryPhase.Entry : LotteryPhase.Results;

    /// <summary>Gets when the phase active at <paramref name="instant"/> ends.</summary>
    public DateTimeOffset PhaseEndsAt(DateTimeOffset instant) =>
        PhaseAt(instant) == LotteryPhase.Entry ? ResultsStartAt : EndsAt;

    /// <summary>Returns true when <paramref name="instant"/> falls inside this cycle.</summary>
    public bool Contains(DateTimeOffset instant) => instant >= EntryStartsAt && instant < EndsAt;
}
