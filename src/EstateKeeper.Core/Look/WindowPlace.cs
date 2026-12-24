using System.Numerics;

namespace EstateKeeper.Core.Look;

/// <summary>Where a window goes on the screen, by its upper left corner.</summary>
public static class WindowPlace
{
    /// <summary>
    /// Gets where a window opens beside another: at its right, or at its left when only that side has room for it. Where
    /// neither has, it covers as little of the other as it can. Their upper edges are level unless the screen is too low.
    /// </summary>
    /// <param name="other">The window that is there already.</param>
    /// <param name="size">The size of the one that opens.</param>
    /// <param name="screen">The game's window.</param>
    /// <param name="gap">How far they stand apart.</param>
    /// <returns>The upper left corner.</returns>
    public static Vector2 Beside((Vector2 At, Vector2 Size) other, Vector2 size, (Vector2 At, Vector2 Size) screen, float gap)
    {
        var (right, left) = (other.At.X + other.Size.X + gap, other.At.X - gap - size.X);
        var end = screen.At.X + screen.Size.X;
        var toRight = right + size.X <= end || (left < screen.At.X && end - right >= left + size.X - screen.At.X);
        return OnScreen((new Vector2(toRight ? right : left, other.At.Y), size), screen);
    }

    /// <summary>Gets where a window goes so that all of it is on the screen. Its upper left corner counts most when there's no room for that.</summary>
    /// <param name="window">The window.</param>
    /// <param name="screen">The game's window, or null for a window that was taken out of it, which stays where it is.</param>
    /// <returns>The upper left corner. ImGui puts windows on whole pixels.</returns>
    public static Vector2 OnScreen((Vector2 At, Vector2 Size) window, (Vector2 At, Vector2 Size)? screen)
    {
        var at = screen is { } on ? Vector2.Max(on.At, Vector2.Min(window.At, on.At + on.Size - window.Size)) : window.At;
        return Vector2.Round(at);
    }
}
