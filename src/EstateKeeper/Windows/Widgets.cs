using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>Small custom-drawn controls that give EstateKeeper a modern look.</summary>
internal static class Widgets
{
    /// <summary>
    /// Draws a plot's Travel button, or Stop while a trip is under way, always as wide as "Travel" so it doesn't jump
    /// to another row when the label changes (PR 72 QA: a second click in the same place missed it).
    /// </summary>
    public static bool TravelButton(bool busy, FontAwesomeIcon travelIcon, string id, string words = "Travel", Vector2 size = default) =>
        IconTextButton(busy ? FontAwesomeIcon.Stop : travelIcon, (busy ? "Stop" : words) + id, size.X > 0 ? size : new Vector2(TravelButtonWidth(travelIcon, words), 0));

    /// <summary>Gets the width of <see cref="TravelButton"/>, the same for Travel and Stop.</summary>
    public static float TravelButtonWidth(FontAwesomeIcon travelIcon, string words = "Travel") =>
        Math.Max(IconTextButtonWidth(travelIcon, words), IconTextButtonWidth(FontAwesomeIcon.Stop, "Stop"));

    private static float Scale => ImGuiHelpers.GlobalScale;

    private static uint U32(Vector4 color) => ImGui.GetColorU32(color);

    /// <summary>Draws a rounded tinted label, like a status badge.</summary>
    public static void Pill(string text, Vector4 color)
    {
        using var font = Theme.Fonts.NoteMedium.Push();
        var pad = new Vector2(9, 3) * Scale;
        var size = ImGui.CalcTextSize(text) + (pad * 2);
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, U32(Theme.WithAlpha(color, 0.16f)), size.Y / 2);
        draw.AddText(pos + pad, U32(color), text);
        ImGui.Dummy(size);
    }

    // Whether the buttons being drawn are the small ones, for tight rows.
    private static bool smallButtons;

    private static IFontHandle ButtonFont => smallButtons ? Theme.Fonts.NoteStrong : Theme.Fonts.Strong;

    /// <summary>
    /// Sets how tall buttons are until it's disposed: 36 px where there's room, or 28 px with smaller letters in a tight row.
    /// </summary>
    public readonly ref struct Buttons
    {
        private readonly bool before;

        /// <summary>Initializes a new instance of the <see cref="Buttons"/> struct.</summary>
        /// <param name="tall">The height at 100% UI scale.</param>
        public Buttons(float tall)
        {
            before = smallButtons;
            smallButtons = tall < 32;
            using var font = ButtonFont.Push();
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2((smallButtons ? 12 : 17) * Scale, ((tall * Scale) - ImGui.GetTextLineHeight()) / 2));
        }

        /// <summary>Goes back to the height before.</summary>
        public void Dispose()
        {
            ImGui.PopStyleVar();
            smallButtons = before;
        }
    }

    /// <summary>
    /// Draws a button. Every button is one: a pill with its words in bold, on the panel's colour unless another is pushed.
    /// </summary>
    public static bool Button(string label, Vector2 size = default)
    {
        using var font = ButtonFont.Push();
        return ImGui.Button(label, size);
    }

    /// <summary>Gets how wide <see cref="Button"/> draws, for the words before any "##".</summary>
    public static float ButtonWidth(string label)
    {
        using var font = ButtonFont.Push();
        return ImGui.CalcTextSize(Visible(label)).X + (ImGui.GetStyle().FramePadding.X * 2);
    }

    private static float IconGap => (smallButtons ? 6 : 7) * Scale;

    /// <summary>Draws a button with an icon before its words.</summary>
    /// <param name="icon">The icon.</param>
    /// <param name="label">The words, then "##" and an id if they aren't the only ones.</param>
    /// <param name="size">The button's size in pixels; 0 fits the words.</param>
    public static bool IconTextButton(FontAwesomeIcon icon, string label, Vector2 size = default)
    {
        using var font = ButtonFont.Push();
        var words = Visible(label);
        var glyph = IconSize(icon);
        var text = ImGui.CalcTextSize(words);
        var inner = glyph.X + IconGap + text.X;
        var clicked = ImGui.Button($"##{label}", new Vector2(size.X == 0 ? inner + (ImGui.GetStyle().FramePadding.X * 2) : size.X, size.Y));
        var min = ImGui.GetItemRectMin();
        var full = ImGui.GetItemRectSize();
        var start = min + ((full - new Vector2(inner, 0)) / 2);
        var ink = ImGui.GetColorU32(ImGuiCol.Text);
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(new Vector2(MathF.Round(start.X + glyph.X + IconGap), MathF.Round(start.Y - (text.Y / 2))), ink, words);
        DrawIcon(icon, new Vector2(start.X + (glyph.X / 2), start.Y), IconHeight, ink);
        return clicked;
    }

    /// <summary>Gets how wide <see cref="IconTextButton"/> draws.</summary>
    public static float IconTextButtonWidth(FontAwesomeIcon icon, string label)
    {
        using var font = ButtonFont.Push();
        return IconSize(icon).X + IconGap + ImGui.CalcTextSize(Visible(label)).X + (ImGui.GetStyle().FramePadding.X * 2);
    }

    // The size of an icon beside words in a button.
    private static float IconHeight => (smallButtons ? 12 : 14) * Scale;

    private static Vector2 IconSize(FontAwesomeIcon icon)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.CalcTextSize(icon.ToIconString()) * (IconHeight / ImGui.GetFontSize());
    }

    /// <summary>Draws an icon around a point on the screen.</summary>
    /// <param name="icon">The icon.</param>
    /// <param name="middle">Its middle.</param>
    /// <param name="height">Its height in pixels.</param>
    /// <param name="colour">Its colour.</param>
    public static void DrawIcon(FontAwesomeIcon icon, Vector2 middle, float height, uint colour)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        var glyph = icon.ToIconString();
        var size = ImGui.CalcTextSize(glyph) * (height / ImGui.GetFontSize());
        ImGui.GetWindowDrawList().AddText(UiBuilder.IconFont, height, middle - (size / 2), colour, glyph);
    }

    /// <summary>
    /// Draws an icon in a line of text, in the middle of the letters' height. It's an item like the words beside it, so it
    /// can be pointed at.
    /// </summary>
    public static void Icon(FontAwesomeIcon icon, Vector4 colour)
    {
        var line = ImGui.GetTextLineHeight();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            // Takes the room without drawing: this font stands higher than the letters beside it.
            ImGui.TextColored(Vector4.Zero, icon.ToIconString());
        }

        var min = ImGui.GetItemRectMin();
        DrawIcon(icon, new Vector2((min.X + ImGui.GetItemRectMax().X) / 2, min.Y + (line * 0.52f)), IconHeight, U32(colour));
    }

    /// <summary>Gets how wide <see cref="Icon"/> is.</summary>
    public static float IconWidth(FontAwesomeIcon icon)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.CalcTextSize(icon.ToIconString()).X;
    }

    /// <summary>Draws a drop-down list's field, a pill with the chosen words and a small arrow, and starts the list when it's open.</summary>
    /// <remarks>Give it a width with SetNextItemWidth. End the list with ImGui.EndCombo when this returns true.</remarks>
    /// <param name="label">The list's id, after "##".</param>
    /// <param name="preview">The chosen words.</param>
    /// <param name="flags">ImGui's own options.</param>
    /// <param name="icon">An icon before the words, or null.</param>
    public static bool BeginCombo(string label, string preview, ImGuiComboFlags flags = ImGuiComboFlags.None, FontAwesomeIcon? icon = null)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.CalcItemWidth(), ImGui.GetFrameHeight());
        var pad = ImGui.GetStyle().FramePadding;
        var draw = ImGui.GetWindowDrawList();
        var ink = ImGui.GetColorU32(ImGuiCol.Text);
        var quiet = U32(Theme.Muted);
        var glyph = icon is { } before ? IconSize(before).X + IconGap : 0;
        var words = Fit(Visible(preview), size.X - ComboRoom(icon));
        var line = ImGui.GetTextLineHeight();
        var open = Closable(ImGui.BeginCombo(label, string.Empty, flags | ImGuiComboFlags.NoArrowButton));

        // On the window the field is in, not on the list that may have started.
        if (icon is { } shown)
        {
            var middle = new Vector2(at.X + pad.X + ((glyph - IconGap) / 2), at.Y + (size.Y / 2));
            using var font = ImRaii.PushFont(UiBuilder.IconFont);
            var name = shown.ToIconString();
            draw.AddText(UiBuilder.IconFont, IconHeight, middle - (ImGui.CalcTextSize(name) * (IconHeight / ImGui.GetFontSize()) / 2), quiet, name);
        }

        draw.AddText(new Vector2(at.X + pad.X + glyph, at.Y + ((size.Y - line) / 2)), ink, words);
        DrawArrow(draw, new Vector2(at.X + size.X - pad.X - (ArrowSize / 2), at.Y + (size.Y / 2)), Theme.Muted);
        return open;
    }

    /// <summary>Gets how much of a drop-down list's field isn't for its words: its ends, its arrow and its icon.</summary>
    public static float ComboRoom(FontAwesomeIcon? icon = null) =>
        (ImGui.GetStyle().FramePadding.X * 2) + ArrowSize + (7 * Scale) + (icon is { } shown ? IconSize(shown).X + IconGap : 0);

    private static float ArrowSize => 9 * Scale;

    /// <summary>A drop-down list that ends itself; see <see cref="BeginCombo"/>.</summary>
    public static OpenList Combo(string label, string preview, ImGuiComboFlags flags = ImGuiComboFlags.None) => new(BeginCombo(label, preview, flags));

    /// <summary>A drop-down list that has started, when it's open.</summary>
    public readonly struct OpenList(bool open) : IDisposable
    {
        public static implicit operator bool(OpenList list) => list.Open;

        private bool Open { get; } = open;

        public void Dispose()
        {
            if (Open)
            {
                ImGui.EndCombo();
            }
        }
    }

    /// <summary>A menu or small panel over the page, opened with ImGui.OpenPopup; its buttons have the colours for a card.</summary>
    public static OpenPanel Popup(string id, ImGuiWindowFlags flags = ImGuiWindowFlags.None) => new(Closable(ImGui.BeginPopup(id, flags)));

    /// <summary>The menu of the last item, opened with the right mouse button.</summary>
    public static OpenPanel ContextMenu(string id) => new(Closable(ImGui.BeginPopupContextItem(id)));

    // Escape closes the menu or list that has just started, not the window it belongs to. It's drawn once more.
    private static bool Closable(bool open)
    {
        if (open && EscapeKey.ClosesThis())
        {
            ImGui.CloseCurrentPopup();
        }

        return open;
    }

    /// <summary>A menu or question that has started, when it's open. Its rows have the usual space between them, also on a page that sets its own.</summary>
    public readonly struct OpenPanel(bool open) : IDisposable
    {
        private readonly bool open = open;
        private readonly IDisposable? colours = open ? Theme.OnPanel() : null;
        private readonly IDisposable? spacing = open ? ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Theme.Spacing * Scale) : null;

        public static implicit operator bool(OpenPanel panel) => panel.open;

        public void Dispose()
        {
            if (open)
            {
                spacing?.Dispose();
                colours?.Dispose();
                ImGui.EndPopup();
            }
        }
    }

    /// <summary>
    /// A drop-down list without a field, the chosen words and a small arrow: for a row whose name stands at its left. As
    /// wide as <see cref="PlainComboWidth"/> says.
    /// </summary>
    public static OpenList PlainCombo(string label, string preview, ImGuiComboFlags flags = ImGuiComboFlags.None)
    {
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        ImGui.SetNextItemWidth(PlainComboWidth(preview));
        bool open;

        // The list keeps its margin where the words have none, such as beside tabs.
        var pad = ImGui.GetStyle().FramePadding;
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, pad with { X = Math.Max(pad.X, 13 * Scale) }))
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero))
        {
            open = Closable(ImGui.BeginCombo(label, string.Empty, ImGuiComboFlags.NoArrowButton | ImGuiComboFlags.PopupAlignLeft | flags));
        }

        DrawPlain(draw, at, preview, open || ImGui.IsItemHovered());
        return new OpenList(open);
    }

    /// <summary>
    /// Words with a small arrow, like <see cref="PlainCombo"/>, for a panel or a part of the page that the caller opens.
    /// Returns true when clicked.
    /// </summary>
    public static bool PlainMenu(string id, string words, bool open = false)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(PlainComboWidth(words), ImGui.GetFrameHeight());
        var clicked = ImGui.InvisibleButton(id, size);
        DrawPlain(ImGui.GetWindowDrawList(), at, words, ImGui.IsItemHovered(), open);
        Outline(at, at + size, 4 * Scale);
        return clicked;
    }

    private static void DrawPlain(ImDrawListPtr draw, Vector2 at, string words, bool lit, bool up = false)
    {
        var tall = ImGui.GetFrameHeight();
        var shown = Visible(words);
        if (shown.Contains(Lettering.Coin))
        {
            new Lettering(draw, at).Write(Theme.Fonts.Body, 0, 0, tall / Scale, Theme.Text, shown);
        }
        else
        {
            draw.AddText(new Vector2(at.X, at.Y + ((tall - ImGui.GetTextLineHeight()) / 2)), ImGui.GetColorU32(ImGuiCol.Text), shown);
        }

        DrawArrow(draw, new Vector2(at.X + PlainComboWidth(words) - (ArrowSize / 2) - Scale, at.Y + (tall / 2)), lit ? Theme.Text : Theme.Muted, up);
    }

    /// <summary>Gets how wide <see cref="PlainCombo"/> draws. An amount in the words can end in a coin.</summary>
    public static float PlainComboWidth(string preview)
    {
        var shown = Visible(preview);
        var words = shown.Contains(Lettering.Coin) ? new Lettering(ImGui.GetWindowDrawList(), default).Width(Theme.Fonts.Body, shown) * Scale : ImGui.CalcTextSize(shown).X;
        return words + (8 * Scale) + ArrowSize;
    }

    // The small arrow that says there's a list, around a point. It points up over a part of the page that's open.
    private static void DrawArrow(ImDrawListPtr draw, Vector2 middle, Vector4 colour, bool up = false)
    {
        var (half, way) = (ArrowSize / 2, up ? -1 : 1);
        var tip = middle + new Vector2(0, ArrowSize * 0.22f * way);
        draw.PathLineTo(tip + new Vector2(-half, -half * way));
        draw.PathLineTo(tip);
        draw.PathLineTo(tip + new Vector2(half, -half * way));
        draw.PathStroke(U32(colour), ImDrawFlags.None, 1.8f * Scale);
    }

    /// <summary>Shortens words that don't fit a width in pixels, with three dots.</summary>
    public static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
        {
            return text;
        }

        var kept = text.Length;
        while (kept > 1 && ImGui.CalcTextSize(text[..kept].TrimEnd() + "…").X > width)
        {
            kept--;
        }

        return text[..kept].TrimEnd() + "…";
    }

    /// <summary>
    /// Draws a search field: a white pill with a magnifying glass. Give it a width with SetNextItemWidth. In a narrow one
    /// the hint is <paramref name="shorter"/>, if there is one.
    /// </summary>
    /// <returns>True when the words changed, or, with EnterReturnsTrue, when Enter was pressed.</returns>
    public static bool SearchField(string id, string hint, ref string text, int length, ImGuiInputTextFlags flags = ImGuiInputTextFlags.None, string? shorter = null)
    {
        var room = ImGui.CalcItemWidth() - (45 * Scale);
        hint = Fit(shorter is not null && ImGui.CalcTextSize(hint).X > room ? shorter : hint, room);
        var pad = ImGui.GetStyle().FramePadding;
        bool changed;
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(35 * Scale, pad.Y)))
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Theme.Surface2).Push(ImGuiCol.FrameBgHovered, Theme.Surface3).Push(ImGuiCol.FrameBgActive, Theme.Surface2)
            .Push(ImGuiCol.Text, Theme.Text).Push(ImGuiCol.TextDisabled, Theme.Muted))
        {
            changed = ImGui.InputTextWithHint(id, hint, ref text, length, flags);
        }

        var min = ImGui.GetItemRectMin();
        DrawIcon(FontAwesomeIcon.Search, new Vector2(min.X + (20 * Scale), min.Y + (ImGui.GetFrameHeight() / 2)), 13 * Scale, U32(Theme.Muted));
        if (ImGui.IsItemActive())
        {
            ImGui.GetWindowDrawList().AddRect(min, ImGui.GetItemRectMax(), U32(Theme.Accent), ImGui.GetFrameHeight() / 2, ImDrawFlags.None, 1.5f * Scale);
        }

        return changed;
    }

    // How far a small button reaches over its line of text, above and below.
    private const float SmallReach = 3;

    /// <summary>
    /// Draws a small button that takes no more room than a line of text, so it can stand in one: its pill reaches a
    /// little over the line.
    /// </summary>
    public static bool SmallButton(string label)
    {
        var fill = ImGui.GetStyle().Colors[(int)ImGuiCol.Button];
        var hover = ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonHovered];
        var ink = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        var foot = Foot();
        using var font = Theme.Fonts.NoteStrong.Push();
        bool clicked;
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(12 * Scale, 0)))
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.ButtonHovered, Vector4.Zero).Push(ImGuiCol.ButtonActive, Vector4.Zero).Push(ImGuiCol.Text, Vector4.Zero))
        {
            clicked = ImGui.SmallButton(label);
        }

        // Its words stand on the same height as the line's, though they're smaller.
        var lower = foot - Foot();
        var reach = new Vector2(0, SmallReach * Scale);
        var min = ImGui.GetItemRectMin() - reach;
        var max = ImGui.GetItemRectMax() + reach + new Vector2(0, lower);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, U32(ImGui.IsItemHovered() ? hover : fill), (max.Y - min.Y) / 2);
        draw.AddText(new Vector2(min.X + (12 * Scale), ImGui.GetItemRectMin().Y + lower), U32(ink), Visible(label));
        Outline(min, max, (max.Y - min.Y) / 2);
        return clicked;
    }

    /// <summary>
    /// Leaves room for the small buttons that start the next line: they reach over the top and the foot of their words, so
    /// under other text or another row of them they'd nearly touch.
    /// </summary>
    public static void SmallButtonLine() => ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (4 * Scale));

    /// <summary>Gets how wide <see cref="SmallButton"/> draws.</summary>
    public static float SmallButtonWidth(string label)
    {
        using var font = Theme.Fonts.NoteStrong.Push();
        return ImGui.CalcTextSize(Visible(label)).X + (24 * Scale);
    }

    /// <summary>
    /// Draws a choice that is on or off, 28 px tall: off-white when it's on, an outline when it's off. Returns true when
    /// it's clicked.
    /// </summary>
    /// <param name="label">The words, then "##" and an id if they aren't the only ones.</param>
    /// <param name="on">Whether it's on.</param>
    /// <param name="tick">Whether it has a tick when it's on: several can be on together. Without one, it's one of a few.</param>
    public static bool Chip(string label, bool on, bool tick = true)
    {
        var words = Visible(label);
        var size = new Vector2(ChipWidth(label, tick), ChipHeight);
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##chip-{label}", size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var round = size.Y / 2;
        if (on)
        {
            draw.AddRectFilled(at, at + size, U32(hovered ? Theme.Text : Theme.Plain), round);
        }
        else
        {
            var inset = new Vector2(0.75f * Scale);
            draw.AddRect(at + inset, at + size - inset, U32(hovered ? Theme.Text : Theme.Middle), round, ImDrawFlags.None, 1.5f * Scale);
        }

        using var font = (on ? Theme.Fonts.NoteStrong : Theme.Fonts.Note).Push();
        var ink = U32(on ? Theme.OnAccent : hovered ? Theme.Text : Theme.Muted);
        var text = ImGui.CalcTextSize(words);
        var mark = on && tick ? ChipTick : 0;
        var start = new Vector2(at.X + ((size.X - text.X - mark) / 2), at.Y + (size.Y / 2));
        if (mark > 0)
        {
            DrawIcon(FontAwesomeIcon.Check, start + new Vector2(5.5f * Scale, 0), 11 * Scale, ink);
        }

        draw.AddText(new Vector2(MathF.Round(start.X + mark), MathF.Round(start.Y - (text.Y / 2))), ink, words);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Outline(at, at + size, round);
        return clicked;
    }

    /// <summary>Gets how wide <see cref="Chip"/> draws, the same on and off so the others stay where they are.</summary>
    public static float ChipWidth(string label, bool tick = true)
    {
        using var font = Theme.Fonts.NoteStrong.Push();
        return ImGui.CalcTextSize(Visible(label)).X + (24 * Scale) + (tick ? ChipTick : 0);
    }

    /// <summary>Gets how tall <see cref="Chip"/> is.</summary>
    public static float ChipHeight => Math.Min(28 * Scale, ImGui.GetFrameHeight() - (2 * Scale));

    private static float ChipTick => 18 * Scale;

    /// <summary>Draws a checkbox with its words beside it. Returns true when it was clicked.</summary>
    public static bool Checkbox(string label, ref bool value)
    {
        var ink = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero).Push(ImGuiCol.CheckMark, Vector4.Zero).Push(ImGuiCol.Text, Vector4.Zero))
        {
            clicked = ImGui.Checkbox(label, ref value);
        }

        var min = ImGui.GetItemRectMin();
        var middle = min.Y + (ImGui.GetItemRectSize().Y / 2);
        var side = 18 * Scale;
        var box = new Vector2(min.X, MathF.Round(middle - (side / 2)));
        Tick(box, side, value, ImGui.IsItemHovered());
        ImGui.GetWindowDrawList().AddText(new Vector2(min.X + side + (9 * Scale), MathF.Round(middle - (ImGui.GetTextLineHeight() / 2))), U32(ink), Visible(label));
        Outline(box, box + new Vector2(side), 5 * Scale);
        return clicked;
    }

    /// <summary>Gets how wide <see cref="Checkbox"/> draws, from its square to the end of its words.</summary>
    public static float CheckboxWidth(string label) => (27 * Scale) + ImGui.CalcTextSize(Visible(label)).X;

    /// <summary>Draws a checkbox's square: yellow with a mark when it's on, an outline when it's off.</summary>
    public static void Tick(Vector2 at, float side, bool on, bool hovered, bool some = false)
    {
        var draw = ImGui.GetWindowDrawList();
        var end = at + new Vector2(side);
        if (!on && !some)
        {
            var inset = new Vector2(Scale);
            draw.AddRect(at + inset, end - inset, U32(hovered ? Theme.Text : Theme.Muted), 4 * Scale, ImDrawFlags.None, 2 * Scale);
            return;
        }

        draw.AddRectFilled(at, end, U32(hovered ? Theme.AccentHover : Theme.Accent), 5 * Scale);
        var ink = U32(Theme.OnAccent);
        var thick = 2.2f * Scale;
        if (!on)
        {
            // Some of them: a dash.
            draw.PathLineTo(at + (new Vector2(0.28f, 0.5f) * side));
            draw.PathLineTo(at + (new Vector2(0.72f, 0.5f) * side));
            draw.PathStroke(ink, ImDrawFlags.None, thick);
            return;
        }

        draw.PathLineTo(at + (new Vector2(0.25f, 0.53f) * side));
        draw.PathLineTo(at + (new Vector2(0.43f, 0.70f) * side));
        draw.PathLineTo(at + (new Vector2(0.76f, 0.32f) * side));
        draw.PathStroke(ink, ImDrawFlags.None, thick);
    }

    /// <summary>Draws one of several choices of which one is chosen: a ring, with a yellow dot in the chosen one. Returns true when it's clicked.</summary>
    public static bool Radio(string label, bool on)
    {
        var ink = ImGui.GetStyle().Colors[(int)ImGuiCol.Text];
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero).Push(ImGuiCol.CheckMark, Vector4.Zero).Push(ImGuiCol.Text, Vector4.Zero))
        {
            clicked = ImGui.RadioButton(label, on);
        }

        var min = ImGui.GetItemRectMin();
        var middle = min.Y + (ImGui.GetItemRectSize().Y / 2);
        var radius = 9 * Scale;
        var centre = new Vector2(min.X + radius, middle);
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircle(centre, radius - Scale, U32(on ? Theme.Accent : ImGui.IsItemHovered() ? Theme.Text : Theme.Muted), 0, 2 * Scale);
        if (on)
        {
            draw.AddCircleFilled(centre, 4.5f * Scale, U32(Theme.Accent));
        }

        draw.AddText(new Vector2(min.X + (radius * 2) + (9 * Scale), MathF.Round(middle - (ImGui.GetTextLineHeight() / 2))), U32(ink), Visible(label));
        Outline(centre - new Vector2(radius), centre + new Vector2(radius), radius);
        return clicked;
    }

    /// <summary>
    /// Draws a slider: a line that is yellow up to the round knob. It takes the width set with SetNextItemWidth, and a
    /// number can be typed after Ctrl and a click. Write the amount beside it. Returns true when it changed.
    /// </summary>
    public static bool Slider(string id, ref int value, int min, int max)
    {
        bool changed;
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero).Push(ImGuiCol.SliderGrab, Vector4.Zero).Push(ImGuiCol.SliderGrabActive, Vector4.Zero))
        {
            changed = ImGui.SliderInt(id, ref value, min, max, string.Empty);
        }

        value = Math.Clamp(value, min, Math.Max(min, max));
        if (ImGui.IsItemActive() && ImGui.GetIO().WantTextInput)
        {
            return changed;
        }

        // The knob stands where ImGui keeps its own, so it stays under the pointer.
        var at = ImGui.GetItemRectMin();
        var size = ImGui.GetItemRectSize();
        var room = size.X - 4;
        var grab = Math.Min(Math.Max(room / (max - min + 1), ImGui.GetStyle().GrabMinSize), room);
        var y = at.Y + (size.Y / 2);
        var knob = new Vector2(at.X + 2 + (grab / 2) + ((room - grab) * (max > min ? (value - min) / (float)(max - min) : 0)), y);
        var half = new Vector2(0, 2.5f * Scale);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(new Vector2(at.X + 2, y) - half, new Vector2(at.X + size.X - 2, y) + half, U32(Theme.Surface3), half.Y);
        draw.AddRectFilled(new Vector2(at.X + 2, y) - half, knob + half, U32(Theme.Accent), half.Y);
        draw.AddCircleFilled(knob, (ImGui.IsItemHovered() || ImGui.IsItemActive() ? 9 : 8) * Scale, U32(Theme.Text));
        Outline(at, at + size, size.Y / 2);
        return changed;
    }

    // The words of a label, without the id after "##".
    private static string Visible(string label) =>
        label.IndexOf("##", StringComparison.Ordinal) is >= 0 and var id ? label[..id] : label;

    // How far under a line's top its letters stand.
    private static float Foot() => ImGui.GetFont().Ascent * (ImGui.GetFontSize() / ImGui.GetFont().FontSize);

    /// <summary>Draws a gil coin, which stands after every amount of gil in a list.</summary>
    /// <param name="draw">What to draw on.</param>
    /// <param name="at">The coin's top left corner on the screen.</param>
    /// <param name="size">How large it is, in pixels.</param>
    public static void Coin(ImDrawListPtr draw, Vector2 at, float size)
    {
        var unit = size / 16;
        Vector2 Point(float x, float y) => at + (new Vector2(x, y) * unit);
        var edge = U32(Theme.Of(new Core.Look.Rgb(0xC0, 0x8A, 0x2B)));
        var face = U32(Theme.Of(new Core.Look.Rgb(0xF6, 0xCE, 0x62)));
        var mark = U32(Theme.Of(new Core.Look.Rgb(0xB5, 0x7F, 0x22)));
        draw.AddCircleFilled(Point(8, 8), 7.4f * unit, edge);
        draw.AddCircleFilled(Point(8, 7.6f), 6.6f * unit, face);
        draw.AddCircle(Point(8, 7.8f), 4.5f * unit, mark, 0, 1.1f * unit);
        draw.AddLine(Point(8, 5.2f), Point(8, 10.4f), mark, 1.2f * unit);
        draw.AddLine(Point(6.2f, 7.8f), Point(9.8f, 7.8f), mark, 1.2f * unit);
    }

    /// <summary>Lights a row that opens something while the mouse is over it, a little wider than its words.</summary>
    public static void LightRow(Vector2 min, Vector2 max)
    {
        var out8 = new Vector2(8 * Scale, 0);
        ImGui.GetWindowDrawList().AddRectFilled(min - out8, max + out8, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface, 0.6f)), 10 * Scale);
    }

    /// <summary>Marks where the keyboard or controller is, for controls that ImGui doesn't draw itself. Call it right after the control.</summary>
    public static void Outline(Vector2 min, Vector2 max, float rounding)
    {
        if (ImGui.GetIO().NavVisible && ImGui.IsItemFocused())
        {
            var gap = new Vector2(2.5f * Scale);
            ImGui.GetWindowDrawList().AddRect(min - gap, max + gap, ImGui.GetColorU32(ImGuiCol.NavHighlight), rounding + gap.X, ImDrawFlags.None, 2 * Scale);
        }
    }

    /// <summary>Draws text that acts as a link. Returns true when clicked.</summary>
    /// <param name="label">The words, and an id after "##" where the same words stand twice.</param>
    /// <param name="tip">What pointing at it says.</param>
    /// <param name="quiet">Whether it's in the colour of notes, for something that is hardly ever needed.</param>
    public static bool LinkText(string label, string? tip = null, bool quiet = false)
    {
        var text = Visible(label);
        using var font = Theme.Fonts.Medium.Push();
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(text);
        var clicked = ImGui.InvisibleButton($"##link-{label}", size);
        var hovered = ImGui.IsItemHovered();
        new Lettering(ImGui.GetWindowDrawList(), pos).Link(Theme.Fonts.Medium, 0, 0, size.Y / Scale, text, hovered, quiet);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Outline(pos, pos + size, 4 * Scale);
        if (hovered && tip is not null)
        {
            Tooltip(tip);
        }

        return clicked;
    }

    /// <summary>Draws a link that goes back to where the player came from, with an arrow before it.</summary>
    public static bool BackLink(string words)
    {
        Icon(FontAwesomeIcon.ArrowLeft, Theme.Link);
        var clicked = ImGui.IsItemClicked();
        ImGui.SameLine();
        return LinkText(words) || clicked;
    }

    /// <summary>Gets how wide <see cref="LinkText"/> draws.</summary>
    public static float LinkWidth(string label)
    {
        using var font = Theme.Fonts.Medium.Push();
        return ImGui.CalcTextSize(Visible(label)).X;
    }

    /// <summary>Draws a status label with the same size and rounding as a button, text centred.</summary>
    public static void Tag(string text, Vector4 color, Vector2 size)
    {
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, U32(Theme.WithAlpha(color, 0.16f)), ImGui.GetStyle().FrameRounding);
        draw.AddText(pos + ((size - ImGui.CalcTextSize(text)) / 2), U32(color), text);
        ImGui.Dummy(size);
    }

    /// <summary>
    /// Draws a square icon button exactly one frame height wide, so layouts that reserve
    /// <see cref="ImGui.GetFrameHeight"/> for it never cut it off.
    /// </summary>
    /// <param name="id">The button's ImGui id.</param>
    /// <param name="icon">The icon.</param>
    /// <param name="filled">Whether it has a button's colour behind it all the time, instead of only while it's pointed at.</param>
    public static bool IconButton(string id, FontAwesomeIcon icon, bool filled = false)
    {
        using var plain = ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero, !filled);

        // The icon is drawn centred on the button by hand: the icon font's line metrics differ from the text font's,
        // so a labelled button puts the glyph off-centre in its hover box.
        var size = new Vector2(ImGui.GetFrameHeight());
        var clicked = ImGui.Button(id.StartsWith("##", StringComparison.Ordinal) ? id : "##" + id, size);
        var min = ImGui.GetItemRectMin();
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        var text = icon.ToIconString();
        var glyph = ImGui.CalcTextSize(text);
        ImGui.GetWindowDrawList().AddText(min + ((size - glyph) / 2), ImGui.GetColorU32(ImGuiCol.Text), text);
        return clicked;
    }

    /// <summary>
    /// Edits a gil amount in whole gil, with thousands separators added as the player types
    /// ("47,500,000"). Anything that isn't a digit is ignored, so pasting "47.5M" style text is harmless.
    /// </summary>
    public static bool GilInput(string id, ref long gil, float width)
    {
        var text = gil.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        ImGui.SetNextItemWidth(width);
        if (!ImGui.InputText(id, ref text, 20, ImGuiInputTextFlags.CallbackEdit, FormatGilWhileTyping))
        {
            return false;
        }

        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        gil = digits.Length == 0 ? 0 : long.TryParse(digits, out var parsed) ? Math.Min(parsed, 999_999_999_999) : gil;
        return true;
    }

    /// <summary>Re-inserts the commas after each keystroke and keeps the cursor beside the same digit.</summary>
    private static int FormatGilWhileTyping(scoped ref ImGuiInputTextCallbackData data)
    {
        if (data.EventFlag != ImGuiInputTextFlags.CallbackEdit)
        {
            return 0;
        }

        var text = System.Text.Encoding.UTF8.GetString(data.BufTextSpan);
        var cursor = Math.Clamp(data.CursorPos, 0, text.Length);
        var digitsBeforeCursor = text[..cursor].Count(char.IsAsciiDigit);
        var allDigits = new string(text.Where(char.IsAsciiDigit).ToArray());
        var digits = allDigits.TrimStart('0');
        digitsBeforeCursor = Math.Max(0, digitsBeforeCursor - (allDigits.Length - digits.Length));
        if (digits.Length == 0 && allDigits.Length > 0)
        {
            digits = "0";
            digitsBeforeCursor = Math.Min(digitsBeforeCursor, 1);
        }

        if (digits.Length > 12)
        {
            digits = digits[..12];
            digitsBeforeCursor = Math.Min(digitsBeforeCursor, 12);
        }

        var formatted = digits.Length == 0 ? string.Empty : long.Parse(digits, System.Globalization.CultureInfo.InvariantCulture).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        if (formatted == text)
        {
            return 0;
        }

        // Put the cursor right after the same number of digits as before.
        var position = 0;
        for (var seen = 0; position < formatted.Length && seen < digitsBeforeCursor; position++)
        {
            if (char.IsAsciiDigit(formatted[position]))
            {
                seen++;
            }
        }

        data.DeleteChars(0, data.BufTextLen);
        data.InsertChars(0, formatted);
        data.CursorPos = position;
        data.SelectionStart = position;
        data.SelectionEnd = position;
        return 0;
    }

    /// <summary>Gets the width <see cref="Pill"/> will take for <paramref name="text"/>.</summary>
    public static float PillWidth(string text)
    {
        using var font = Theme.Fonts.NoteMedium.Push();
        return ImGui.CalcTextSize(text).X + (18 * Scale);
    }

    /// <summary>Draws an on/off switch. Returns true when it was clicked.</summary>
    public static bool Toggle(string id, ref bool value)
    {
        var size = new Vector2(38, 22) * Scale;
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        if (clicked)
        {
            value = !value;
        }

        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var ink = hovered ? Theme.Text : Theme.Muted;
        if (value)
        {
            draw.AddRectFilled(pos, pos + size, U32(hovered ? Theme.AccentHover : Theme.Accent), size.Y / 2);
        }
        else
        {
            var inset = new Vector2(0.75f * Scale);
            draw.AddRect(pos + inset, pos + size - inset, U32(ink), size.Y / 2, ImDrawFlags.None, 1.5f * Scale);
        }

        var knob = pos + new Vector2(value ? size.X - (size.Y / 2) + Scale : size.Y / 2, size.Y / 2);
        draw.AddCircleFilled(knob, 7 * Scale, U32(value ? Theme.OnAccent : ink));
        Outline(pos, pos + size, size.Y / 2);
        return clicked;
    }

    /// <summary>Draws a few choices as one switch, the chosen one filled in. Returns true on change.</summary>
    public static bool Segmented(string id, IReadOnlyList<string> labels, ref int selected) =>
        SegmentSwitch(id, [.. labels.Select(l => new Segment(l))], ref selected);

    /// <summary>
    /// Tabs as plain text, the open one bold with a line under it (Renomaly approved underline-tabs-concept.png,
    /// 2026-12-15: one tab style everywhere, and the Daylight mock-ups, 2026-12-23). An optional count follows a label, in
    /// a badge (Renomaly's choice, 2026-12-24). Wraps onto another row when narrow. Returns true when the player picks
    /// another tab.
    /// </summary>
    /// <param name="id">The row's id, and what DalamudQA calls it.</param>
    /// <param name="labels">The tabs' names.</param>
    /// <param name="selected">The open tab.</param>
    /// <param name="counts">A number after each name. There's no badge for a 0.</param>
    /// <param name="pills">A small pill after each name.</param>
    /// <param name="between">The room between two tabs, at 100% UI scale.</param>
    /// <param name="tips">What each tab says when it's pointed at.</param>
    /// <param name="closes">Whether clicking the open tab closes it; then none is open, and <paramref name="selected"/> is -1.</param>
    /// <param name="filter">Whether the tabs only filter a list. Their numbers are plain.</param>
    public static bool UnderlineTabs(string id, IReadOnlyList<string> labels, ref int selected, IReadOnlyList<string?>? counts = null, IReadOnlyList<string?>? pills = null, float between = 21, IReadOnlyList<string>? tips = null, bool closes = false, bool filter = false)
    {
        // A small pill after a label, such as Shopping's BETA (Renomaly approved estatekeeper/general-shopping-list-concept.png, 2026-12-17).
        var fonts = Theme.Fonts;
        var small = 11 * Scale;
        float PillWidth(string pill)
        {
            using var font = fonts.NoteStrong.Push();
            return ImGui.CalcTextSize(pill).X * (small / ImGui.GetFontSize()) + (10 * Scale);
        }

        float Width(int i)
        {
            float width;
            using (fonts.Strong.Push())
            {
                // As wide as when it's open, so the others stay where they are.
                width = ImGui.CalcTextSize(labels[i]).X;
            }

            return width
                + CountWidth(CountOf(i), filter)
                + (PillOf(i) is { } pill ? (7 * Scale) + PillWidth(pill) : 0);
        }

        string? CountOf(int i) => counts is not null && i < counts.Count ? counts[i] : null;
        string? PillOf(int i) => pills is not null && i < pills.Count ? pills[i] : null;

        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = between * Scale;
        var padY = 4 * Scale;
        var line = ImGui.GetTextLineHeight();
        var height = line + (padY * 2) + (2 * Scale);
        var x = start.X;
        var y = start.Y;
        for (var i = 0; i < labels.Count; i++)
        {
            var width = Width(i);
            if (i > 0 && x + width > start.X + avail)
            {
                x = start.X;
                y += height + (2 * Scale);
            }

            ImGui.SetCursorScreenPos(new Vector2(x, y));
            var clicked = ImGui.InvisibleButton($"##{id}-tab-{i}", new Vector2(Math.Max(1, width), height));
#if TEST_COMMANDS
            Qa.TestHook.Press($"{id}.{labels[i]}", ref clicked, i == selected);
#endif
            if (clicked && (closes || selected != i))
            {
                selected = selected == i ? -1 : i;
                changed = true;
            }

            var hovered = ImGui.IsItemHovered();
            var active = i == selected;
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (tips is not null)
                {
                    RowTooltip(active && closes ? $"{tips[i]}\nClick to close." : tips[i]);
                }
            }

            var colour = U32(active || hovered ? Theme.Text : Theme.Muted);
            float after;
            using ((active ? fonts.Strong : fonts.Body).Push())
            {
                draw.AddText(new Vector2(x, y + padY), colour, labels[i]);
                after = x + ImGui.CalcTextSize(labels[i]).X;
            }

            var named = after;
            if (CountOf(i) is { } count && CountWidth(count, filter) is > 0 and var wide)
            {
                if (filter)
                {
                    draw.AddText(new Vector2(after + (CountGap * Scale), y + padY), colour, count);
                }
                else
                {
                    Badge(draw, new Vector2(after + (BadgeGap * Scale), y + padY + ((line + Scale) / 2)), count, Theme.Surface2, active || hovered ? Theme.Text : Theme.Muted);
                }

                after += wide;
            }

            if (PillOf(i) is { } pill)
            {
                var min = new Vector2(after + (7 * Scale), y + padY + ((line - (small * 1.5f)) / 2));
                draw.AddRectFilled(min, min + new Vector2(PillWidth(pill), small * 1.5f), U32(Theme.WithAlpha(Theme.Accent, 0.2f)), small * 0.75f);
                using var font = fonts.NoteStrong.Push();
                draw.AddText(ImGui.GetFont(), small, min + new Vector2(5 * Scale, ((small * 1.5f) - small) / 2), U32(Theme.Accent), pill);
            }

            if (active)
            {
                draw.AddRectFilled(new Vector2(x, y + height - (2 * Scale)), new Vector2(filter ? after : named, y + height), colour);
            }

            Outline(new Vector2(x, y), new Vector2(x + width, y + height), 4 * Scale);
            x += width + gap;
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, y + height));
        ImGui.Dummy(new Vector2(avail, 4 * Scale));
        return changed;
    }

    // The room between a tab's name and its number, and its badge.
    private const float CountGap = 5;
    private const float BadgeGap = 7;

    private static float CountWidth(string? count, bool filter) =>
        count is null || (count == "0" && !filter) ? 0
        : filter ? (CountGap * Scale) + ImGui.CalcTextSize(count).X
        : (BadgeGap * Scale) + BadgeWidth(count);

    /// <summary>Gets how wide the badge around a number is.</summary>
    public static float BadgeWidth(string number)
    {
        using var font = Theme.Fonts.NoteMedium.Push();
        return MathF.Round(MathF.Max(BadgeTall * Scale, ImGui.CalcTextSize(number).X + (13 * Scale)));
    }

    /// <summary>Gets how large the badge of a number is, in pixels.</summary>
    public static Vector2 BadgeSize(string number) => new(BadgeWidth(number), MathF.Round(BadgeTall * Scale));

    private const float BadgeTall = 19;

    /// <summary>
    /// Draws a number in a small round badge, for how much there is behind a name (Renomaly, 2026-12-24: "Replace the plain
    /// numbers beside navigation labels with subtle badges."). Returns its corners.
    /// </summary>
    /// <param name="draw">What to draw on.</param>
    /// <param name="at">Where its left end has its middle.</param>
    /// <param name="number">The number.</param>
    /// <param name="fill">The badge's colour.</param>
    /// <param name="ink">The number's colour.</param>
    public static (Vector2 From, Vector2 To) Badge(ImDrawListPtr draw, Vector2 at, string number, Vector4 fill, Vector4 ink)
    {
        var size = BadgeSize(number);
        var from = new Vector2(MathF.Round(at.X), MathF.Round(at.Y - (size.Y / 2)));
        draw.AddRectFilled(from, from + size, U32(fill), size.Y / 2);
        using var font = Theme.Fonts.NoteMedium.Push();
        var inside = from + ((size - ImGui.CalcTextSize(number)) / 2);
        draw.AddText(new Vector2(MathF.Round(inside.X), MathF.Round(inside.Y)), U32(ink), number);
        return (from, from + size);
    }

    /// <summary>Gets how wide <see cref="UnderlineTabs"/> draws on one row.</summary>
    public static float TabsWidth(IReadOnlyList<string> labels, float between = 21, IReadOnlyList<string?>? counts = null, bool filter = false)
    {
        var numbers = counts?.Sum(c => CountWidth(c, filter)) ?? 0;
        using var font = Theme.Fonts.Strong.Push();
        return numbers + labels.Sum(l => ImGui.CalcTextSize(l).X) + (between * Scale * (labels.Count - 1));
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
    /// <param name="color">The dot's colour.</param>
    /// <param name="besideButton">True on a line whose text is lowered to match a button (AlignTextToFramePadding).</param>
    public static void Dot(Vector4 color, bool besideButton = false)
    {
        var size = new Vector2(ImGui.GetTextLineHeight(), besideButton ? ImGui.GetFrameHeight() : ImGui.GetTextLineHeight());
        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddCircleFilled(pos + (size / 2), 4 * Scale, U32(color));
        ImGui.Dummy(size);
    }

    /// <summary>Draws the page's main button, in yellow.</summary>
    /// <param name="label">The words, then "##" and an id if they aren't the only ones.</param>
    /// <param name="size">The button's size in pixels; 0 fits the words.</param>
    /// <param name="icon">An icon before the words, or null.</param>
    public static bool PrimaryButton(string label, Vector2 size = default, FontAwesomeIcon? icon = null)
    {
        using var colours = Theme.MainButton();
        return icon is { } picture ? IconTextButton(picture, label, size) : Button(label, size);
    }

    /// <summary>Draws a button that deletes something, in the deep red that says so.</summary>
    public static bool StopButton(string label, Vector2 size = default)
    {
        using var colours = Theme.StopButton();
        return Button(label, size);
    }

    /// <summary>
    /// Draws a row that opens to show more: a small arrow, its name, and a few words about what's in it at the right.
    /// Returns true when it's clicked.
    /// </summary>
    /// <param name="id">The row's id.</param>
    /// <param name="title">Its name.</param>
    /// <param name="summary">The words at the right, or null.</param>
    /// <param name="open">Whether it's open.</param>
    /// <param name="tall">Its height in pixels.</param>
    public static bool FoldRow(string id, string title, string? summary, bool open, float tall)
    {
        var fonts = Theme.Fonts;
        var top = ImGui.GetCursorScreenPos();
        var width = Math.Max(1, ImGui.GetContentRegionAvail().X);
        Rule(top, width);
        var clicked = ImGui.InvisibleButton($"##fold-{id}", new Vector2(width, tall));
        var hovered = ImGui.IsItemHovered();
        Outline(top, top + new Vector2(width, tall), 6 * Scale);
        var pen = new Lettering(ImGui.GetWindowDrawList(), top);
        var foot = pen.Foot(fonts.Medium, tall / Scale);
        pen.Arrow(open, foot, hovered ? Theme.Text : Theme.Middle);

        // A long title, such as a release's name, is shortened so the words at the right keep their place. They only go
        // when the title would have almost no room left.
        var end = width / Scale;
        if (summary is not null && end - 36 - pen.Width(fonts.Note, summary) >= Math.Min(80, pen.Width(fonts.Medium, title)))
        {
            var start = end - pen.Width(fonts.Note, summary);
            pen.Stand(fonts.Note, start, foot, Theme.Muted, summary);
            end = start - 16;
        }

        var shown = pen.Fit(fonts.Medium, title, end - 20);
        pen.Stand(fonts.Medium, 20, foot, Theme.Text, shown);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (!ReferenceEquals(shown, title))
            {
                Tooltip(title);
            }
        }

        ImGui.SetCursorScreenPos(top + new Vector2(0, tall));
        return clicked;
    }

    /// <summary>Draws the thin line above a row.</summary>
    public static void Rule(Vector2 at, float width) =>
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(width, 0), U32(Theme.Border), Scale);

    /// <summary>Draws a thin line across the room there is, between two parts of a page, card or menu.</summary>
    public static void Divider()
    {
        Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        ImGui.Dummy(new Vector2(0, Scale));
    }

    /// <summary>Draws the game's own picture of a piece, or an empty tile when there's none.</summary>
    /// <param name="icon">The picture's number in the game, or 0.</param>
    /// <param name="at">Its upper left corner.</param>
    /// <param name="side">Its size in pixels.</param>
    public static void PiecePicture(uint icon, Vector2 at, float side)
    {
        var draw = ImGui.GetWindowDrawList();
        var round = Math.Min(11 * Scale, (4 * Scale) + (side / 8));
        if (icon == 0)
        {
            draw.AddRectFilled(at, at + new Vector2(side), U32(Theme.Surface2), round);
            return;
        }

        var wrap = Plugin.TextureProvider.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(icon)).GetWrapOrEmpty();
        var (uvFrom, uvTo) = WithoutEdge(wrap, Vector2.Zero, Vector2.One);
        draw.AddImageRounded(wrap.Handle, at, at + new Vector2(side), uvFrom, uvTo, U32(Vector4.One), round);
    }

    /// <summary>Draws the ground a piece's picture stands on in a tile: the warm grey of the game's own pictures, lighter in the middle.</summary>
    /// <param name="min">Its top left corner on the screen. Its two top corners are the tile's.</param>
    /// <param name="max">Its bottom right corner on the screen.</param>
    /// <param name="round">How round the tile's corners are, in pixels.</param>
    public static void PieceBackdrop(Vector2 min, Vector2 max, float round)
    {
        const int Spokes = 40;
        const float Middle = 0.58f;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, U32(Theme.Of(Rgb.Parse("#5F574E"))), round, ImDrawFlags.RoundCornersTop);

        // The light ends where the round corners begin, or it would fill them.
        var centre = min + ((max - min) * new Vector2(0.5f, 0.38f));
        var reach = (centre - min - new Vector2(round * 0.3f)).Length();
        var uv = ImGui.GetFontTexUvWhitePixel();
        var (inner, outer) = (Theme.Of(Rgb.Parse("#857C70")), Theme.Of(Rgb.Parse("#857C70"), 0));
        draw.PushClipRect(min, max, true);
        draw.PrimReserve(Spokes * 9, 1 + (Spokes * 2));
        var first = draw.VtxCurrentIdx;
        draw.PrimWriteVtx(centre, uv, U32(Theme.Of(Rgb.Parse("#B3AA9B"))));
        for (var i = 0; i < Spokes; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / Spokes);
            draw.PrimWriteVtx(centre + (new Vector2(cos, sin) * reach * Middle), uv, U32(inner));
            draw.PrimWriteVtx(centre + (new Vector2(cos, sin) * reach), uv, U32(outer));
        }

        for (var i = 0; i < Spokes; i++)
        {
            var (here, next) = (1 + (i * 2), 1 + ((i + 1) % Spokes * 2));
            Triangle(0, here, next);
            Triangle(here, here + 1, next + 1);
            Triangle(here, next + 1, next);
        }

        draw.PopClipRect();

        void Triangle(int a, int b, int c)
        {
            draw.PrimWriteIdx((ushort)(first + a));
            draw.PrimWriteIdx((ushort)(first + b));
            draw.PrimWriteIdx((ushort)(first + c));
        }
    }

    /// <summary>
    /// Keeps a part of a picture half a dot inside its edges. Past an edge the game goes on with the other side of the
    /// picture, so one that's drawn larger than it is would start with a line in the colours of its foot, as the sea did.
    /// </summary>
    /// <param name="wrap">The picture.</param>
    /// <param name="from">The part's top left corner, 0 to 1.</param>
    /// <param name="to">The part's bottom right corner, 0 to 1.</param>
    public static (Vector2 From, Vector2 To) WithoutEdge(Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap wrap, Vector2 from, Vector2 to)
    {
        var half = new Vector2(0.5f) / Vector2.Max(wrap.Size, Vector2.One);
        return (Vector2.Clamp(from, half, Vector2.One - half), Vector2.Clamp(to, half, Vector2.One - half));
    }

    /// <summary>Draws the name of a section of the page or of a card, in the district's light colour.</summary>
    public static void Heading(string text)
    {
        using var font = Theme.Fonts.Stat.Push();
        ImGui.TextColored(Theme.Pale, text);
    }

    /// <summary>Draws the name of a small group, such as the rows of one kind in a list.</summary>
    /// <param name="text">The name, in normal letters.</param>
    /// <param name="colour">Its colour when it means something, or null for the district's light one.</param>
    public static void GroupName(string text, Vector4? colour = null)
    {
        using var font = Theme.Fonts.NoteStrong.Push();
        ImGui.TextColored(colour ?? Theme.Pale, text);
    }

    /// <summary>Writes a note in smaller letters, quiet unless its colour says something.</summary>
    public static void Note(string text, Vector4? colour = null)
    {
        using var font = Theme.Fonts.Note.Push();
        ImGui.TextColored(colour ?? Theme.Muted, text);
    }

    /// <summary>Gets a note's width, as <see cref="Note"/> writes it.</summary>
    public static float NoteWidth(string text)
    {
        using var font = Theme.Fonts.Note.Push();
        return ImGui.CalcTextSize(text).X;
    }

    /// <summary>Draws the name of what a row is about: a home, a plot, a piece or a player.</summary>
    public static void Name(string text)
    {
        using var font = Theme.Fonts.Strong.Push();
        ImGui.TextColored(Theme.Text, text);
    }

    /// <summary>Gets how wide <see cref="Name"/> draws.</summary>
    public static float NameWidth(string text)
    {
        using var font = Theme.Fonts.Strong.Push();
        return ImGui.CalcTextSize(text).X;
    }

    /// <summary>Draws a row's name by hand, like <see cref="Name"/>. Returns where it ends.</summary>
    public static float DrawName(ImDrawListPtr draw, Vector2 at, string text, Vector4? colour = null)
    {
        using var font = Theme.Fonts.Strong.Push();
        draw.AddText(at, U32(colour ?? Theme.Text), text);
        return at.X + ImGui.CalcTextSize(text).X;
    }

    /// <summary>Coloured text that wraps at the right edge of the space left, so a card never cuts it off.</summary>
    public static void WrappedText(Vector4 colour, string text)
    {
        var room = ImGui.GetContentRegionAvail().X;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + room);
        ImGui.TextColored(colour, WholeNumbers(text, room));
        ImGui.PopTextWrapPos();
    }

    /// <summary>
    /// Breaks a text into lines at its spaces when it has numbers such as 16,000,000 or 15.5M in it: ImGui also breaks a
    /// line after a comma or a dot, which would tear them apart. Any other text comes back as it is, for ImGui to wrap.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="room">How wide a line can be, in the font that's on.</param>
    public static string WholeNumbers(string text, float room)
    {
        var torn = false;
        for (var i = 1; i < text.Length - 1 && !torn; i++)
        {
            torn = text[i] is ',' or '.' && char.IsDigit(text[i - 1]) && char.IsDigit(text[i + 1]);
        }

        return torn && ImGui.CalcTextSize(text).X > room ? string.Join('\n', text.Split('\n').SelectMany(part => Lines(part, room))) : text;
    }

    /// <summary>Gets words on as many lines as they need. A word too long for a line stays whole.</summary>
    private static IEnumerable<string> Lines(string text, float room)
    {
        var line = string.Empty;
        foreach (var word in text.Split(' '))
        {
            var longer = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && ImGui.CalcTextSize(longer).X > room)
            {
                yield return line;
                longer = word;
            }

            line = longer;
        }

        yield return line;
    }

    /// <summary>One of a few points, with a small dot before it.</summary>
    public static void Bullet(Vector4 colour, string text)
    {
        var at = ImGui.GetCursorScreenPos() + new Vector2(4 * Scale, ImGui.GetTextLineHeight() / 2);
        ImGui.GetWindowDrawList().AddCircleFilled(at, 2 * Scale, U32(Theme.Middle));
        ImGui.Indent(15 * Scale);
        WrappedText(colour, text);
        ImGui.Unindent(15 * Scale);
    }

    /// <summary>Writes words in the middle of the room there is, on as many lines as they need.</summary>
    public static void CentredText(Vector4 colour, string text)
    {
        var room = ImGui.GetContentRegionAvail().X;
        var left = ImGui.GetCursorPosX();
        foreach (var line in Lines(text, room))
        {
            ImGui.SetCursorPosX(left + Math.Max(0, (room - ImGui.CalcTextSize(line).X) / 2));
            ImGui.TextColored(colour, line);
        }
    }

    /// <summary>Draws muted text that wraps at the window edge.</summary>
    public static void Hint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        ImGui.TextWrapped(WholeNumbers(text, ImGui.GetContentRegionAvail().X));
        ImGui.PopStyleColor();
    }

    /// <summary>Goes on beside the last item when something this wide still fits there, else on a line of its own.</summary>
    /// <param name="width">How wide what comes next is.</param>
    /// <param name="gap">The room before it, or below 0 for the usual one.</param>
    public static void Beside(float width, float gap = -1)
    {
        var room = gap < 0 ? ImGui.GetStyle().ItemSpacing.X : gap;
        if (FreeAfterLastItem() + ImGui.GetStyle().ItemSpacing.X - room >= width)
        {
            ImGui.SameLine(0, room);
        }
    }

    /// <summary>Writes a table's column names in small quiet letters, over its first row.</summary>
    public static void TableHeadings()
    {
        using var font = Theme.Fonts.Note.Push();
        ImGui.TableNextRow();
        for (var i = 0; i < ImGui.TableGetColumnCount(); i++)
        {
            if (ImGui.TableSetColumnIndex(i))
            {
                ImGui.TextColored(Theme.Muted, ImGui.TableGetColumnName(i));
            }
        }
    }

    /// <summary>Width left on the current line after the last item, before the content edge.</summary>
    /// <remarks>Call it right after drawing an item, before SameLine: it measures from the item's right edge.</remarks>
    public static float FreeAfterLastItem()
    {
        var start = ImGui.GetCursorScreenPos().X;
        var right = start + ImGui.GetContentRegionAvail().X;
        return right - ImGui.GetItemRectMax().X - ImGui.GetStyle().ItemSpacing.X;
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

    /// <summary>Draws a rounded surface card of fixed height with inner padding on every side.</summary>
    /// <remarks><paramref name="width"/> is the card's outer width; -1 fills the available width.</remarks>
    public static void Card(string id, float height, Action body, Vector4? background = null, bool scroll = true, float width = -1)
    {
        var pad = CardPadding;

        ImGui.PushStyleColor(ImGuiCol.ChildBg, background ?? Theme.Surface);
        using var outer = ImRaii.Child(id, new Vector2(width, height), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleColor();
        if (!outer)
        {
            return;
        }

        ImGui.SetCursorPos(pad);
        var flags = scroll ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

        // One that doesn't scroll reaches the card's foot, so that a small button on its last line isn't cut off.
        using var inner = ImRaii.Child($"{id}-inner", new Vector2(ImGui.GetContentRegionAvail().X - pad.X, height - (scroll ? pad.Y * 2 : pad.Y)), false, flags);
        if (inner)
        {
            // A tinted card lets the page through, so what stands on it keeps the page's own buttons.
            using var colours = background is { W: < 1 } ? null : Theme.OnPanel();
            body();
        }
    }

    /// <summary>
    /// Shows a tooltip that wraps at a readable width instead of one long line.
    /// </summary>
    public static void Tooltip(string? text)
    {
        if (CaretakerLight.Takes(text))
        {
            return;
        }

        // A tooltip opened while the icon font is pushed would draw its words as missing-glyph boxes.
        using var font = ImRaii.PushFont(UiBuilder.DefaultFont, ImGui.GetFont().Equals(UiBuilder.IconFont));
        using var tooltip = ImRaii.Tooltip();
        var wide = TooltipWide;
        ImGui.PushTextWrapPos(wide);
        ImGui.TextUnformatted(WholeNumbers(text ?? string.Empty, wide - ImGui.GetCursorPosX()));
        ImGui.PopTextWrapPos();
    }

    // Where a tooltip's lines end, from its left edge.
    private static float TooltipWide => ImGui.GetFontSize() * 22f;

    /// <summary>
    /// Shows the tooltip of a button in the window's header over the window's top edge, its words in line with the button.
    /// One at the mouse covers the buttons beside it. Without room on the screen it goes under them.
    /// </summary>
    /// <param name="text">Its words.</param>
    /// <param name="left">Where the button starts, on the screen.</param>
    /// <param name="under">Where the rows of buttons end, on the screen.</param>
    public static void HeaderTooltip(string text, float left, float under) => TooltipBeside(text, left, ImGui.GetWindowPos().Y, under, over: true);

    /// <summary>
    /// Shows the tooltip of the last thing that was drawn under it, for something that stands in a row: one at the mouse
    /// covers its neighbours. Without room on the screen it goes over the row.
    /// </summary>
    /// <param name="text">Its words.</param>
    public static void RowTooltip(string text) => TooltipBeside(text, ImGui.GetItemRectMin().X, ImGui.GetItemRectMin().Y, ImGui.GetItemRectMax().Y, over: false);

    // Over or under something on the screen, whichever has room, with its words in line with it.
    private static void TooltipBeside(string text, float left, float top, float bottom, bool over)
    {
        var pad = ImGui.GetStyle().WindowPadding;
        var room = TooltipWide - pad.X;
        var size = ImGui.CalcTextSize(WholeNumbers(text, room), false, room) + (pad * 2);
        var screen = ImGui.GetWindowViewport();
        var end = screen.WorkPos + screen.WorkSize;
        var gap = 6 * Scale;
        var above = top - gap - size.Y >= screen.WorkPos.Y;
        over = above && (over || bottom + gap + size.Y > end.Y);
        var x = Math.Max(screen.WorkPos.X, Math.Min(left - pad.X, end.X - size.X));
        ImGui.SetNextWindowPos(new Vector2(x, over ? top - gap : bottom + gap), ImGuiCond.Always, new Vector2(0, over ? 1 : 0));
        Tooltip(text);
    }

    /// <summary>Shows a tooltip while the last thing that was drawn is pointed at.</summary>
    public static void HoverTip(string text)
    {
        if (text.Length > 0 && ImGui.IsItemHovered())
        {
            Tooltip(text);
        }
    }

    /// <summary>Space between a card's edge and its content.</summary>
    public static Vector2 CardPadding => new Vector2(16, 14) * Scale;

    /// <summary>The card height that fits content of the given height without scrolling.</summary>
    public static float CardHeightFor(float contentHeight) => contentHeight + (CardPadding.Y * 2) + (2 * Scale);

    /// <summary>Draws a round tile with a Font Awesome icon in the middle.</summary>
    public static void IconTile(FontAwesomeIcon icon, Vector4 color)
    {
        var size = ImGui.GetFrameHeight() * 1.5f;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircleFilled(pos + new Vector2(size / 2), size / 2, U32(Theme.WithAlpha(color, 0.18f)));

        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            var glyph = icon.ToIconString();
            var glyphSize = ImGui.CalcTextSize(glyph);
            draw.AddText(pos + ((new Vector2(size, size) - glyphSize) / 2), U32(color), glyph);
        }

        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>Draws the district's round painting as large as <see cref="IconTile"/>, with a tooltip naming it.</summary>
    public static void DistrictTile(ResidentialDistrict district)
    {
        var size = ImGui.GetFrameHeight() * 1.5f;
        Disc(district, ImGui.GetCursorScreenPos(), size);
        ImGui.Dummy(new Vector2(size, size));
        if (ImGui.IsItemHovered())
        {
            Tooltip(HousingInfo.Name(district));
        }
    }

    /// <summary>Draws a district's round painting at a place on the screen.</summary>
    public static void Disc(ResidentialDistrict district, Vector2 at, float size)
    {
        if (Landscape.Paintings.Get(Picture.Disc(district), size) is { } wrap)
        {
            ImGui.GetWindowDrawList().AddImageRounded(wrap.Handle, at, at + new Vector2(size), Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One), size / 2);
        }
    }

    /// <summary>Width of <see cref="DrawTilde"/> for the current font, gap after it included.</summary>
    public static float TildeWidth() => ImGui.CalcTextSize("0").X * 1.25f;

    /// <summary>
    /// A "~" drawn as a wave as wide as a digit and centred on the digits' height. The game font's own "~" is tiny and
    /// sits up high like a superscript (Renomaly, 2026-12-11). Top-left is the text line's top-left, in screen space.
    /// </summary>
    public static void DrawTilde(Vector2 topLeft, Vector4 colour)
    {
        var width = ImGui.CalcTextSize("0").X;
        var amplitude = width * 0.16f;
        var middle = topLeft.Y + (ImGui.GetTextLineHeight() * 0.52f);
        var thickness = Math.Max(1.2f * Scale, width * 0.18f);
        var col = ImGui.GetColorU32(colour);
        var draw = ImGui.GetWindowDrawList();
        const int steps = 14;
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            draw.PathLineTo(new Vector2(topLeft.X + (t * width), middle - (MathF.Sin(t * MathF.PI * 2) * amplitude)));
        }

        draw.PathStroke(col, ImDrawFlags.None, thickness);
    }

    /// <summary><see cref="DrawTilde"/> as a layout item at the cursor; follow it with SameLine(0, 0).</summary>
    public static void Tilde(Vector4 colour)
    {
        DrawTilde(ImGui.GetCursorScreenPos(), colour);
        ImGui.Dummy(new Vector2(TildeWidth(), ImGui.GetTextLineHeight()));
    }

    /// <summary>
    /// Draws the logo, the plugin's icon at 128 px (images/title-logo.png), once it has been read. icon.png itself isn't in the
    /// release zip, because the packager takes it out for the installer.
    /// </summary>
    /// <param name="at">Its upper left corner on the screen, or null to only have it ready.</param>
    /// <param name="width">How wide it is, in pixels.</param>
    public static void Logo(Vector2? at, float width)
    {
        var path = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "images", "title-logo.png");
        if (Landscape.Paintings.Photo(path, width) is { } logo && at is { } from)
        {
            ImGui.GetWindowDrawList().AddImageRounded(logo.Handle, from, from + new Vector2(width), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 0.23f * width);
        }
    }

    /// <summary>Draws a filled rounded block with two lines of text, sized to <paramref name="size"/>.</summary>
    public static void Block(Vector2 size, Vector4 color, string title, string detail)
    {
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, U32(Theme.WithAlpha(color, 0.16f)), 10 * Scale);

        var pad = new Vector2(12, 7) * Scale;
        DrawName(draw, pos + pad, title, color);
        draw.AddText(pos + pad + new Vector2(0, ImGui.GetTextLineHeightWithSpacing()), U32(Theme.Text), detail);
        ImGui.Dummy(size);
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

    private static string? numberBoxId;
    private static string numberBoxText = string.Empty;

    /// <summary>
    /// A whole-number box that shows thousands separators (100,000) when it isn't being typed in (Renomaly,
    /// 2026-12-14). Returns true when the value changed.
    /// </summary>
    /// <param name="hint">Grey text shown instead of 0, such as "Off", or null to show 0.</param>
    public static bool NumberBox(string id, ref int value, int min, int max, string? hint = null) =>
        NumberBox(id, ref value, min, max, hint, 16, ImGuiInputTextFlags.None);

    private static bool NumberBox(string id, ref int value, int min, int max, string? hint, int letters, ImGuiInputTextFlags more)
    {
        var editing = numberBoxId == id;
        var text = editing ? numberBoxText : hint is not null && value == 0 ? string.Empty : Digits(value);
        var changed = false;
        var flags = ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.AutoSelectAll | more;
        if (hint is not null ? ImGui.InputTextWithHint(id, hint, ref text, letters, flags) : ImGui.InputText(id, ref text, letters, flags))
        {
            var digits = new string(text.Where(char.IsDigit).ToArray());
            var parsed = digits.Length == 0 ? 0 : long.TryParse(digits, out var number) ? number : max;
            var clamped = (int)Math.Clamp(parsed, min, max);
            changed = clamped != value;
            value = clamped;
            numberBoxId = id;
            numberBoxText = text;
        }

        if (ImGui.IsItemActive())
        {
            if (!editing && numberBoxId != id)
            {
                numberBoxId = id;
                numberBoxText = text;
            }
        }
        else if (editing)
        {
            numberBoxId = null;
        }

        return changed;
    }

    // The number being counted or typed, and when it was last drawn: one whose page was left doesn't count later.
    private static (uint Key, int Number, int Frame)? counting;

    private static int? Counted(uint key) => counting is { } now && now.Key == key && ImGui.GetFrameCount() - now.Frame <= 1 ? now.Number : null;

    // Keeps a number for as long as it's being changed, then hands it over. Returns whether it's another one.
    private static bool HandOver(uint key, int number, bool busy, ref int value)
    {
        if (busy)
        {
            counting = (key, number, ImGui.GetFrameCount());
            return false;
        }

        if (counting?.Key == key)
        {
            counting = null;
        }

        var changed = number != value;
        value = number;
        return changed;
    }

    /// <summary>
    /// A number on a pill with a minus and a plus at its sides. Holding one of them down goes on counting, and the number
    /// itself can be typed over. Returns true once it has changed: when the button is let go, or the number is left. Every
    /// change saves and plans again, which is too much work to do for each step.
    /// </summary>
    /// <param name="id">The number's id, one of its own on the page.</param>
    /// <param name="value">The number.</param>
    /// <param name="min">The least it can be.</param>
    /// <param name="max">The most it can be.</param>
    /// <param name="inForm">Whether it stands among a form's boxes, and is as tall as they are.</param>
    /// <param name="steps">Gets the next number that can be chosen from the one before and the one that was asked for, or null when every number can.</param>
    public static bool Stepper(string id, ref int value, int min, int max, bool inForm = false, Func<int, int, int>? steps = null)
    {
        using var pushed = ImRaii.PushId(id);
        using var font = Theme.Fonts.Strong.Push();
        var key = ImGui.GetID("number");
        var number = Counted(key) ?? value;
        var before = number;
        var busy = false;
        var at = ImGui.GetCursorScreenPos();

        // As wide as what's typed so far, with no more digits than the highest number has.
        var box = $"##{id}-number";
        var digits = ImGui.CalcTextSize(numberBoxId == box ? numberBoxText : Digits(number)).X;
        var (side, middle, tall) = (StepSide, StepMiddle(digits), inForm ? ImGui.GetFrameHeight() : 26 * Scale);
        var size = new Vector2((2 * side) + middle, tall);
        ImGui.GetWindowDrawList().AddRectFilled(at, at + size, ImGui.GetColorU32(ImGuiCol.FrameBg), tall / 2);

        number -= Step("less", at, FontAwesomeIcon.Minus, number > min) ? 1 : 0;
        number += Step("more", at + new Vector2(side + middle, 0), FontAwesomeIcon.Plus, number < max) ? 1 : 0;
        ImGui.SetCursorScreenPos(at + new Vector2(side, 0));
        ImGui.SetNextItemWidth(middle);
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2((middle - digits) / 2, (tall - ImGui.GetTextLineHeight()) / 2)))
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero))
        {
            // The box is as narrow as its number, so ImGui would scroll the first digit out of it as the second one comes in.
            NumberBox(box, ref number, min, max, null, Digits(max).Length, ImGuiInputTextFlags.NoHorizontalScroll);
        }

        number = number == before ? number : steps?.Invoke(before, number) ?? number;
        busy |= ImGui.IsItemActive();
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(size);
        return HandOver(key, number, busy, ref value);

        bool Step(string name, Vector2 from, FontAwesomeIcon icon, bool can)
        {
            ImGui.SetCursorScreenPos(from);
            ImGui.PushButtonRepeat(true);
            var clicked = ImGui.InvisibleButton(name, new Vector2(side, tall)) && can;
            ImGui.PopButtonRepeat();
            busy |= ImGui.IsItemActive();
            var hovered = can && ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            Outline(from, from + new Vector2(side, tall), tall / 2);
            new Lettering(ImGui.GetWindowDrawList(), from).Icon(icon, 14, tall / Scale / 2, 10, !can ? Theme.Faint : hovered ? Theme.Text : Theme.Muted);
            return clicked;
        }
    }

    /// <summary>
    /// A number in a soft field that opens for a new one when it's clicked (Renomaly, 2026-12-24). Returns whether another
    /// one was typed: on Enter, or when the field is left. Escape keeps the old one.
    /// </summary>
    /// <param name="pen">Where it's drawn.</param>
    /// <param name="id">Its id, one of its own on the page.</param>
    /// <param name="value">The number.</param>
    /// <param name="max">The most it can be.</param>
    /// <param name="font">The number's typeface.</param>
    /// <param name="look">Where it stands and what it shows.</param>
    /// <param name="start">Where it starts.</param>
    /// <param name="end">Where it ends.</param>
    public static bool AmountBox(Lettering pen, string id, ref int value, int max, IFontHandle font, in AmountLook look, out float start, out float end)
    {
        var key = ImGui.GetID(id);
        var number = Counted(key) ?? value;
        var box = $"##{id}";
        var typing = numberBoxId == box;
        var place = PlaceOf(pen, font, typing ? numberBoxText : Digits(number), typing, look);
        (start, end) = (place.Start, place.End);
        ImGui.SetCursorScreenPos(place.From);
        ImGui.SetNextItemWidth(place.To.X - place.From.X);
        using (font.Push())
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2((place.Digits - place.Start) * Scale, (place.To.Y - place.From.Y - ImGui.GetTextLineHeight()) / 2)).Push(ImGuiStyleVar.FrameRounding, 7 * Scale))
        using (ImRaii.PushColor(ImGuiCol.FrameBg, typing || (ImGui.IsMouseHoveringRect(place.From, place.To) && ImGui.IsWindowHovered()) ? Theme.Surface3 : Theme.Surface2).Push(ImGuiCol.Text, Vector4.Zero, !typing))
        {
            NumberBox(box, ref number, 0, max, null, Digits(max).Length, ImGuiInputTextFlags.NoHorizontalScroll);
        }

        var active = ImGui.IsItemActive();
        Outline(place.From, place.To, 7 * Scale);
        if (typing)
        {
            ImGui.GetWindowDrawList().AddRect(place.From, place.To, U32(Theme.Accent), 7 * Scale, ImDrawFlags.None, 1.5f * Scale);
        }

        WriteAmount(pen, font, typing ? null : Digits(number), place, look);
        return HandOver(key, number, active, ref value);
    }

    /// <summary>The same field for a number that is changed somewhere else. Returns whether it's clicked.</summary>
    /// <param name="pen">Where it's drawn.</param>
    /// <param name="id">Its id, one of its own on the page.</param>
    /// <param name="number">The number.</param>
    /// <param name="font">The number's typeface.</param>
    /// <param name="look">Where it stands and what it shows.</param>
    /// <param name="start">Where it starts.</param>
    /// <param name="end">Where it ends.</param>
    public static bool AmountButton(Lettering pen, string id, int number, IFontHandle font, in AmountLook look, out float start, out float end)
    {
        var place = PlaceOf(pen, font, Digits(number), false, look);
        (start, end) = (place.Start, place.End);
        ImGui.SetCursorScreenPos(place.From);
        var clicked = ImGui.InvisibleButton($"##{id}", place.To - place.From);
        var hovered = ImGui.IsItemHovered();
        ImGui.GetWindowDrawList().AddRectFilled(place.From, place.To, U32(hovered ? Theme.Surface3 : Theme.Surface2), 7 * Scale);
        Outline(place.From, place.To, 7 * Scale);
        WriteAmount(pen, font, Digits(number), place, look);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    /// <summary>Gets whether a number is being typed into an <see cref="AmountBox"/>.</summary>
    /// <param name="id">The field's id.</param>
    public static bool IsTyping(string id) => numberBoxId == $"##{id}";

    // Where a field stands: its two ends, the first digit and its corners.
    private readonly record struct AmountPlace(float Start, float End, float Digits, Vector2 From, Vector2 To);

    private static AmountPlace PlaceOf(Lettering pen, IFontHandle font, string number, bool typing, in AmountLook look)
    {
        const float Pad = 9;
        var digits = pen.Width(font, number);
        var sign = look.Sign.Length > 0 ? pen.Width(font, look.Sign) + 1 : 0;
        var after = typing || look.After.Length == 0 ? 0 : pen.Width(font, look.After);
        var wide = Math.Max(look.Wide, sign + digits + after + (2 * Pad));
        var (start, end) = look.FromRight ? (look.X - wide, look.X) : (look.X, look.X + wide);
        return new AmountPlace(start, end, end - Pad - after - digits, pen.At(start, look.Middle - (look.Tall / 2)), pen.At(end, look.Middle + (look.Tall / 2)));
    }

    // What stands in a field: while the number is being typed, only what comes before it.
    private static void WriteAmount(Lettering pen, IFontHandle font, string? number, in AmountPlace place, in AmountLook look)
    {
        var (top, line) = (look.Middle - (look.Tall / 2), look.Tall);
        if (number is not null)
        {
            pen.Write(font, pen.Write(font, place.Digits, top, line, look.Ink, number), top, line, Theme.Muted, look.After);
        }

        if (look.Sign.Length > 0)
        {
            pen.Write(font, place.Digits - pen.Width(font, look.Sign) - 1, top, line, Theme.Muted, look.Sign);
        }
    }

    /// <summary>Gets how wide <see cref="Stepper"/> draws with a number.</summary>
    public static float StepperWidth(int value)
    {
        using var font = Theme.Fonts.Strong.Push();
        return (2 * StepSide) + StepMiddle(ImGui.CalcTextSize(Digits(value)).X);
    }

    // The room for a stepper's minus or plus, and for a number this wide between them.
    private static float StepSide => 28 * Scale;

    private static float StepMiddle(float digits) => Math.Max(digits, 18 * Scale) + (2 * Scale);

    private static string Digits(int number) => number.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>How an <see cref="AmountBox"/> looks.</summary>
    /// <param name="X">Its left end, or its right one.</param>
    /// <param name="FromRight">Whether <paramref name="X"/> is its right end.</param>
    /// <param name="Middle">The height of its middle.</param>
    /// <param name="Tall">How tall it is.</param>
    /// <param name="Wide">How wide it is at least.</param>
    /// <param name="Ink">The number's colour.</param>
    /// <param name="Sign">What stands before the number.</param>
    /// <param name="After">What stands after it while nothing is typed.</param>
    public readonly record struct AmountLook(float X, bool FromRight, float Middle, float Tall, float Wide, Vector4 Ink, string Sign = "", string After = "");

    /// <summary>One part of a <see cref="SegmentSwitch"/>: text (or a FontAwesome icon string), an optional grey count and a hover.</summary>
    /// <param name="Label">The text, or an icon's string when <paramref name="Icon"/> is true.</param>
    /// <param name="Count">A count shown beside the label, or null.</param>
    /// <param name="Tip">The hover text, or null.</param>
    /// <param name="Icon">True to draw the label with the icon font.</param>
    /// <param name="Off">Whether it can't be picked now. Its hover text says why.</param>
    public readonly record struct Segment(string Label, string? Count = null, string? Tip = null, bool Icon = false, bool Off = false);

    /// <summary>Gets how wide <see cref="SegmentSwitch"/> draws these segments.</summary>
    public static float SegmentSwitchWidth(IReadOnlyList<Segment> segments) =>
        segments.Sum(SegmentWidth) + (SwitchInset * 2);

    private static float SwitchInset => 3 * Scale;

    private static float SegmentWidth(Segment segment)
    {
        float label;
        using (SegmentFont(segment, on: true).Push())
        {
            label = ImGui.CalcTextSize(segment.Label).X;
        }

        var count = segment.Count is null ? 0 : (5 * Scale) + ImGui.CalcTextSize(segment.Count).X;
        return label + count + (SegmentPad(segment) * 2);
    }

    // Small letters where the buttons around it have them.
    private static IFontHandle SegmentFont(Segment segment, bool on) =>
        segment.Icon ? Plugin.PluginInterface.UiBuilder.IconFontHandle
        : on ? ButtonFont : smallButtons ? Theme.Fonts.Note : Theme.Fonts.Body;

    private static float SegmentPad(Segment segment) => (segment.Icon ? 9 : smallButtons ? 12 : 11) * Scale;

    /// <summary>
    /// A compact joined switch: one rounded track with the chosen part filled in off-white (Renomaly approved
    /// plots-toolbar-concept.png, 2026-12-17, for the Plots cycle and view pickers; tabs keep <see cref="UnderlineTabs"/>).
    /// Frame height, so it lines up with buttons. Returns true when the player picks another part.
    /// </summary>
    public static bool SegmentSwitch(string id, IReadOnlyList<Segment> segments, ref int selected)
    {
        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var inset = SwitchInset;
        var total = SegmentSwitchWidth(segments);
        draw.AddRectFilled(start, start + new Vector2(total, height), U32(Theme.Surface2), height / 2);

        var x = start.X + inset;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var width = SegmentWidth(segment);
            var min = new Vector2(x, start.Y + inset);
            var max = new Vector2(x + width, start.Y + height - inset);
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##{id}-seg-{i}", max - min);
#if TEST_COMMANDS
            if (!segment.Icon)
            {
                Qa.TestHook.Press($"{id}.{segment.Label}", ref clicked, selected == i);
            }
#endif
            if (clicked && selected != i && !segment.Off)
            {
                selected = i;
                changed = true;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(segment.Off ? ImGuiMouseCursor.Arrow : ImGuiMouseCursor.Hand);
                if (segment.Tip is not null)
                {
                    Tooltip(segment.Tip);
                }
            }

            var on = selected == i;
            if (on || (hovered && !segment.Off))
            {
                draw.AddRectFilled(min, max, U32(on ? Theme.Plain : Theme.Surface3), (max.Y - min.Y) / 2);
            }

            Outline(min, max, (max.Y - min.Y) / 2);
            float label;
            using (SegmentFont(segment, on: true).Push())
            {
                label = ImGui.CalcTextSize(segment.Label).X;
            }

            var textX = x + SegmentPad(segment);
            using (SegmentFont(segment, on).Push())
            {
                var size = ImGui.CalcTextSize(segment.Label);
                draw.AddText(new Vector2(MathF.Round(textX + ((label - size.X) / 2)), start.Y + ((height - size.Y) / 2)), U32(on ? Theme.OnAccent : segment.Off ? Theme.Muted : Theme.Text), segment.Label);
                size.X = label;
                textX += size.X;
            }

            if (segment.Count is not null)
            {
                var size = ImGui.CalcTextSize(segment.Count);
                draw.AddText(
                    new Vector2(textX + (5 * Scale), start.Y + ((height - size.Y) / 2)),
                    U32(on ? Theme.OnAccent : Theme.Muted),
                    segment.Count);
            }

            x += width;
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(total, height));
        return changed;
    }

    /// <summary>Gets how wide <see cref="RemovableChip"/> draws.</summary>
    public static float RemovableChipWidth(string label, string value)
    {
        var width = 40 * Scale;
        if (label.Length > 0)
        {
            width += NoteWidth(label) + (5 * Scale);
        }

        using var font = Theme.Fonts.NoteStrong.Push();
        return width + ImGui.CalcTextSize(value).X;
    }

    /// <summary>
    /// A chip for something that was picked, such as a filter: off-white like every chip that's on, with a small cross at
    /// its end. It takes the height of a button. Returns true when the cross is clicked; a click elsewhere does nothing.
    /// </summary>
    /// <param name="id">The cross's id.</param>
    /// <param name="label">What it's about, quieter, or empty.</param>
    /// <param name="value">What was picked.</param>
    /// <param name="tip">What the cross does.</param>
    public static bool RemovableChip(string id, string label, string value, string tip)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(RemovableChipWidth(label, value), ImGui.GetFrameHeight());
        var tall = ChipHeight;
        var top = start + new Vector2(0, (size.Y - tall) / 2);
        var cross = 26 * Scale;
        ImGui.SetCursorScreenPos(top + new Vector2(size.X - cross, 0));
        var clicked = ImGui.InvisibleButton(id, new Vector2(cross, tall));
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(top, top + new Vector2(size.X, tall), U32(hovered ? Theme.Text : Theme.Plain), tall / 2);

        var middle = start.Y + (size.Y / 2);
        var x = start.X + (12 * Scale);
        if (label.Length > 0)
        {
            using var font = Theme.Fonts.Note.Push();
            var text = ImGui.CalcTextSize(label);
            draw.AddText(new Vector2(x, MathF.Round(middle - (text.Y / 2))), U32(Theme.WithAlpha(Theme.OnAccent, 0.75f)), label);
            x += text.X + (5 * Scale);
        }

        using (Theme.Fonts.NoteStrong.Push())
        {
            draw.AddText(new Vector2(x, MathF.Round(middle - (ImGui.GetTextLineHeight() / 2))), U32(Theme.OnAccent), value);
        }

        DrawIcon(FontAwesomeIcon.Times, new Vector2(start.X + size.X - (15 * Scale), middle), (hovered ? 11 : 10) * Scale, U32(hovered ? Theme.OnAccent : Theme.WithAlpha(Theme.OnAccent, 0.75f)));
        Outline(top, top + new Vector2(size.X, tall), tall / 2);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Tooltip(tip);
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(size);
        return clicked;
    }
}
