using System.Numerics;

namespace EstateKeeper.Core.Look;

/// <summary>
/// Where a window stands that is as tall as what it shows. Its upper edge stays where the player left it. When its foot
/// would leave the screen it moves up as far as it has to, and it goes back down once it's shorter again.
/// </summary>
public sealed class GrowingPlace
{
    // Where the player left its upper edge, and how far they left its foot below the screen.
    private float top;
    private float below;

    // The upper edge as this put it. When the window is anywhere else, the player has moved it.
    private float? put;

    /// <summary>Works out where the window goes in this frame.</summary>
    /// <param name="window">Its upper left corner, where the player may have dragged it just now, and how large it was until now.</param>
    /// <param name="tall">How tall it is from now on.</param>
    /// <param name="screen">The game's window, or null when this one was taken out of it. Then it stays where it is.</param>
    /// <returns>The upper left corner.</returns>
    public Vector2 For((Vector2 At, Vector2 Size) window, float tall, (Vector2 At, Vector2 Size)? screen)
    {
        var end = screen is { } on ? on.At.Y + on.Size.Y : float.PositiveInfinity;
        if (window.At.Y != put)
        {
            (top, below) = (window.At.Y, Math.Max(0, window.At.Y + window.Size.Y - end));
        }

        put = screen is { } within ? MathF.Floor(Math.Min(top, Math.Max(within.At.Y, end + below - tall))) : window.At.Y;
        return window.At with { Y = put.Value };
    }
}
