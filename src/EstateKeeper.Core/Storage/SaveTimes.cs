namespace EstateKeeper.Core.Storage;

/// <summary>Where the time of a save went.</summary>
/// <param name="Preparing">Turning the data into text.</param>
/// <param name="Writing">Writing the files, until they're on the disk.</param>
/// <param name="Waiting">Waiting for a file another program held.</param>
public readonly record struct SaveTimes(TimeSpan Preparing, TimeSpan Writing, TimeSpan Waiting)
{
    /// <summary>Gets how long it took in all.</summary>
    public TimeSpan Total => Preparing + Writing + Waiting;
}
