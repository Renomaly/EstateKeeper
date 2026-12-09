namespace EstateKeeper.Core.Lottery;

/// <summary>
/// Computes lottery cycles from one known entry-period start (the anchor) and the phase lengths.
/// The anchor can be corrected from an observed phase end (from PaissaDB or a placard), so a
/// schedule shift after extended maintenance fixes itself instead of drifting.
/// </summary>
public sealed class LotteryClock
{
    /// <summary>
    /// An entry period that opened on 21 Aug 2026 at 14:59 UTC (7:59 AM PDT).
    /// The same 14:59 UTC boundary and 9-day rhythm also match the January 2024 schedule,
    /// so the cycle has held steady across daylight-saving changes.
    /// </summary>
    public static readonly DateTimeOffset DefaultAnchor = new(2026, 8, 21, 14, 59, 0, TimeSpan.Zero);

    private static readonly TimeSpan ReanchorTolerance = TimeSpan.FromMinutes(1);

    /// <summary>Initializes a new instance of the <see cref="LotteryClock"/> class.</summary>
    /// <param name="anchor">The start of any known entry period.</param>
    /// <param name="rules">Phase lengths; defaults to the live game's.</param>
    public LotteryClock(DateTimeOffset? anchor = null, LotteryRules? rules = null)
    {
        Rules = rules ?? LotteryRules.Default;
        if (Rules.EntryLength <= TimeSpan.Zero || Rules.ResultsLength <= TimeSpan.Zero)
        {
            throw new ArgumentException("Phase lengths must be positive.", nameof(rules));
        }

        Anchor = (anchor ?? DefaultAnchor).ToUniversalTime();
    }

    /// <summary>Gets the phase lengths in use.</summary>
    public LotteryRules Rules { get; }

    /// <summary>Gets the start of a known entry period, in UTC.</summary>
    public DateTimeOffset Anchor { get; private set; }

    /// <summary>Gets the cycle containing <paramref name="instant"/>.</summary>
    public LotteryCycle CycleAt(DateTimeOffset instant)
    {
        var cycleTicks = Rules.CycleLength.Ticks;
        var elapsed = (instant - Anchor).Ticks;

        // Floor division, so instants before the anchor land in earlier cycles.
        var index = elapsed / cycleTicks;
        if (elapsed % cycleTicks < 0)
        {
            index--;
        }

        return CycleStartingAt(Anchor + TimeSpan.FromTicks(index * cycleTicks));
    }

    /// <summary>Gets the schedule state at <paramref name="instant"/>.</summary>
    public LotteryState StateAt(DateTimeOffset instant)
    {
        var cycle = CycleAt(instant);
        return new LotteryState(cycle, cycle.PhaseAt(instant), cycle.PhaseEndsAt(instant), instant);
    }

    /// <summary>Lists <paramref name="count"/> consecutive cycles, starting with the one containing <paramref name="instant"/>.</summary>
    public IEnumerable<LotteryCycle> CyclesFrom(DateTimeOffset instant, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var cycle = CycleAt(instant);
        for (var i = 0; i < count; i++)
        {
            yield return cycle;
            cycle = CycleStartingAt(cycle.EndsAt);
        }
    }

    /// <summary>Lists the next <paramref name="count"/> schedule events strictly after <paramref name="instant"/>.</summary>
    public IReadOnlyList<LotteryEvent> UpcomingEvents(DateTimeOffset instant, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var events = new List<LotteryEvent>(count);
        var cycle = CycleAt(instant);
        while (events.Count < count)
        {
            if (cycle.ResultsStartAt > instant)
            {
                events.Add(new LotteryEvent(LotteryEventKind.EntryCloses, cycle.ResultsStartAt));
            }

            if (events.Count < count && cycle.EndsAt > instant)
            {
                events.Add(new LotteryEvent(LotteryEventKind.ResultsClose, cycle.EndsAt));
            }

            cycle = CycleStartingAt(cycle.EndsAt);
        }

        return events;
    }

    /// <summary>
    /// Corrects the anchor from an observed phase and its end time.
    /// Returns true when the schedule moved by more than a minute.
    /// </summary>
    public bool Observe(LotteryPhase phase, DateTimeOffset phaseEndsAt)
    {
        var entryStart = phase == LotteryPhase.Entry
            ? phaseEndsAt - Rules.EntryLength
            : phaseEndsAt - Rules.CycleLength;

        // Distance from the observed start to the nearest cycle start on the current schedule.
        var offset = entryStart - CycleAt(entryStart).EntryStartsAt;
        var distance = offset < Rules.CycleLength - offset ? offset : Rules.CycleLength - offset;
        if (distance <= ReanchorTolerance)
        {
            return false;
        }

        Anchor = entryStart.ToUniversalTime();
        return true;
    }

    /// <summary>
    /// Gets the cycle that started at <paramref name="entryStart"/>, whatever the current anchor. Stored data keeps
    /// its own period start, so a later schedule change never moves it into a different period.
    /// </summary>
    public LotteryCycle CycleFrom(DateTimeOffset entryStart) => CycleStartingAt(entryStart.ToUniversalTime());

    private LotteryCycle CycleStartingAt(DateTimeOffset entryStart) =>
        new(entryStart, entryStart + Rules.EntryLength, entryStart + Rules.CycleLength);
}
