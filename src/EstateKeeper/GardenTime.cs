namespace EstateKeeper;

/// <summary>
/// The one clock that all of Gardening goes by. It's the computer's, and only the QA build can move it on: a crop takes
/// days to grow and a plan weeks, and no test can wait for that. Nothing else in EstateKeeper asks it, so moving it changes
/// nothing else.
/// </summary>
internal sealed class GardenTime
{
#if QA_BUILD
    /// <summary>Gets what the computer's own clock says. A test without the game has one that stands still.</summary>
    public Func<DateTimeOffset> Computer { get; init; } = () => DateTimeOffset.UtcNow;

    /// <summary>Gets how far it has been moved on.</summary>
    public TimeSpan Ahead { get; private set; }

    /// <summary>Gets the time now.</summary>
    public DateTimeOffset Now => Computer() + Ahead;

    /// <summary>Moves it on. It never goes back while a test world stands: no crop grows backwards.</summary>
    /// <param name="by">How far.</param>
    public void MoveOn(TimeSpan by) => Ahead += by > TimeSpan.Zero ? by : TimeSpan.Zero;

    /// <summary>Goes by the computer's own clock again.</summary>
    public void PutBack() => Ahead = TimeSpan.Zero;
#else
    /// <summary>Gets the time now.</summary>
    public DateTimeOffset Now => DateTimeOffset.UtcNow;
#endif
}
