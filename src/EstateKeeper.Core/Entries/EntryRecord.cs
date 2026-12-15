namespace EstateKeeper.Core.Entries;

/// <summary>A tally of lottery results: how many entries won, lost or are still waiting.</summary>
/// <param name="Won">Entries that won (claimed, forfeited or still to claim).</param>
/// <param name="Lost">Entries that lost (refunded or still to refund).</param>
/// <param name="Pending">Entries whose result isn't known yet.</param>
/// <param name="LossStreak">Losses in a row since the last win, counting the most recent results first.</param>
public sealed record EntryRecord(int Won, int Lost, int Pending, int LossStreak)
{
    /// <summary>Gets how many entries have a result.</summary>
    public int Decided => Won + Lost;

    /// <summary>Gets the share of decided entries that won, or null when none are decided.</summary>
    public double? WinRate => Decided == 0 ? null : (double)Won / Decided;

    /// <summary>Gets the deposits refunded, in gil.</summary>
    public long GilRefunded { get; init; }

    /// <summary>Gets how many lottery cycles had at least one entry.</summary>
    public int Cycles { get; init; }

    /// <summary>Tallies the given entries.</summary>
    public static EntryRecord Of(IEnumerable<LotteryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        int won = 0, lost = 0, pending = 0, streak = 0;
        long refunded = 0;
        var cycles = new HashSet<DateTimeOffset>();
        var streakOpen = true;
        foreach (var e in entries.OrderByDescending(e => e.CycleStart).ThenByDescending(e => e.RecordedAt))
        {
            cycles.Add(e.CycleStart);
            if (e.Outcome == EntryOutcome.Refunded)
            {
                refunded += e.Deposit;
            }

            switch (Result(e.Outcome))
            {
                case true:
                    won++;
                    streakOpen = false;
                    break;
                case false:
                    lost++;
                    if (streakOpen)
                    {
                        streak++;
                    }

                    break;
                default:
                    pending++;
                    break;
            }
        }

        return new EntryRecord(won, lost, pending, streak) { GilRefunded = refunded, Cycles = cycles.Count };
    }

    /// <summary>Gets whether an outcome counts as a win (true), a loss (false) or not decided yet (null).</summary>
    public static bool? Result(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Won or EntryOutcome.Claimed or EntryOutcome.Forfeited => true,
        EntryOutcome.Lost or EntryOutcome.Refunded => false,
        _ => null,
    };
}
