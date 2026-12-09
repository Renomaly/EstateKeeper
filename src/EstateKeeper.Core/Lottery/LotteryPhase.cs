namespace EstateKeeper.Core.Lottery;

/// <summary>The two halves of a housing lottery cycle.</summary>
public enum LotteryPhase
{
    /// <summary>Characters may place one entry each.</summary>
    Entry,

    /// <summary>Winners claim their plot; losers can collect refunds.</summary>
    Results,
}
