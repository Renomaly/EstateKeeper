using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;

namespace EstateKeeper.Windows;

/// <summary>
/// Escape closes what's open on top, one thing for each press: a menu, a list or a question first, and a window only when
/// none of them is open (in-game checks of PR 86, 2026-12-22, and PR 119, 2026-12-23). The key is read where Dalamud reads
/// it for its own windows, because ImGui is only told about keys while a text box is being typed in.
/// </summary>
internal static class EscapeKey
{
    private static int frame = -1;
    private static int asked = -2;
    private static bool down;
    private static bool pressed;
    private static bool taken;

    /// <summary>
    /// Gets whether Escape may close a window now: not while a menu, a list or a question is open, and not until the press
    /// that closed one is let go. Read before the window is drawn.
    /// </summary>
    public static bool ClosesWindows
    {
        get
        {
            Read();
            return !taken;
        }
    }

    /// <summary>
    /// Gets whether Escape was just pressed to close the menu, list or question being drawn. Read it as soon as that has
    /// started. A press meant for the game, or for a list on top of this one, doesn't count.
    /// </summary>
    public static bool ClosesThis()
    {
        Read();
        asked = frame;
        if (!pressed || !OnTop() || !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            return false;
        }

        pressed = false;
        return true;
    }

    // Whether nothing is open on top of what's being drawn. A menu's own submenu goes with the menu.
    private static unsafe bool OnTop()
    {
        var context = ImGui.GetCurrentContext();
        var open = context.OpenPopupStack;
        for (var i = context.BeginPopupStack.Size; i < open.Size; i++)
        {
            var window = open[i].Window;
            if (window != null && (window->Flags & ImGuiWindowFlags.ChildMenu) == 0)
            {
                return false;
            }
        }

        return true;
    }

    private static void Read()
    {
        var now = ImGui.GetFrameCount();
        if (now == frame)
        {
            return;
        }

        frame = now;
        var held = Plugin.KeyState[VirtualKey.ESCAPE];
        pressed = held && !down;
        down = held;
        taken = asked >= frame - 1 || (taken && held);
    }
}
