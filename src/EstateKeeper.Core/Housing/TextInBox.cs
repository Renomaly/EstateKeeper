using System.Numerics;

namespace EstateKeeper.Core.Housing;

/// <summary>Where a line of the game's own text stands in its box, which can be much wider than the text.</summary>
public static class TextInBox
{
    /// <summary>Gets how far the text starts from the box's top left corner.</summary>
    /// <param name="alignment">The game's number for it: 0 to 2 for left, middle and right along the top, 3 to 5 halfway down, 6 to 8 along the bottom.</param>
    /// <param name="box">The box's size.</param>
    /// <param name="text">The size of the text as it is drawn.</param>
    public static Vector2 Start(int alignment, Vector2 box, Vector2 text) =>
        alignment is >= 0 and <= 8 ? (box - text) * new Vector2(alignment % 3, alignment / 3) / 2 : Vector2.Zero;
}
