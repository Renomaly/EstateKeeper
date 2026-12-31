using System.Numerics;

namespace EstateKeeper.Core.Look;

/// <summary>
/// Where a small floating button stands. The button itself goes all the way to every edge of the screen, and the number on
/// its corner moves over it where there's no room beside it (Renomaly, 2026-12-30).
/// </summary>
/// <param name="Button">The button's upper left corner.</param>
/// <param name="From">The upper left corner of the window that holds the button and its number.</param>
/// <param name="To">That window's lower right corner.</param>
public readonly record struct FloatingPlace(Vector2 Button, Vector2 From, Vector2 To)
{
    /// <summary>Works out where a button stands, always fully on screen.</summary>
    /// <param name="wanted">Where the player put it.</param>
    /// <param name="size">How large it is.</param>
    /// <param name="over">How far its number reaches past its top and its right side, or 0 when it never has one.</param>
    /// <param name="min">The screen's upper left corner.</param>
    /// <param name="max">The screen's lower right corner.</param>
    public static FloatingPlace Of(Vector2 wanted, Vector2 size, float over, Vector2 min, Vector2 max)
    {
        var at = Vector2.Clamp(wanted, min, Vector2.Max(min, max - size));
        var top = Math.Max(Math.Min(min.Y, at.Y), at.Y - over);
        var right = Math.Min(Math.Max(max.X, at.X + size.X), at.X + size.X + over);
        return new(at, new Vector2(at.X, top), new Vector2(right, at.Y + size.Y));
    }

    /// <summary>Moves the number on the button's corner to where all of it shows.</summary>
    /// <param name="wanted">Its upper left corner where there's room.</param>
    /// <param name="size">How large it is.</param>
    public Vector2 Badge(Vector2 wanted, Vector2 size) => new(Math.Min(wanted.X, To.X - size.X), Math.Max(wanted.Y, From.Y));
}
