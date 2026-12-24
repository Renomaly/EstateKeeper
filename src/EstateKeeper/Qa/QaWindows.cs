// Compiled only into QA and Dev builds, which are never published. See EstateKeeper.csproj.
#if TEST_COMMANDS
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Windows;

namespace EstateKeeper.Qa;

/// <summary>
/// Background mode's windows. While it is on, every QA window is held inside the game's own window, so none becomes a
/// separate Windows window that could land on top of whatever the player is doing on another screen. A test can also
/// open, close and size the main and shopping run windows.
/// </summary>
internal static class QaWindows
{
    /// <summary>Smallest and largest width or height a test may ask for, in pixels.</summary>
    public const int MinSize = 200;

    /// <summary>See <see cref="MinSize"/>.</summary>
    public const int MaxSize = 4000;

    // A little below the QA MODE banner.
    private static readonly Vector2 Corner = new(20, 50);
    private static readonly HashSet<Window> Held = [];
    private static readonly HashSet<Window> Shown = [];
    private static readonly Dictionary<Window, Restore> Placed = [];

    private sealed record Restore(Vector2? Position, ImGuiCond PositionCondition, Vector2? Size, ImGuiCond SizeCondition)
    {
        // The placement lasts for one drawn frame.
        public bool Drawn { get; set; }
    }

    /// <summary>Opens, closes or sizes a window. It is moved to the game window's top left when it opens or is sized.</summary>
    public static void Place(Window window, bool? open, int? width, int? height)
    {
        if (open is { } wanted)
        {
            window.IsOpen = wanted;
        }

        if (!window.IsOpen)
        {
            return;
        }

        if (window is FoldingWindow folding && (open == true || height is not null))
        {
            // A minimised window has no height of its own.
            folding.OpenWhole();
        }

        PutBack(window);
        Placed[window] = new Restore(window.Position, window.PositionCondition, window.Size, window.SizeCondition);
        window.Position = Corner;
        window.PositionCondition = ImGuiCond.Always;
        if (width is { } w && height is { } h)
        {
            // Dalamud multiplies Size by the interface scale; divide so the window is exactly this many pixels.
#if QA_BUILD
            var scale = QaStage.Scale ?? ImGuiHelpers.GlobalScale;
#else
            var scale = ImGuiHelpers.GlobalScale;
#endif
            window.Size = new Vector2(w, h) / scale;
            window.SizeCondition = ImGuiCond.Always;
        }
    }

    /// <summary>Called each frame before the windows draw.</summary>
    public static void BeginFrame(WindowSystem windows, bool background)
    {
        foreach (var (window, restore) in Placed.ToList())
        {
            if (restore.Drawn || !window.IsOpen)
            {
                PutBack(window);
            }
            else
            {
                restore.Drawn = true;
            }
        }

        foreach (var window in windows.Windows.OfType<Window>())
        {
            if (!background)
            {
                if (Held.Remove(window))
                {
                    window.ForceMainWindow = false;
                }

                Shown.Remove(window);
                continue;
            }

            if (!window.ForceMainWindow)
            {
                window.ForceMainWindow = true;
                Held.Add(window);
            }

            if (!window.IsOpen)
            {
                Shown.Remove(window);
            }
            else if (Shown.Add(window) && !Placed.ContainsKey(window))
            {
                // It just opened, or was open already: it may remember a place on another screen, outside the game
                // window it is now held in.
                Place(window, null, null, null);
                Placed[window].Drawn = true;
            }
        }
    }

    private static void PutBack(Window window)
    {
        if (Placed.Remove(window, out var was))
        {
            window.Position = was.Position;
            window.PositionCondition = was.PositionCondition;
            window.Size = was.Size;
            window.SizeCondition = was.SizeCondition;
        }
    }
}
#endif
