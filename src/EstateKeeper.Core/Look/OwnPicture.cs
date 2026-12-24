namespace EstateKeeper.Core.Look;

/// <summary>Where a picture goes, from the corner of what it's in, and between where it fades in at its left.</summary>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its upper edge.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
/// <param name="FadeFrom">Where it starts to show.</param>
/// <param name="FadeTo">Where it shows in full.</param>
public readonly record struct PictureSpot(float X, float Y, float Width, float Height, float FadeFrom, float FadeTo);

/// <summary>
/// The player's own picture of a home, such as a GPose screenshot of it (asked for by Renomaly, 2026-12-23): how it's made
/// smaller, and where it goes in a header or on a card.
/// </summary>
public static class OwnPicture
{
    /// <summary>How wide or tall EstateKeeper's copy is at most, in pixels.</summary>
    public const int Largest = 1920;

    /// <summary>How wide a picture is for its height, as on most screens, until its own shape is known.</summary>
    public const float Usual = 16 / 9f;

    // How much of what doesn't fit is cut off at the top: a house stands a little below the middle of most pictures.
    private const float CutAbove = 0.3f;

    /// <summary>Gets how wide EstateKeeper's copy of a picture is, in pixels.</summary>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">Its height.</param>
    public static int WidthToKeep(int width, int height) =>
        width >= height ? Math.Min(width, Largest) : Math.Min(width, Math.Max(1, (int)Math.Round((double)Largest * width / height)));

    /// <summary>
    /// Gets the sizes to go through to make a picture smaller. Each is at least half of the one before, or its fine lines
    /// would flicker.
    /// </summary>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="across">How wide it's to be.</param>
    /// <returns>The sizes, the wanted one last, or none for a picture that is no wider.</returns>
    public static IReadOnlyList<(int Width, int Height)> Steps(int width, int height, int across)
    {
        List<(int Width, int Height)> steps = [];
        var target = Math.Max(1, across);
        int Tall(int wide) => Math.Max(1, (int)Math.Round((double)height * wide / width));
        for (var wide = width / 2; wide >= target; wide /= 2)
        {
            steps.Add((wide, Tall(wide)));
        }

        if ((steps.Count == 0 ? width : steps[^1].Width) > target)
        {
            steps.Add((target, Tall(target)));
        }

        return steps;
    }

    /// <summary>
    /// Gets where a picture goes in a header with words at its left: at the right edge, as large as it takes to reach under
    /// the words' end, where it fades out.
    /// </summary>
    /// <param name="width">The header's width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="shape">How wide the picture is for its height.</param>
    /// <param name="end">Where the words end, with the room they need after them.</param>
    public static PictureSpot Beside(float width, float height, float shape, float end)
    {
        var wide = Math.Max(width - (end * 0.62f), height * shape * 1.06f);
        var tall = wide / shape;
        var left = width - wide;
        var from = Math.Max(left, end * 0.7f);
        return new PictureSpot(left, (height - tall) * CutAbove, wide, tall, from, Math.Max(from + 150, end * 1.12f));
    }

    /// <summary>Gets where a picture goes to fill a smaller one, such as on a home's card.</summary>
    /// <param name="width">The smaller one's width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="shape">How wide the picture is for its height.</param>
    public static PictureSpot Filling(float width, float height, float shape)
    {
        var wide = Math.Max(width, height * shape);
        var tall = wide / shape;
        return new PictureSpot((width - wide) / 2, (height - tall) * CutAbove, wide, tall, 0, 0);
    }
}
