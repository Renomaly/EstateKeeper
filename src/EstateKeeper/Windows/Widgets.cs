using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>Small custom-drawn controls that give EstateKeeper a modern look.</summary>
internal static class Widgets
{
    private static float Scale => ImGuiHelpers.GlobalScale;

    private static uint U32(Vector4 color) => ImGui.GetColorU32(color);

    /// <summary>Draws a rounded tinted label, like a status badge.</summary>
    public static void Pill(string text, Vector4 color)
    {
        var pad = new Vector2(9, 3) * Scale;
        var size = ImGui.CalcTextSize(text) + (pad * 2);
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, U32(Theme.WithAlpha(color, 0.16f)), size.Y / 2);
        draw.AddText(pos + pad, U32(color), text);
        ImGui.Dummy(size);
    }

    /// <summary>Gets the width <see cref="Pill"/> will take for <paramref name="text"/>.</summary>
    public static float PillWidth(string text) => ImGui.CalcTextSize(text).X + (18 * Scale);

    /// <summary>Draws a thin rounded progress line across the available width.</summary>
    public static void ProgressLine(float fraction, Vector4 color)
    {
        var height = 6 * Scale;
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(width, height), U32(Theme.Surface3), height / 2);

        var fill = Math.Clamp(fraction, 0f, 1f) * width;
        if (fill > height)
        {
            draw.AddRectFilled(pos, pos + new Vector2(fill, height), U32(color), height / 2);
        }

        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>Draws an on/off switch. Returns true when it was clicked.</summary>
    public static bool Toggle(string id, ref bool value)
    {
        var height = ImGui.GetFrameHeight() * 0.8f;
        var width = height * 1.8f;
        var pos = ImGui.GetCursorScreenPos();

        var clicked = ImGui.InvisibleButton(id, new Vector2(width, height));
        if (clicked)
        {
            value = !value;
        }

        var hovered = ImGui.IsItemHovered();
        var track = value ? (hovered ? Theme.AccentHover : Theme.Accent) : (hovered ? Theme.Surface3 : Theme.Surface2);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(width, height), U32(track), height / 2);

        var radius = (height / 2) - (3 * Scale);
        var knobX = value ? pos.X + width - (height / 2) : pos.X + (height / 2);
        draw.AddCircleFilled(new Vector2(knobX, pos.Y + (height / 2)), radius, U32(value ? Theme.OnAccent : Theme.Muted));
        return clicked;
    }

    /// <summary>Draws a row of segment buttons; the selected one is filled. Returns true on change.</summary>
    public static bool Segmented(string id, IReadOnlyList<string> labels, ref int selected)
    {
        var changed = false;
        var spacing = 4 * Scale;
        var width = (ImGui.GetContentRegionAvail().X - (spacing * (labels.Count - 1))) / labels.Count;

        for (var i = 0; i < labels.Count; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine(0, spacing);
            }

            var active = i == selected;
            ImGui.PushStyleColor(ImGuiCol.Button, active ? Theme.Accent : Theme.Surface);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, active ? Theme.AccentHover : Theme.Surface2);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, active ? Theme.AccentHover : Theme.Surface3);
            ImGui.PushStyleColor(ImGuiCol.Text, active ? Theme.OnAccent : Theme.Muted);
            if (ImGui.Button($"{labels[i]}##{id}-{i}", new Vector2(width, 0)))
            {
                changed |= selected != i;
                selected = i;
            }

            ImGui.PopStyleColor(4);
        }

        return changed;
    }

    /// <summary>Draws a filled circle with the name's initials.</summary>
    public static void Avatar(string name, Vector4 color)
    {
        var size = ImGui.GetFrameHeight() * 1.25f;
        var pos = ImGui.GetCursorScreenPos();
        var center = pos + new Vector2(size / 2, size / 2);
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircleFilled(center, size / 2, U32(Theme.WithAlpha(color, 0.22f)));

        var initials = Initials(name);
        var textSize = ImGui.CalcTextSize(initials);
        draw.AddText(center - (textSize / 2), U32(color), initials);
        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>Draws a small filled dot, vertically centred on the current text line.</summary>
    public static void Dot(Vector4 color)
    {
        var size = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddCircleFilled(pos + new Vector2(size / 2, size / 2), 4 * Scale, U32(color));
        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>Draws a primary button filled with the accent colour.</summary>
    public static bool PrimaryButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Theme.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.AccentHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Theme.AccentHover);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>Draws a quiet uppercase label above a group.</summary>
    public static void Eyebrow(string text)
    {
        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Faint, text.ToUpperInvariant());
    }

    /// <summary>Draws muted text that wraps at the window edge.</summary>
    public static void Hint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>Moves to the same line, flush with the right edge, for an item <paramref name="width"/> wide.</summary>
    public static void SameLineRight(float width)
    {
        ImGui.SameLine();
        var offset = ImGui.GetContentRegionAvail().X - width;
        if (offset > 0)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
        }
    }

    /// <summary>
    /// Starts a rounded surface card of fixed height with inner padding on every side. Dispose to end it.
    /// </summary>
    public static IDisposable Card(string id, float height, Vector4? background = null)
    {
        var pad = new Vector2(16, 14) * Scale;

        ImGui.PushStyleColor(ImGuiCol.ChildBg, background ?? Theme.Surface);
        var outer = ImRaii.Child(id, new Vector2(-1, height), false);
        ImGui.PopStyleColor();

        ImGui.SetCursorPos(pad);
        var inner = ImRaii.Child($"{id}-inner", new Vector2(ImGui.GetContentRegionAvail().X - pad.X, height - (pad.Y * 2)), false);
        return new CardEnd(inner, outer);
    }

    internal static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}",
        };
    }

    private sealed class CardEnd(IDisposable inner, IDisposable outer) : IDisposable
    {
        public void Dispose()
        {
            inner.Dispose();
            outer.Dispose();
        }
    }
}
