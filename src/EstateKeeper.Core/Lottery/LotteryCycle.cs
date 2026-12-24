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

    /// <summary>
    /// Gets when an entry was made, going by when it was recorded. One added by hand once entries had closed was made at some
    /// time before that. The last count was most likely taken after it, so it counts as made on the first day.
    /// </summary>
    public DateTimeOffset MadeAt(DateTimeOffset recordedAt) =>
        recordedAt < ResultsStartAt ? recordedAt : EntryStartsAt;

    /// <summary>Returns true when <paramref name="instant"/> falls inside this cycle.</summary>
    public bool Contains(DateTimeOffset instant) => instant >= EntryStartsAt && instant < EndsAt;
}
