using System.Numerics;
using Dalamud.Bindings.ImGui;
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
        var fonts = plugin.Fonts;
        var open = FoldOpen(id);
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetTextLineHeight() + (12 * scale);
        var at = ImGui.GetCursorScreenPos();
        Widgets.Rule(at, width);
        var clicked = ImGui.InvisibleButton($"##fold-{id}-{key}", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        Widgets.Outline(at, at + new Vector2(width, height), 6 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var foot = pen.Foot(fonts.Medium, height / scale);
        pen.Arrow(open, foot, hovered ? Theme.Text : Theme.Middle);
        var free = (width / scale) - 16 - pen.Stand(fonts.Medium, 20, foot, Theme.Text, title);

        // The summary, right-aligned; it is the answer, so it stays visible whether the section is open or not. In a small
        // window only the parts of it that fit.
        var parts = summary.Select((s, i) => new Lettering.Words(fonts.Note, s.Colour, i == 0 ? s.Text : $", {s.Text}")).ToList();
        while (parts.Count > 1 && pen.Width([.. parts]) > free)
        {
            parts.RemoveAt(parts.Count - 1);
        }

        pen.Stand((width / scale) - pen.Width([.. parts]), foot, [.. parts]);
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
