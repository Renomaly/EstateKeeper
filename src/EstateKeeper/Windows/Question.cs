using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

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
/// the bottom right. The cross and Escape close it without an answer, and the window behind it stays open.
/// </summary>
internal static class Question
{
    // How tall the question was when it was last drawn, and whether that was new.
    private static (float Tall, bool Grew) last;

    /// <summary>
    /// Starts a question that ImGui.OpenPopup opened. It stands in the middle of the screen, and moves back there when it
    /// grows: some measure a list in their first frame.
    /// </summary>
    /// <param name="id">The name it was opened with.</param>
    /// <param name="title">Its title.</param>
    /// <param name="width">Its width before the interface scale.</param>
    /// <param name="open">Set to false when the player closes it without an answer.</param>
    /// <param name="tallest">How tall it gets before it scrolls, before the interface scale.</param>
    public static Widgets.OpenPanel Ask(string id, string title, float width, ref bool open, float tallest = 640)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var screen = ImGui.GetMainViewport();
        var room = screen.Size - new Vector2(24 * scale);
        var size = Vector2.Min(new Vector2(width, tallest) * scale, room);
        ImGui.SetNextWindowSizeConstraints(size with { Y = 0 }, size);
        ImGui.SetNextWindowPos(screen.GetCenter(), last.Grew ? ImGuiCond.Always : ImGuiCond.Appearing, new Vector2(0.5f));
        if (!ImGui.BeginPopupModal(id, ref open, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
        {
            return default;
        }

        var tall = ImGui.GetWindowHeight();
        last = (tall, tall != last.Tall);
        var panel = new Widgets.OpenPanel(true);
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
            ImGui.CloseCurrentPopup();
            panel.Dispose();
            return default;
        }

        return panel;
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
