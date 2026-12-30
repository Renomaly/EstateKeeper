namespace EstateKeeper.Core.Money;

/// <summary>
/// How long to wait before prices that couldn't be fetched are asked for again. One dropped connection used to leave
/// "Couldn't fetch prices" up for five minutes (2026-12-30).
/// </summary>
public static class PriceRetry
{
    /// <summary>The wait after the first failure. It doubles with each one after that.</summary>
    public static readonly TimeSpan First = TimeSpan.FromSeconds(15);

    /// <summary>The longest wait, however often it fails.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    /// <summary>Gets the wait after a number of failures in a row.</summary>
    /// <param name="failures">How many fetches have failed since one last worked, at least 1.</param>
    /// <returns>How long to leave Universalis alone.</returns>
    public static TimeSpan Wait(int failures)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failures, 1);
        var wait = First * Math.Pow(2, Math.Min(failures - 1, 10));
        return wait < Longest ? wait : Longest;
    }
}
