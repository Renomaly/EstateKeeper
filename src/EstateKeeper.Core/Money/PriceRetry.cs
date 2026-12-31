namespace EstateKeeper.Core.Money;

/// <summary>
/// Keeps how price fetches ended, so that prices that couldn't be fetched are asked for again soon, then less and less
/// often. One dropped connection used to leave "Couldn't fetch prices" up for five minutes (2026-12-30).
/// </summary>
public sealed class PriceRetry
{
    /// <summary>The wait after the first failure. It doubles with each one after that.</summary>
    public static readonly TimeSpan First = TimeSpan.FromSeconds(15);

    /// <summary>The longest wait, however often it fails.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    private int failures;
    private bool told;

    /// <summary>Gets when prices may be asked for again after a failed fetch, or null when the last one worked.</summary>
    public DateTimeOffset? RetryAt { get; private set; }

    /// <summary>Gets the wait after a number of failures in a row.</summary>
    /// <param name="failures">How many fetches have failed since one last worked, at least 1.</param>
    /// <returns>How long to leave Universalis alone.</returns>
    public static TimeSpan Wait(int failures)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failures, 1);
        var wait = First * Math.Pow(2, Math.Min(failures - 1, 10));
        return wait < Longest ? wait : Longest;
    }

    /// <summary>Notes how a fetch ended.</summary>
    /// <param name="worked">Whether every request of it was answered.</param>
    /// <param name="now">When it ended.</param>
    public void Ended(bool worked, DateTimeOffset now)
    {
        failures = worked ? 0 : failures + 1;
        told &= !worked;
        RetryAt = worked ? null : now + Wait(failures);
    }

    /// <summary>Says whether a failure belongs in the log: only the first one, until a fetch works again.</summary>
    /// <returns>True once.</returns>
    public bool Tell()
    {
        var first = !told;
        told = true;
        return first;
    }

    /// <summary>Gets whether prices may be asked for again by themselves.</summary>
    /// <param name="asked">When they were last asked for.</param>
    /// <param name="now">The time now.</param>
    /// <param name="usual">The wait when nothing failed.</param>
    /// <returns>True when it's time.</returns>
    public bool MayAsk(DateTimeOffset asked, DateTimeOffset now, TimeSpan usual) => RetryAt is { } again ? now >= again : now - asked > usual;
}
