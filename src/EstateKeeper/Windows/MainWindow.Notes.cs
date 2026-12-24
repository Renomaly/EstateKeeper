using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// The player's own notes about a home or a project (Renomaly's concept, 2026-12-12: free text, not a log of changes). They
/// show with every line in full and are typed in place, because a text box of ImGui's doesn't wrap its lines.
/// </summary>
internal sealed partial class MainWindow
{
    // Whose notes are being typed, whether the box still has to take the keyboard, and whether anything changed.
    private Guid? notesOpen;
    private bool notesOpening;
    private bool notesChanged;

    /// <summary>Draws the notes under their name.</summary>
    /// <param name="id">Whose notes they are.</param>
    /// <param name="notes">The text.</param>
    /// <param name="edited">When it was last changed, or null.</param>
    /// <param name="tall">The room there is, with the name's line, before the interface scale.</param>
    /// <param name="change">Takes the new text.</param>
    private void DrawNotes(Guid id, string notes, DateTimeOffset? edited, float tall, Action<string> change)
    {
        const float Line = 23.25f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        var head = DrawPartHead("Notes") + 8;
        if (edited is { } at && notes.Length > 0)
        {
            var saved = $"Saved {LocalDay(at)}";
            pen.Stand(fonts.Note, width - pen.Width(fonts.Note, saved), pen.Foot(fonts.Stat, 22.5f), Theme.Muted, saved);
        }

        var box = new Vector2(width, Math.Max(100, tall - head)) * scale;
        var pad = new Vector2(16, 13) * scale;
        ImGui.SetCursorScreenPos(pen.At(0, head));
        if (notesOpen == id)
        {
            TypeNotes(id, notes, box, pad, change);
            return;
        }

        draw.AddRectFilled(pen.At(0, head), pen.At(0, head) + box, ImGui.GetColorU32(Theme.Surface), 12 * scale);
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, pad))
        using (var text = ImRaii.Child($"##notes-{id}", box, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (text)
            {
                var inside = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                var room = ImGui.GetContentRegionAvail().X / scale;
                var y = 0f;
                if (notes.Length == 0)
                {
                    foreach (var line in inside.Wrap(fonts.Body, "Anything you want to remember, such as a colour, an idea or who has the key.", room))
                    {
                        inside.Write(fonts.Body, 0, y, Line, Theme.Muted, line);
                        y += Line;
                    }
                }

                foreach (var part in notes.Length == 0 ? [] : notes.Split('\n'))
                {
                    foreach (var line in part.Trim().Length == 0 ? [string.Empty] : inside.Wrap(fonts.Body, part.TrimEnd(), room))
                    {
                        inside.Write(fonts.Body, 0, y, Line, Theme.Text, line);
                        y += Line;
                    }
                }

                ImGui.Dummy(new Vector2(room, y) * scale);
                if (ImGui.IsWindowHovered())
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.TextInput);
                    if (RowClick())
                    {
                        (notesOpen, notesOpening) = (id, true);
                    }
                }
            }
        }

#if TEST_COMMANDS
        var (typed, entered) = (notes, false);
        Qa.TestHook.Text("home.notes", ref typed, ref entered, 4000);
        if (typed != notes)
        {
            change(typed);
            plugin.Store.Save();
        }
#endif
    }

    private void TypeNotes(Guid id, string notes, Vector2 box, Vector2 pad, Action<string> change)
    {
        var opening = notesOpening;
        if (opening)
        {
            ImGui.SetKeyboardFocusHere();
        }

        using var colours = ImRaii.PushColor(ImGuiCol.FrameBg, Theme.Surface);
        using var shape = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, pad).Push(ImGuiStyleVar.FrameRounding, 12 * ImGuiHelpers.GlobalScale);
        var text = notes;
        var typed = opening
            ? ImGui.InputTextMultiline($"##notes-box-{id}", ref text, 4000, box, ImGuiInputTextFlags.CallbackAlways, ToTheEnd)
            : ImGui.InputTextMultiline($"##notes-box-{id}", ref text, 4000, box);
        if (ImGui.IsItemActive())
        {
            notesOpening = false;
        }

        // Escape would put back what stood here before, and with it lose all that was typed since.
        if (typed && !Plugin.KeyState[Dalamud.Game.ClientState.Keys.VirtualKey.ESCAPE])
        {
            change(text);
            notesChanged = true;
        }

        if (!ImGui.IsItemDeactivated() && (opening || ImGui.IsItemActive()))
        {
            return;
        }

        notesOpen = null;
        if (notesChanged)
        {
            notesChanged = false;
            plugin.Store.Save();
        }
    }

    // The cursor starts after the last word.
    private static int ToTheEnd(scoped ref ImGuiInputTextCallbackData data)
    {
        data.CursorPos = data.SelectionStart = data.SelectionEnd = data.BufTextLen;
        return 0;
    }
}
