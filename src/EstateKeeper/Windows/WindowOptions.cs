using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// The options Dalamud's ≡ window menu offered (lock position, click-through, opacity), kept in Settings › Appearance
/// instead so the header stays uncluttered (Renomaly, 2026-12-14). They apply to the main and shopping run windows.
/// Dalamud shows the ≡ menu while any of pinning, click-through or background blur is allowed, and its own pin and
/// click-through only work while allowed, so EstateKeeper turns all three off and sets the window flags itself.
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
    public static void Apply(Window window, Configuration config, ImGuiWindowFlags baseFlags)
    {
        var flags = baseFlags;
        if (config.WindowsLocked || config.WindowsClickThrough)
        {
            flags |= LockFlags;
        }

        if (config.WindowsClickThrough)
        {
            flags |= ClickThroughFlags;
        }

        window.Flags = flags;
        window.BgAlpha = Math.Clamp(config.WindowOpacity, 0.2f, 1f);
    }
}
