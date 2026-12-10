namespace EstateKeeper.Core.Evaluation;

/// <summary>The moments in an entry period predictions are kept and evaluated at.</summary>
public static class Checkpoints
{
    /// <summary>Gets the checkpoints, in hours before entries close, from the opening down.</summary>
    public static IReadOnlyList<int> All { get; } = [120, 96, 72, 48, 24, 12, 6, 3, 1];

    /// <summary>Gets the checkpoint window a time falls in: the smallest checkpoint at or above the hours left.</summary>
    public static int Bucket(double hoursLeft)
    {
        foreach (var c in All.Reverse())
        {
            if (hoursLeft <= c)
            {
                return c;
            }
        }

        return All[0];
    }
}
