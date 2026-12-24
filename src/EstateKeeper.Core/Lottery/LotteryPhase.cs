using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Lottery;

/// <summary>The two halves of a housing lottery cycle.</summary>
public enum LotteryPhase
{
    /// <summary>Characters may place one entry each.</summary>
    Entry,

    /// <summary>Winners claim their plot; losers can collect refunds.</summary>
    Results,
}

/// <summary>What a part of the lottery means for the player, everywhere it's shown.</summary>
public static class LotteryPhases
{
    /// <summary>Gets that for a part that has begun: green while entries are open. With the results out there's nothing to do but wait for the next one.</summary>
    /// <param name="phase">The part.</param>
    public static Tone ToneOf(LotteryPhase phase) => phase == LotteryPhase.Entry ? Tone.Good : Tone.Plain;

    /// <summary>Gets that for a lottery's entry days: light blue while they're still ahead.</summary>
    /// <param name="cycle">The lottery.</param>
    /// <param name="now">The time.</param>
    public static Tone ToneOf(LotteryCycle cycle, DateTimeOffset now) => now < cycle.EntryStartsAt ? Tone.Pending : ToneOf(cycle.PhaseAt(now));
}
