using System.Numerics;

namespace EstateKeeper.Core.Look;

/// <summary>
/// Where the small bar of a minimised window goes, and where the window opens again. The bar goes into the window's upper
/// right corner, and the window opens around the bar. Either one is moved onto the screen when a part of it would be off
/// it, and the other goes back to where it was as long as this one stays there.
/// </summary>
public sealed class FoldedPlace
{
    // Where the bar goes in the window and where it was put, both from the window's upper left corner.
    private Vector2 corner;
    private Vector2 offset;

    // Where the last change left the window or its bar, and how large the window was.
    private (Vector2 At, Vector2 Size) last;

    /// <summary>Works out where the bar goes.</summary>
    /// <param name="window">The window's upper left corner and its size.</param>
    /// <param name="bar">Where the bar goes in it, and the bar's size.</param>
    /// <param name="screen">The game's window, or null when this one was taken out of it.</param>
    /// <returns>The bar's upper left corner.</returns>
    public Vector2 Fold((Vector2 At, Vector2 Size) window, (Vector2 At, Vector2 Size) bar, (Vector2 At, Vector2 Size)? screen)
    {
        // The window was moved or sized since it opened, so the bar isn't put back.
        if (window != last)
        {
            corner = bar.At - window.At;
            offset = OnScreen(bar, screen) - window.At;
        }

        return Leave(window.At + offset, window.Size);
    }

    /// <summary>Works out where the window opens.</summary>
    /// <param name="bar">The bar's upper left corner.</param>
    /// <param name="size">The window's size.</param>
    /// <param name="screen">The game's window, or null when the bar was taken out of it.</param>
    /// <returns>The window's upper left corner.</returns>
    public Vector2 Open(Vector2 bar, Vector2 size, (Vector2 At, Vector2 Size)? screen)
    {
        if ((bar, size) != last)
        {
            offset = bar - OnScreen((bar - corner, size), screen);
        }

        return Leave(bar - offset, size);
    }

    private Vector2 Leave(Vector2 at, Vector2 size)
    {
        last = (at, size);
        return at;
    }

    // The upper left corner counts most when there's no room for all of it. ImGui puts windows on whole pixels.
    private static Vector2 OnScreen((Vector2 At, Vector2 Size) it, (Vector2 At, Vector2 Size)? screen)
    {
        var at = screen is { } on ? Vector2.Max(on.At, Vector2.Min(it.At, on.At + on.Size - it.Size)) : it.At;
        return Vector2.Round(at);
    }
}
