using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace EstateKeeper.Windows;

/// <summary>
/// Folded sections in the plot details (Renomaly chose "Folded sections", 2026-12-12): each lower section is one row with
/// its answer as a summary on the right; click to open. Open sections are remembered for every plot.
/// </summary>
internal sealed partial class MainWindow
{
    private bool FoldOpen(string id)
    {
        var toggled = plugin.Configuration.DetailsFoldsToggled.Contains(id);
        return id == "notes" ? !toggled : toggled;
    }

    /// <summary>Draws a section row (caret, title, summary on the right). Returns true when the section is open.</summary>
    private bool DetailFold(string id, string key, string title, IReadOnlyList<(string Text, Vector4 Colour)> summary)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var open = FoldOpen(id);
        var width = ImGui.GetContentRegionAvail().X;
        var line = ImGui.GetTextLineHeight();
        var height = line + (12 * scale);
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddLine(at, at + new Vector2(width, 0), ImGui.GetColorU32(Theme.Border), 1f);

        var clicked = ImGui.InvisibleButton($"##fold-{id}-{key}", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var y = at.Y + ((height - line) / 2);
        var caret = (open ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight).ToIconString();
        var caretWidth = 12 * scale;
        draw.AddText(UiBuilder.IconFont, line * 0.8f, new Vector2(at.X + (2 * scale), y + (line * 0.1f)), ImGui.GetColorU32(hovered ? Theme.Text : Theme.Muted), caret);
        draw.AddText(new Vector2(at.X + caretWidth + (4 * scale), y), ImGui.GetColorU32(Theme.Text), title);

        // The summary, right-aligned; it is the answer, so it stays visible whether the section is open or not.
        var gap = 0f;
        var total = 0f;
        foreach (var (text, _) in summary)
        {
            total += ImGui.CalcTextSize(text).X;
        }

        var sep = ImGui.CalcTextSize(" · ").X;
        total += sep * System.Math.Max(0, summary.Count - 1);
        var x = at.X + width - total - (2 * scale);
        foreach (var (text, colour) in summary)
        {
            if (gap > 0)
            {
                draw.AddText(new Vector2(x, y), ImGui.GetColorU32(Theme.Faint), " · ");
                x += sep;
            }

            draw.AddText(new Vector2(x, y), ImGui.GetColorU32(colour), text);
            x += ImGui.CalcTextSize(text).X;
            gap = 1;
        }

        if (clicked)
        {
            var toggled = plugin.Configuration.DetailsFoldsToggled;
            if (!toggled.Remove(id))
            {
                toggled.Add(id);
            }

            plugin.SaveConfiguration();
            open = !open;
        }

        if (open)
        {
            ImGuiHelpers.ScaledDummy(1f);
        }

        return open;
    }
}
