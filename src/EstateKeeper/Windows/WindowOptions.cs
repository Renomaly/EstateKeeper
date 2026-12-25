using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// The options Dalamud's ≡ window menu offered (lock position, click-through, opacity), kept in Settings › Appearance
/// instead so the header stays uncluttered (Renomaly, 2026-12-14). They apply to the main and shopping run windows, and
/// the mini window has its own.
/// Dalamud would show the ≡ menu on a title bar while any of pinning, click-through or background blur is allowed, so
/// EstateKeeper turns all three off and sets the window flags itself.
/// </summary>
internal static class WindowOptions
{
    private const ImGuiWindowFlags LockFlags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
    private const ImGuiWindowFlags ClickThroughFlags = ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMouseInputs | ImGuiWindowFlags.NoScrollWithMouse;

    /// <summary>Turns Dalamud's ≡ window menu off for a window.</summary>
    public static void NoMenu(Window window)
    {
        window.AllowPinning = false;
        window.AllowClickthrough = false;
        window.AllowBackgroundBlur = false;
    }

    /// <summary>Opens a window in the middle of the game's, at a size or at as much of it as the screen has room for.</summary>
    /// <param name="window">The window, as it opens.</param>
    /// <param name="size">Its size at 100% UI scale.</param>
    public static void Centre(Window window, Vector2 size)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var screen = ImGui.GetMainViewport();
        size = Vector2.Min(size, (screen.WorkSize / scale) - new Vector2(40));
        window.Size = size;
        window.SizeCondition = ImGuiCond.Appearing;
        window.Position = screen.WorkPos + ((screen.WorkSize - (size * scale)) / 2);
        window.PositionCondition = ImGuiCond.Appearing;
    }

    /// <summary>Applies the Settings › Appearance options; <paramref name="baseFlags"/> are the window's own flags.</summary>
    public static void Apply(Window window, Configuration config, ImGuiWindowFlags baseFlags) =>
        Apply(window, baseFlags, config.WindowsLocked, config.WindowsClickThrough, config.WindowOpacity);

    /// <summary>Has a window stay in its place, let clicks through to the game and be as solid as the player wants it.</summary>
    /// <param name="window">The window.</param>
    /// <param name="baseFlags">Its own flags.</param>
    /// <param name="locked">Whether it stays in its place.</param>
    /// <param name="clickThrough">Whether clicks on it are the game's. It can't be moved then either.</param>
    /// <param name="opacity">How solid its background is, 0.2 to 1.</param>
    public static void Apply(Window window, ImGuiWindowFlags baseFlags, bool locked, bool clickThrough, float opacity)
    {
        var flags = baseFlags;
        if (locked || clickThrough)
        {
            flags |= LockFlags;
        }

        if (clickThrough)
        {
            flags |= ClickThroughFlags;
        }

        // The flags are the window's own: the parts it scrolls would still take the clicks. Dalamud passes this on to them.
        window.AllowClickthrough = window.IsClickthrough = clickThrough;
        window.Flags = flags;
        window.BgAlpha = Math.Clamp(opacity, 0.2f, 1f);
    }
}
