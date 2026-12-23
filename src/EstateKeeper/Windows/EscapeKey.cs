using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;

namespace EstateKeeper.Windows;

/// <summary>
/// Escape in a question closes that question only: EstateKeeper's windows ignore the key while one is open, and until the
/// key is let go (in-game check of PR 86, 2026-12-22). The key is read where Dalamud reads it for its own windows, because
/// ImGui is only told about keys while a text box is being typed in.
/// </summary>
internal static class EscapeKey
{
    private static int frame = -1;
    private static int asked = -2;
    private static bool down;
    private static bool pressed;
    private static bool taken;

    /// <summary>Gets whether Escape may close a window now. Read before the window is drawn.</summary>
    public static bool ClosesWindows
    {
        get
        {
            Read();
            return !taken;
        }
    }

    /// <summary>Gets whether Escape was just pressed in the question being drawn. A press meant for the game doesn't count.</summary>
    public static bool ClosesQuestion()
    {
        Read();
        asked = frame;
        return pressed && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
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
