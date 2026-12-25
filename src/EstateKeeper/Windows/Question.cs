using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>What an answer to a <see cref="Question"/> does, which decides its colour.</summary>
internal enum Answer
{
    /// <summary>Goes back, or does something smaller.</summary>
    Plain,

    /// <summary>The next step: at most one of them.</summary>
    Next,

    /// <summary>Deletes something.</summary>
    Stop,
}

/// <summary>
/// A question over the page that has to be answered first: its title with a cross, what it's about, and its answers at
/// the bottom right. The cross and Escape close it without an answer, and the window behind it stays open, a little darker.
/// Only that window waits for the answer. ImGui's own modals take every click on the screen, so the game's chat and other
/// plugins couldn't be used while one was open (Renomaly, 2026-12-25): these are windows of their own, over a cover that
/// lies on the window that asks.
/// </summary>
internal static class Question
{
    // The open questions, with the last frame each was asked in and the window that asks.
    private static readonly Dictionary<string, (int Frame, uint Asking)> Asked = [];

    // How tall the question was when it was last drawn, and whether that was new.
    private static (float Tall, bool Grew) last;
    private static string? drawing;

    /// <summary>Gets whether any question is open.</summary>
    public static bool AnyOpen
    {
        get
        {
            foreach (var (_, asked) in Asked)
            {
                if (Recent(asked.Frame))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Opens a question. <see cref="Ask"/> draws it, in this frame or the next, for as long as it's called every frame.</summary>
    public static void Open(string id) => Asked[id] = (ImGui.GetFrameCount(), 0);

    /// <summary>Whether a question is open. One whose page went away isn't.</summary>
    public static bool IsOpen(string id) => Asked.TryGetValue(id, out var asked) && Recent(asked.Frame);

    /// <summary>Closes the question that's being drawn.</summary>
    public static void Close()
    {
        if (drawing is { } id)
        {
            Asked.Remove(id);
        }
    }

    /// <summary>Whether a window waits for the answer to a question, so that nothing in it can be used.</summary>
    /// <param name="window">The window's id.</param>
    public static bool Covers(uint window)
    {
        foreach (var (_, asked) in Asked)
        {
            if (asked.Asking == window && Recent(asked.Frame))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Recent(int frame) => ImGui.GetFrameCount() - frame <= 1;

    /// <summary>
    /// Starts a question that <see cref="Open"/> opened. It stands over the middle of the window that asks, all of it on the
    /// screen, and moves back there when it grows: some measure a list in their first frame.
    /// </summary>
    /// <param name="id">The name it was opened with.</param>
    /// <param name="title">Its title.</param>
    /// <param name="width">Its width before the interface scale.</param>
    /// <param name="open">Set to false when the player closes it without an answer.</param>
    /// <param name="tallest">How tall it gets before it scrolls, before the interface scale.</param>
    public static Panel Ask(string id, string title, float width, ref bool open, float tallest = 640)
    {
        if (!IsOpen(id))
        {
            Asked.Remove(id);
            return default;
        }

        // Three number signs in a name would make the cover and the question one window.
        var asking = ImGuiP.GetCurrentWindow().RootWindow;
        var name = $"{asking.ID:X}-{id.Replace("#", string.Empty, StringComparison.Ordinal)}";
        Asked[id] = (ImGui.GetFrameCount(), asking.ID);
        drawing = id;
        var cover = Cover(name, asking);

        var scale = ImGuiHelpers.GlobalScale;
        var (corner, screen) = Beside(asking);
        var room = screen - new Vector2(24 * scale);
        var size = Vector2.Min(new Vector2(width, tallest) * scale, room);
        ImGui.SetNextWindowSizeConstraints(size with { Y = 0 }, size);
        var edge = (screen - room + new Vector2(size.X, Math.Min(last.Tall, size.Y))) / 2;
        var middle = Vector2.Clamp(asking.Pos + (asking.Size / 2), corner + edge, corner + screen - edge);
        ImGui.SetNextWindowPos(middle, last.Grew ? ImGuiCond.Always : ImGuiCond.Appearing, new Vector2(0.5f));
        using (ImRaii.PushColor(ImGuiCol.WindowBg, ImGui.GetColorU32(ImGuiCol.PopupBg)))
        {
            ImGui.Begin($"##question-{name}", Still | ImGuiWindowFlags.AlwaysAutoResize);
        }

        BelongTo(asking);
        KeepOnTop(asking, cover);
        var tall = ImGui.GetWindowHeight();
        last = (tall, tall != last.Tall);
        var panel = new Panel(true);
        var at = ImGui.GetCursorPos();
        var cross = ImGui.GetFrameHeight();
        ImGui.PushTextWrapPos(ImGui.GetWindowWidth() - ImGui.GetStyle().WindowPadding.X - cross);
        Widgets.Heading(title);
        ImGui.PopTextWrapPos();
        var next = ImGui.GetCursorPos();
        ImGui.SetCursorPos(new Vector2(ImGui.GetWindowWidth() - ImGui.GetStyle().WindowPadding.X - cross + (8 * scale), at.Y - (6 * scale)));
        var close = Widgets.IconButton("##question-close", FontAwesomeIcon.Times);
        ImGui.SetCursorPos(next);
        if (close || EscapeKey.ClosesThis())
        {
            open = false;
            Close();
            panel.Dispose();
            return default;
        }

        return panel;
    }

    private const ImGuiWindowFlags Still = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking;

    // With Dalamud's multi-monitor windows, a window that leaves the game's own is a window of the system, in front of the
    // game's. Its question is one too then, and belongs to it, so that it's always in front: in the game's window it stood
    // behind it (DalamudQA, 2026-12-25). Returns the screen the question has to fit on.
    private static (Vector2 Corner, Vector2 Size) Beside(ImGuiWindowPtr asking)
    {
        var game = ImGui.GetMainViewport();
        var inGame = asking.ViewportId == game.ID;
        var beside = ImGui.GetWindowViewport();

        // A window that has just opened has no window of the system yet to belong to: for that moment, inside it.
        var own = !inGame && HasSystemWindow(beside);
        var place = new ImGuiWindowClass(parentViewportId: own ? asking.ViewportId : uint.MaxValue, viewportFlagsOverrideSet: own ? ImGuiViewportFlags.NoAutoMerge : ImGuiViewportFlags.None, dockingAllowUnclassed: true);
        ImGui.SetNextWindowClass(ref place);
        if (!own)
        {
            ImGui.SetNextWindowViewport(asking.ViewportId);
        }

        if (inGame)
        {
            return (game.Pos, game.Size);
        }

        var monitor = ImGuiP.GetViewportPlatformMonitor(beside);
        return (monitor.WorkPos, monitor.WorkSize);
    }

    private static unsafe bool HasSystemWindow(ImGuiViewportPtr viewport) => viewport.Handle->PlatformHandle is not null;

    // Lies on the window that asks: darkens it, and takes the clicks meant for it.
    private static ImGuiWindowPtr Cover(string name, ImGuiWindowPtr asking)
    {
        ImGui.SetNextWindowPos(asking.Pos);
        ImGui.SetNextWindowSize(asking.Size);
        ImGui.SetNextWindowViewport(asking.ViewportId);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, asking.WindowRounding).Push(ImGuiStyleVar.WindowBorderSize, 0f).Push(ImGuiStyleVar.WindowMinSize, Vector2.One))
        using (ImRaii.PushColor(ImGuiCol.WindowBg, ImGui.GetColorU32(ImGuiCol.ModalWindowDimBg)))
        {
            ImGui.Begin($"##question-cover-{name}", Still | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav);
        }

        var cover = ImGuiP.GetCurrentWindow();
        ImGui.End();
        return cover;
    }

    // While the question has the keyboard, the window that asks counts as having it, as with ImGui's own pop-ups. Dalamud
    // keeps Escape from the game only for a window that has it, and the game opened its menu as well (DalamudQA, 2026-12-25).
    private static void BelongTo(ImGuiWindowPtr asking) => ImGuiP.GetCurrentWindow().RootWindowPopupTree = asking.RootWindowPopupTree;

    // A click on the cover brings it in front of the question, and a command can bring the window that asks in front of
    // both. Then all three come to the front again, in their order.
    private static void KeepOnTop(ImGuiWindowPtr asking, ImGuiWindowPtr cover)
    {
        var question = ImGuiP.GetCurrentWindow();
        var (low, middle, high) = (ImGuiP.FindWindowDisplayIndex(asking), ImGuiP.FindWindowDisplayIndex(cover), ImGuiP.FindWindowDisplayIndex(question));
        if (low < middle && middle < high)
        {
            return;
        }

        ImGuiP.BringWindowToDisplayFront(asking);
        ImGuiP.BringWindowToDisplayFront(cover);
        ImGui.SetWindowFocus();
        ImGuiP.BringWindowToDisplayFront(question);
    }

    /// <summary>A question that has started, when it's open. Its rows have the usual space between them, also on a page that sets its own.</summary>
    public readonly struct Panel(bool open) : IDisposable
    {
        private readonly bool open = open;
        private readonly IDisposable? colours = open ? Theme.OnPanel() : null;
        private readonly IDisposable? spacing = open ? ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Theme.Spacing * ImGuiHelpers.GlobalScale) : null;

        public static implicit operator bool(Panel panel) => panel.open;

        public void Dispose()
        {
            if (open)
            {
                spacing?.Dispose();
                colours?.Dispose();
                ImGui.End();
                drawing = null;
            }
        }
    }

    /// <summary>Writes what the question is about, on as many lines as it takes.</summary>
    public static void Tell(string text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Text, Widgets.WholeNumbers(text, ImGui.GetContentRegionAvail().X));
        ImGui.PopTextWrapPos();
    }

    /// <summary>Writes what else is good to know, in the quiet colour, on as many lines as it takes.</summary>
    public static void Explain(string text)
    {
        using var font = Theme.Fonts.Note.Push();
        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Muted, Widgets.WholeNumbers(text, ImGui.GetContentRegionAvail().X));
        ImGui.PopTextWrapPos();
    }

    /// <summary>
    /// Draws the answers at the right, the last one in the corner, on more lines when they don't fit beside each other.
    /// </summary>
    /// <returns>The position of the one that was pressed, or null.</returns>
    public static int? Answers(params ReadOnlySpan<(string Words, Answer Does)> answers)
    {
        var gap = 8 * ImGuiHelpers.GlobalScale;
        var room = ImGui.GetContentRegionAvail().X;
        int? pressed = null;
        ImGuiHelpers.ScaledDummy(6f);
        for (var first = 0; first < answers.Length;)
        {
            var end = first + 1;
            var wide = Widgets.ButtonWidth(answers[first].Words);
            while (end < answers.Length && wide + gap + Widgets.ButtonWidth(answers[end].Words) <= room)
            {
                wide += gap + Widgets.ButtonWidth(answers[end++].Words);
            }

            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, room - wide));
            for (var i = first; i < end; i++)
            {
                if (i > first)
                {
                    ImGui.SameLine(0, gap);
                }

                var (words, does) = answers[i];
                var clicked = does switch { Answer.Next => Widgets.PrimaryButton(words), Answer.Stop => Widgets.StopButton(words), _ => Widgets.Button(words) };
#if TEST_COMMANDS
                Qa.TestHook.Press($"question.{words}", ref clicked);
#endif
                if (clicked)
                {
                    pressed = i;
                }
            }

            first = end;
        }

        return pressed;
    }
}
