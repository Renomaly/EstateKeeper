namespace EstateKeeper.Core.Lottery;

/// <summary>Lengths of the lottery phases. Defaults match the live game: 5 days of entry, 4 days of results.</summary>
public sealed record LotteryRules(TimeSpan EntryLength, TimeSpan ResultsLength)
{
    /// <summary>Gets the rules in force since patch 6.1.</summary>
    public static LotteryRules Default { get; } = new(TimeSpan.FromDays(5), TimeSpan.FromDays(4));

    /// <summary>Gets the length of one full cycle.</summary>
    public TimeSpan CycleLength => EntryLength + ResultsLength;
}
