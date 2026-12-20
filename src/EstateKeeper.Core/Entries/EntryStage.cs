using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Entries;

/// <summary>What the lottery decided for an entry, apart from what happened to the deposit.</summary>
public enum DrawResult
{
    /// <summary>The draw hasn't happened yet, or the result isn't known.</summary>
    Waiting,

    /// <summary>The entry won.</summary>
    Won,

    /// <summary>The entry didn't win.</summary>
    NotWon,
}

/// <summary>What happened to an entry's deposit.</summary>
public enum DepositState
{
    /// <summary>The deposit is held until the draw.</summary>
    Held,

    /// <summary>Won: the plot still needs to be claimed, or the deposit is lost to a fee.</summary>
    ClaimDue,

    /// <summary>Won and claimed: the deposit paid for the plot.</summary>
    PaidForPlot,

    /// <summary>Won but not claimed in time: half the deposit was kept as a fee.</summary>
    HalfKept,

    /// <summary>Not won: the refund is waiting at the placard.</summary>
    RefundDue,

    /// <summary>Not won and the refund was collected.</summary>
    Refunded,

    /// <summary>Not won and the refund window has passed without a recorded refund.</summary>
    RefundExpired,
}

/// <summary>
/// Splits an entry's stored outcome into the draw result and what happened to the deposit, so the Lottery tab can show
/// "Not won" and "Refunded" in their own columns (Renomaly's refinement plan, 2026-12-20). Nothing is stored differently:
/// <see cref="EntryOutcome"/> stays the saved field.
/// </summary>
public static class EntryStage
{
    /// <summary>Gets the draw result an outcome implies.</summary>
    public static DrawResult ResultOf(EntryOutcome outcome) => EntryRecord.Result(outcome) switch
    {
        true => DrawResult.Won,
        false => DrawResult.NotWon,
        _ => DrawResult.Waiting,
    };

    /// <summary>Gets what happened to the deposit of an entry in <paramref name="cycle"/>, at <paramref name="now"/>.</summary>
    public static DepositState DepositOf(EntryOutcome outcome, LotteryCycle cycle, DateTimeOffset now) => outcome switch
    {
        EntryOutcome.Won => DepositState.ClaimDue,
        EntryOutcome.Claimed => DepositState.PaidForPlot,
        EntryOutcome.Forfeited => DepositState.HalfKept,
        EntryOutcome.Lost when now >= cycle.EndsAt + EntryLedger.RefundWindow => DepositState.RefundExpired,
        EntryOutcome.Lost => DepositState.RefundDue,
        EntryOutcome.Refunded => DepositState.Refunded,
        _ => DepositState.Held,
    };

    /// <summary>Gets a value indicating whether the player may set Won or Not won now: only once results are out.</summary>
    public static bool CanMarkResult(LotteryEntry entry, LotteryCycle cycle, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Outcome == EntryOutcome.Entered && now >= cycle.ResultsStartAt;
    }

    /// <summary>
    /// Gets the outcomes the ••• menu offers to correct a result to. Any other outcome is allowed, so a mistake can always
    /// be undone, including setting an entry back to waiting.
    /// </summary>
    public static IReadOnlyList<EntryOutcome> Corrections(EntryOutcome current) =>
        Enum.GetValues<EntryOutcome>().Where(o => o != current).ToList();

    /// <summary>Gets the chance that at least one of the given entries wins, or null when any chance is unknown.</summary>
    public static double? AtLeastOneWins(IReadOnlyCollection<double?> chances)
    {
        ArgumentNullException.ThrowIfNull(chances);
        if (chances.Count == 0 || chances.Any(c => c is null))
        {
            return null;
        }

        return LotteryOdds.AtLeastOne(chances.Select(c => c!.Value));
    }

    /// <summary>Filters entries by character (null for all) and by who the plot is for (null for both).</summary>
    public static IEnumerable<LotteryEntry> Filter(IEnumerable<LotteryEntry> entries, ulong? character, BuyerType? buyer)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Where(e => (character is null || e.CharacterId == character) && (buyer is null || e.Buyer == buyer));
    }
}
