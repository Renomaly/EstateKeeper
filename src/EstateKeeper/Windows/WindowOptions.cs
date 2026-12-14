using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// The options Dalamud's ≡ window menu offered (lock position, click-through, opacity), kept in Settings › Windows
/// instead so the title bar stays uncluttered (Renomaly, 2026-12-14). They apply to the main and shopping run windows.
/// </summary>
internal static class WindowOptions
{
    public static void Apply(Window window, Configuration config)
    {
        window.IsPinned = config.WindowsLocked;
        window.IsClickthrough = config.WindowsClickThrough;
        window.BgAlpha = Math.Clamp(config.WindowOpacity, 0.2f, 1f);
    }
}
