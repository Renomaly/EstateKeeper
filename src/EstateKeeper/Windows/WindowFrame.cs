using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// What the smaller windows have under their painted header: a body that scrolls when it's taller than the window, and
/// buttons at the foot that always show. Every size here is at 100% UI scale.
/// </summary>
/// <param name="Window">What DalamudQA calls the window.</param>
/// <param name="Low">Whether the window is low: then the buttons, and the room around everything, are smaller.</param>
internal readonly record struct WindowFrame(string Window, bool Low)
{
    /// <summary>A button at the window's foot.</summary>
    /// <param name="Id">What DalamudQA calls it.</param>
    /// <param name="Words">Its words.</param>
    /// <param name="Click">What it does.</param>
    /// <param name="Tip">What it says when it's pointed at.</param>
    /// <param name="Icon">An icon before the words.</param>
    /// <param name="Main">Whether it's the next thing to do.</param>
    /// <param name="On">Whether it can be clicked.</param>
    internal readonly record struct Button(string Id, string Words, Action Click, string? Tip = null, FontAwesomeIcon? Icon = null, bool Main = false, bool On = true);

    private static float Scale => ImGuiHelpers.GlobalScale;

    /// <summary>Gets the room between what's in the window and its edge.</summary>
    public Vector2 Pad => Low ? new Vector2(18, 10) : new Vector2(20, 16);

    /// <summary>Gets the room in a button around its words, in pixels, which makes it as tall as those at the foot.</summary>
    public Vector2 ButtonPad => new((Low ? 13 : 17) * Scale, ((Tall * Scale) - ImGui.GetTextLineHeight()) / 2);

    private float Tall => Low ? 28 : 36;

    /// <summary>Gets the frame of the window that is being drawn.</summary>
    /// <param name="window">What DalamudQA calls the window.</param>
    public static WindowFrame Of(string window) => new(window, ImGui.GetWindowHeight() < 400 * Scale);

    /// <summary>Draws what is between the header and the buttons at the foot. It scrolls when it's taller than that.</summary>
    /// <param name="draw">Draws it.</param>
    /// <param name="rows">Whether it's made of rows that keep their own distance.</param>
    public void Body(Action draw, bool rows = false)
    {
        var top = ImGui.GetCursorPosY();
        var foot = Tall + (Low ? 6 + 12 : 10 + 16);
        using (var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Pad * Scale))
        {
            // The scrollbar stands beside the rows, so they end where the buttons at the foot do, with it or without.
            ImGui.SetNextWindowContentSize(new Vector2(ImGui.GetWindowWidth() - (2 * Pad.X * Scale), 0));
            using var body = ImRaii.Child($"##{Window}-body", new Vector2(ImGui.GetWindowWidth(), ImGui.GetWindowHeight() - top - (foot * Scale)), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
            padding.Pop();
            if (body)
            {
                ImGui.SetScrollX(0);
                using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10 * Scale, 0), rows);
                draw();
            }
        }

        ImGui.SetCursorPos(new Vector2(Pad.X * Scale, ImGui.GetWindowHeight() - (((Low ? 12 : 16) + Tall) * Scale)));
    }

    /// <summary>Draws the buttons at the window's foot, and a few words on the side that has none.</summary>
    public void Foot(ReadOnlySpan<Button> left, ReadOnlySpan<Button> right, params ReadOnlySpan<Lettering.Words> words)
    {
        using var shape = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, ButtonPad);
        var at = ImGui.GetCursorScreenPos();
        var gap = 10 * Scale;
        var from = at.X;
        var to = at.X + ImGui.GetWindowWidth() - (2 * Pad.X * Scale);
        foreach (var button in left)
        {
            ImGui.SetCursorScreenPos(new Vector2(from, at.Y));
            from += Draw(button) + gap;
        }

        for (var i = right.Length - 1; i >= 0; i--)
        {
            to -= WidthOf(right[i]);
            ImGui.SetCursorScreenPos(new Vector2(to, at.Y));
            Draw(right[i]);
            to -= gap;
        }

        var pen = new Lettering(ImGui.GetWindowDrawList(), new Vector2(from, at.Y));
        var wide = pen.Width(words);
        if (words.Length > 0 && wide * Scale <= to - from)
        {
            pen.Stand(right.Length > 0 ? 0 : ((to - from) / Scale) - wide, pen.Foot(Theme.Fonts.Body, Tall), words);
        }
    }

    /// <summary>Gets how wide a button draws, with <see cref="ButtonPad"/> around its words.</summary>
    public static float WidthOf(Button button) => button.Icon is { } icon ? Widgets.IconTextButtonWidth(icon, button.Words) : Widgets.ButtonWidth(button.Words);

    /// <summary>Draws a button at the cursor, and returns how wide it is.</summary>
    public float Draw(Button button)
    {
        var label = $"{button.Words}##{button.Id}";
        bool clicked;
        using (ImRaii.Disabled(!button.On))
        {
            clicked = button.Main ? Widgets.PrimaryButton(label, default, button.Icon)
                : button.Icon is { } icon ? Widgets.IconTextButton(icon, label)
                : Widgets.Button(label);
        }

#if TEST_COMMANDS
        Qa.TestHook.Press($"{Window}.{button.Id}", ref clicked, button.On ? null : "disabled");
#endif
        if (button.Tip is not null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(button.Tip);
        }

        var width = ImGui.GetItemRectSize().X;
        if (clicked)
        {
            button.Click();
        }

        return width;
    }
}
