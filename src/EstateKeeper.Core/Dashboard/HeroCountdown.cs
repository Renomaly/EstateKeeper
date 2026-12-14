using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Dashboard;

/// <summary>Which countdown the Overview's strip shows.</summary>
public enum HeroCountdownKind
{
    /// <summary>No countdown: nothing in this cycle matters to the player.</summary>
    Hidden,

    /// <summary>"Entries close in", during the entry period.</summary>
    EntriesClose,

    /// <summary>"Results close in", while the player has an entry waiting on the draw or a result to act on.</summary>
    ResultsClose,

    /// <summary>"Next entry period opens in", for house hunters with nothing left to do this cycle.</summary>
    NextEntryOpens,
}

/// <summary>
/// Picks the Overview countdown for the player's situation (Renomaly approved overview-round2-concept.png,
/// 2026-12-14): the results timer is no help to someone who has already collected their refund or isn't looking.
/// </summary>
public static class HeroCountdown
{
    /// <summary>Picks the countdown.</summary>
    /// <param name="phase">The lottery period now.</param>
    /// <param name="inCycle">The outcomes of the player's entries in this cycle.</param>
    /// <param name="hunting">Whether the player is looking for a house (an active house goal or a watched plot).</param>
    /// <returns>The countdown to show, and whether every entry this cycle has had its deposit refunded.</returns>
    public static (HeroCountdownKind Kind, bool RefundCollected) Choose(LotteryPhase phase, IReadOnlyCollection<EntryOutcome> inCycle, bool hunting)
    {
        if (phase == LotteryPhase.Entry)
        {
            return (inCycle.Count > 0 || hunting ? HeroCountdownKind.EntriesClose : HeroCountdownKind.Hidden, false);
        }

        if (inCycle.Any(o => o is EntryOutcome.Entered or EntryOutcome.Won or EntryOutcome.Lost))
        {
            return (HeroCountdownKind.ResultsClose, false);
        }

        var refunded = inCycle.Count > 0 && inCycle.All(o => o == EntryOutcome.Refunded);
        return (hunting ? HeroCountdownKind.NextEntryOpens : HeroCountdownKind.Hidden, refunded);
    }
}
