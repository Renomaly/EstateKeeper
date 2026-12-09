namespace EstateKeeper.Core.Lottery;

/// <summary>A moment on the lottery schedule.</summary>
public enum LotteryEventKind
{
    /// <summary>Entries close and results open.</summary>
    EntryCloses,

    /// <summary>Results close; the next entry period opens at the same moment.</summary>
    ResultsClose,
}

/// <summary>One upcoming lottery event.</summary>
/// <param name="Kind">What happens.</param>
/// <param name="At">When it happens.</param>
public readonly record struct LotteryEvent(LotteryEventKind Kind, DateTimeOffset At)
{
    /// <summary>Gets a short title for the event.</summary>
    public string Title => Kind switch
    {
        LotteryEventKind.EntryCloses => "Entries close, results open",
        LotteryEventKind.ResultsClose => "Results close, new entries open",
        _ => "Lottery event",
    };
}
