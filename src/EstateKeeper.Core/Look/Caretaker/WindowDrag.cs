using System.Numerics;

namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>Tells whether the player is moving a window: it has moved since the mouse button went down, and that's still held.</summary>
/// <param name="At">Where the window was last, or null while there was none.</param>
/// <param name="Going">Whether it's being moved.</param>
public readonly record struct WindowDrag(Vector2? At, bool Going)
{
    /// <summary>Looks again, once a frame.</summary>
    /// <param name="now">Where the window is, or null while there's none.</param>
    /// <param name="held">Whether the left mouse button is down.</param>
    public WindowDrag Next(Vector2? now, bool held) => new(now, held && now is not null && (Going || (At is not null && At != now)));
}
