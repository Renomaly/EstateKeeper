using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>Small custom-drawn controls that give EstateKeeper a modern look.</summary>
internal static class Widgets
{
    /// <summary>
    /// Draws a plot's Travel button, or Stop while a trip is under way, always as wide as "Travel" so it doesn't jump
    /// to another row when the label changes (PR 72 QA: a second click in the same place missed it).
    /// </summary>
    /// <remarks>Dalamud multiplies the size by the UI scale itself, so it's passed unscaled; 0 is a button's usual height.</remarks>
    public static bool TravelButton(bool busy, FontAwesomeIcon travelIcon, string id) =>
        Dalamud.Interface.Components.ImGuiComponents.IconButtonWithText(
            busy ? FontAwesomeIcon.Stop : travelIcon,
            (busy ? "Stop" : "Travel") + id,
            new Vector2(TravelButtonWidth(travelIcon) / Scale, 0));

    /// <summary>Gets the width of <see cref="TravelButton"/>, the same for Travel and Stop.</summary>
    public static float TravelButtonWidth(FontAwesomeIcon travelIcon) => Math.Max(
        Dalamud.Interface.Components.ImGuiComponents.GetIconButtonWithTextWidth(travelIcon, "Travel"),
        Dalamud.Interface.Components.ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Stop, "Stop"));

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

    /// <summary>Draws text that acts as a link: accent coloured, underlined on hover. Returns true when clicked.</summary>
    public static bool LinkText(string text)
    {
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(text);
        var clicked = ImGui.InvisibleButton($"##link-{text}", size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddText(pos, U32(hovered ? Theme.AccentHover : Theme.Accent), text);
        if (hovered)
        {
            draw.AddLine(pos + new Vector2(0, size.Y), pos + size, U32(Theme.AccentHover));
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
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
    public static bool IconButton(string id, FontAwesomeIcon icon)
    {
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
    public static float PillWidth(string text) => ImGui.CalcTextSize(text).X + (18 * Scale);

    /// <summary>Gets the height of a <see cref="Pill"/>.</summary>
    public static float PillHeight => ImGui.GetTextLineHeight() + (6 * Scale);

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

    /// <summary>Draws a bar split into two coloured parts in proportion to <paramref name="first"/> and <paramref name="second"/>.</summary>
    public static void SplitBar(double first, double second, Vector4 firstColor, Vector4 secondColor)
    {
        var height = 8 * Scale;
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(width, height), U32(Theme.Surface3), height / 2);
        var total = Math.Max(0, first) + Math.Max(0, second);
        if (total > 0)
        {
            var split = (float)(Math.Max(0, first) / total) * width;
            var gap = first > 0 && second > 0 ? 2 * Scale : 0;
            if (split > 0)
            {
                draw.AddRectFilled(pos, pos + new Vector2(Math.Max(split - (gap / 2), height), height), U32(firstColor), height / 2);
            }

            if (split < width)
            {
                draw.AddRectFilled(pos + new Vector2(Math.Min(split + (gap / 2), width - height), 0), pos + new Vector2(width, height), U32(secondColor), height / 2);
            }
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

    /// <summary>
    /// Tabs as plain text over a thin line, the open one bright with an accent underline (Renomaly approved
    /// underline-tabs-concept.png, 2026-12-15: one tab style everywhere). An optional count sits beside a label in grey.
    /// Draws in the current font, so push a bigger one for a main tab bar. Wraps onto another row when narrow.
    /// Returns true when the player picks another tab.
    /// </summary>
    public static bool UnderlineTabs(string id, IReadOnlyList<string> labels, ref int selected, IReadOnlyList<string?>? counts = null, IReadOnlyList<string?>? pills = null)
    {
        // A small pill after a label, such as Shopping's BETA (Renomaly approved estatekeeper/general-shopping-list-concept.png, 2026-12-17).
        var font = ImGui.GetFont();
        var pillSize = ImGui.GetFontSize() * 0.6f;
        float PillWidth(int i) => pills is not null && i < pills.Count && pills[i] is { } p
            ? (7 * Scale) + (ImGui.CalcTextSize(p).X * 0.6f) + (10 * Scale)
            : 0;
        var changed = false;
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = 22 * Scale;
        var countGap = 5 * Scale;
        var padY = 5 * Scale;
        var thick = 2 * Scale;
        var height = ImGui.GetTextLineHeight() + (padY * 2) + thick;
        var x = start.X;
        var y = start.Y;
        for (var i = 0; i < labels.Count; i++)
        {
            var label = labels[i];
            var count = counts is not null && i < counts.Count ? counts[i] : null;
            var width = ImGui.CalcTextSize(label).X + (count is null ? 0 : countGap + ImGui.CalcTextSize(count).X) + PillWidth(i);
            if (i > 0 && x + width > start.X + avail)
            {
                draw.AddLine(new Vector2(start.X, y + height - 0.5f), new Vector2(start.X + avail, y + height - 0.5f), U32(Theme.Border));
                x = start.X;
                y += height + (2 * Scale);
            }

            ImGui.SetCursorScreenPos(new Vector2(x, y));
            var clicked = ImGui.InvisibleButton($"##{id}-tab-{i}", new Vector2(Math.Max(1, width), height));
#if QA_BUILD
            Qa.TestHook.Press($"{id}.{label}", ref clicked, i == selected);
#endif
            if (clicked && selected != i)
            {
                selected = i;
                changed = true;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            var active = i == selected;
            var colour = active ? Theme.Text : hovered ? Theme.WithAlpha(Theme.Text, 0.85f) : Theme.Muted;
            draw.AddText(new Vector2(x, y + padY), U32(colour), label);
            if (active)
            {
                // Faux bold: the same text again, a hair to the right.
                draw.AddText(new Vector2(x + Math.Max(0.6f, 0.6f * Scale), y + padY), U32(colour), label);
            }

            if (count is not null)
            {
                draw.AddText(new Vector2(x + ImGui.CalcTextSize(label).X + countGap, y + padY), U32(Theme.Faint), count);
            }

            if (pills is not null && i < pills.Count && pills[i] is { } pill)
            {
                var textSize = ImGui.CalcTextSize(pill) * 0.6f;
                var px = x + width - PillWidth(i) + (7 * Scale);
                var lineH = ImGui.GetTextLineHeight();
                var py = y + padY + ((lineH - textSize.Y - (4 * Scale)) / 2);
                var box = new Vector2(textSize.X + (10 * Scale), textSize.Y + (4 * Scale));
                draw.AddRectFilled(new Vector2(px, py), new Vector2(px, py) + box, U32(Theme.WithAlpha(Theme.Accent, 0.28f)), 4 * Scale);
                draw.AddText(font, pillSize, new Vector2(px + (5 * Scale), py + (2 * Scale)), U32(Theme.Accent), pill);
            }

            x += width + gap;
        }

        draw.AddLine(new Vector2(start.X, y + height - 0.5f), new Vector2(start.X + avail, y + height - 0.5f), U32(Theme.Border));

        // The underline goes on top of the line, under the open tab.
        var ux = start.X;
        var uy = start.Y;
        for (var i = 0; i < labels.Count; i++)
        {
            var count = counts is not null && i < counts.Count ? counts[i] : null;
            var width = ImGui.CalcTextSize(labels[i]).X + (count is null ? 0 : countGap + ImGui.CalcTextSize(count).X) + PillWidth(i);
            if (i > 0 && ux + width > start.X + avail)
            {
                ux = start.X;
                uy += height + (2 * Scale);
            }

            if (i == selected)
            {
                draw.AddRectFilled(new Vector2(ux, uy + height - thick), new Vector2(ux + width, uy + height), U32(Theme.Accent), thick / 2);
            }

            ux += width + gap;
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, y + height));
        ImGui.Dummy(new Vector2(avail, 4 * Scale));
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
    /// <param name="color">The dot's colour.</param>
    /// <param name="besideButton">True on a line whose text is lowered to match a button (AlignTextToFramePadding).</param>
    public static void Dot(Vector4 color, bool besideButton = false)
    {
        var size = new Vector2(ImGui.GetTextLineHeight(), besideButton ? ImGui.GetFrameHeight() : ImGui.GetTextLineHeight());
        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddCircleFilled(pos + (size / 2), 4 * Scale, U32(color));
        ImGui.Dummy(size);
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

    /// <summary>Coloured text that wraps at the right edge of the space left, so a card never cuts it off.</summary>
    public static void WrappedText(Vector4 colour, string text)
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextColored(colour, text);
        ImGui.PopTextWrapPos();
    }

    /// <summary>Draws muted text that wraps at the window edge.</summary>
    public static void Hint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>Moves to the same line, flush with the right edge, for an item <paramref name="width"/> wide.</summary>
    /// <summary>Width left on the current line after the last item, before the content edge.</summary>
    /// <remarks>Call it right after drawing an item, before SameLine: it measures from the item's right edge.</remarks>
    public static float FreeAfterLastItem()
    {
        var start = ImGui.GetCursorScreenPos().X;
        var right = start + ImGui.GetContentRegionAvail().X;
        return right - ImGui.GetItemRectMax().X - ImGui.GetStyle().ItemSpacing.X;
    }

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
        using var inner = ImRaii.Child($"{id}-inner", new Vector2(ImGui.GetContentRegionAvail().X - pad.X, height - (pad.Y * 2)), false, flags);
        if (inner)
        {
            body();
        }
    }

    /// <summary>
    /// Shows a tooltip that wraps at a readable width instead of one long line.
    /// </summary>
    public static void Tooltip(string? text)
    {
        // A tooltip opened while the icon font is pushed would draw its words as missing-glyph boxes.
        using var font = ImRaii.PushFont(UiBuilder.DefaultFont, ImGui.GetFont().Equals(UiBuilder.IconFont));
        using var tooltip = ImRaii.Tooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 22f);
        ImGui.TextUnformatted(text ?? string.Empty);
        ImGui.PopTextWrapPos();
    }

    /// <summary>Space between a card's edge and its content.</summary>
    public static Vector2 CardPadding => new Vector2(16, 14) * Scale;

    /// <summary>The card height that fits content of the given height without scrolling.</summary>
    public static float CardHeightFor(float contentHeight) => contentHeight + (CardPadding.Y * 2) + (2 * Scale);

    /// <summary>Draws a rounded square tile with a Font Awesome icon in the middle.</summary>
    public static void IconTile(FontAwesomeIcon icon, Vector4 color)
    {
        var size = ImGui.GetFrameHeight() * 1.5f;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(size, size), U32(Theme.WithAlpha(color, 0.18f)), 8 * Scale);

        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
        {
            var glyph = icon.ToIconString();
            var glyphSize = ImGui.CalcTextSize(glyph);
            draw.AddText(pos + ((new Vector2(size, size) - glyphSize) / 2), U32(color), glyph);
        }

        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>Draws the district's picture in the same square as <see cref="IconTile"/>, with a tooltip naming it.</summary>
    public static void DistrictTile(ResidentialDistrict district)
    {
        var size = ImGui.GetFrameHeight() * 1.5f;
        var wrap = DistrictImage(district, compact: false);
        if (wrap is null)
        {
            IconTile(FontAwesomeIcon.MapMarkerAlt, Theme.Accent);
            return;
        }

        var pos = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddImageRounded(wrap.Handle, pos, pos + new Vector2(size, size), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 8 * Scale);
        ImGui.Dummy(new Vector2(size, size));
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(HousingInfo.Name(district));
        }
    }

    /// <summary>The district's compact icon, sized to a line of text, for tables and other tight rows.</summary>
    public static void DistrictIcon(ResidentialDistrict district)
    {
        var size = ImGui.GetTextLineHeight() * 1.15f;
        var wrap = DistrictImage(district, compact: true);
        var pos = ImGui.GetCursorScreenPos();
        pos.Y += (ImGui.GetTextLineHeight() - size) / 2;
        if (wrap is not null)
        {
            ImGui.GetWindowDrawList().AddImageRounded(wrap.Handle, pos, pos + new Vector2(size, size), Vector2.Zero, Vector2.One, 0xFFFFFFFF, 4 * Scale);
        }

        ImGui.Dummy(new Vector2(size, ImGui.GetTextLineHeight()));
    }

    /// <summary>Width of <see cref="DrawTilde"/> for the current font, gap after it included.</summary>
    public static float TildeWidth() => ImGui.GetTextLineHeight() * 0.62f;

    /// <summary>
    /// A "~" drawn as a wave as wide as a digit and centred on the digits' height. The game font's own "~" is tiny and
    /// sits up high like a superscript (Renomaly, 2026-12-11). Top-left is the text line's top-left, in screen space.
    /// </summary>
    public static void DrawTilde(Vector2 topLeft, Vector4 colour)
    {
        var h = ImGui.GetTextLineHeight();
        var width = h * 0.5f;
        var amplitude = h * 0.075f;
        var middle = topLeft.Y + (h * 0.54f);
        var thickness = Math.Max(1.2f * Scale, h * 0.085f);
        var col = ImGui.GetColorU32(colour);
        var draw = ImGui.GetWindowDrawList();
        const int steps = 14;
        var previous = new Vector2(topLeft.X, middle);
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (float)steps;
            var point = new Vector2(topLeft.X + (t * width), middle - (MathF.Sin(t * MathF.PI * 2) * amplitude));
            draw.AddLine(previous, point, col, thickness);
            previous = point;
        }
    }

    /// <summary>"FC only", "Personal only" or "FC or personal": what <see cref="BuyerIcons"/> shows, for its hover.</summary>
    public static string BuyersText(bool personal, bool freeCompany) => (personal, freeCompany) switch
    {
        (true, true) => "FC or personal",
        (false, true) => "FC only",
        (true, false) => "Personal only",
        _ => string.Empty,
    };

    private static float BuyerIconSize => ImGui.GetTextLineHeight() * 0.78f;

    // Gap between the personal and FC icons, widened from 3 (Renomaly, 2026-12-17).
    private const float BuyerIconGap = 5f;

    // The single person glyph is drawn larger than each figure in the two-person glyph, so it is scaled down to match
    // the front figure of the pair (Renomaly, 2026-12-12), bottoms lined up.
    private static float BuyerIconScale(FontAwesomeIcon icon) => icon == FontAwesomeIcon.User ? 0.8f : 1f;

    private static float BuyerIconWidth(FontAwesomeIcon icon)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            return ImGui.CalcTextSize(icon.ToIconString()).X * (BuyerIconSize * BuyerIconScale(icon) / ImGui.GetFontSize());
        }
    }

    /// <summary>Width of <see cref="DrawBuyerIcons"/>.</summary>
    public static float BuyerIconsWidth(bool personal, bool freeCompany)
    {
        var width = (personal ? BuyerIconWidth(FontAwesomeIcon.User) : 0) + (freeCompany ? BuyerIconWidth(FontAwesomeIcon.Users) : 0);
        return personal && freeCompany ? width + (BuyerIconGap * Scale) : width;
    }

    /// <summary>
    /// Who can buy a plot, as small icons (Renomaly's approved concept, 2026-12-12): one person for personal buyers,
    /// two for free companies, personal first when both can. Top-left is the text line's top-left, in screen space.
    /// Shows the words on hover. Returns the width drawn.
    /// </summary>
    public static unsafe float DrawBuyerIcons(Vector2 topLeft, bool personal, bool freeCompany, Vector4 colour)
    {
        if (!personal && !freeCompany)
        {
            return 0;
        }

        // The icons stand on the text's baseline, like the letters and numbers beside them. Centring them in the line
        // put them lower than the text, because the line keeps room below for descenders (Renomaly, 2026-12-14).
        var size = BuyerIconSize;
        var y = topLeft.Y + ((ImGui.GetTextLineHeight() - size) / 2) + (0.5f * Scale);
        var textFont = ImGui.GetFont();
        var baseline = topLeft.Y + (textFont.Ascent * (ImGui.GetFontSize() / textFont.FontSize));
        var iconFont = UiBuilder.IconFont;
        var x = topLeft.X;
        var draw = ImGui.GetWindowDrawList();
        var col = ImGui.GetColorU32(colour);
        foreach (var (shown, icon) in new[] { (personal, FontAwesomeIcon.User), (freeCompany, FontAwesomeIcon.Users) })
        {
            if (!shown)
            {
                continue;
            }

            var iconSize = size * BuyerIconScale(icon);
            ImFontGlyph* glyph = iconFont.FindGlyphNoFallback((ushort)icon);
            var top = glyph == null ? y + (size - iconSize) : MathF.Round(baseline - (glyph->Y1 * (iconSize / iconFont.FontSize)));
            draw.AddText(iconFont, iconSize, new Vector2(x, top), col, icon.ToIconString());
            x += BuyerIconWidth(icon) + (BuyerIconGap * Scale);
        }

        var width = BuyerIconsWidth(personal, freeCompany);
        if (ImGui.IsMouseHoveringRect(topLeft, topLeft + new Vector2(width, ImGui.GetTextLineHeight())) && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
        {
            Tooltip(BuyersText(personal, freeCompany));
        }

        return width;
    }

    /// <summary><see cref="DrawBuyerIcons"/> as a layout item at the cursor, after SameLine.</summary>
    public static void BuyerIcons(bool personal, bool freeCompany, Vector4 colour)
    {
        var at = ImGui.GetCursorScreenPos();
        DrawBuyerIcons(at, personal, freeCompany, colour);
        ImGui.Dummy(new Vector2(Math.Max(1, BuyerIconsWidth(personal, freeCompany)), ImGui.GetTextLineHeight()));
    }

    /// <summary><see cref="DrawTilde"/> as a layout item at the cursor; follow it with SameLine(0, 0).</summary>
    public static void Tilde(Vector4 colour)
    {
        DrawTilde(ImGui.GetCursorScreenPos(), colour);
        ImGui.Dummy(new Vector2(TildeWidth(), ImGui.GetTextLineHeight()));
    }

    private static Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? DistrictImage(ResidentialDistrict district, bool compact)
    {
        var file = district switch
        {
            ResidentialDistrict.Mist => "mist",
            ResidentialDistrict.LavenderBeds => "lavender-beds",
            ResidentialDistrict.Goblet => "goblet",
            ResidentialDistrict.Shirogane => "shirogane",
            _ => "empyreum",
        };
        var folder = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "images", "districts");
        var path = compact ? Path.Combine(folder, "compact", file + ".png") : Path.Combine(folder, file + ".png");
        return Plugin.TextureProvider.GetFromFile(path).GetWrapOrDefault();
    }

    /// <summary>
    /// Gets the title bar logo: the plugin icon's house and clock without its dark tile, 64 px (images/title-logo.png). icon.png itself isn't in the
    /// release zip, because the packager takes it out for the installer.
    /// </summary>
    public static Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? Logo()
    {
        var path = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "images", "title-logo.png");
        return Plugin.TextureProvider.GetFromFile(path).GetWrapOrDefault();
    }

    /// <summary>Draws a filled rounded block with two lines of text, sized to <paramref name="size"/>.</summary>
    public static void Block(Vector2 size, Vector4 color, string title, string detail)
    {
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, U32(color), 6 * Scale);

        var pad = new Vector2(10, 7) * Scale;
        draw.AddText(pos + pad, U32(Theme.Text), title);
        draw.AddText(pos + pad + new Vector2(0, ImGui.GetTextLineHeightWithSpacing()), U32(Theme.WithAlpha(Theme.Text, 0.85f)), detail);
        ImGui.Dummy(size);
    }

    /// <summary>Draws a stat tile: a small label above a large value.</summary>
    public static void StatTile(string id, float width, string label, string value, Vector4 valueColor, Func<IFontHandle> font)
    {
        var height = ImGui.GetTextLineHeight() * 3.6f;
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Surface);
        using var tile = ImRaii.Child(id, new Vector2(width, height), false);
        ImGui.PopStyleColor();
        if (!tile)
        {
            return;
        }

        ImGui.SetCursorPos(new Vector2(12, 8) * Scale);
        ImGui.TextColored(Theme.Muted, label);
        ImGui.SetCursorPosX(12 * Scale);
        using (font().Push())
        {
            ImGui.TextColored(valueColor, value);
        }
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
    public static bool NumberBox(string id, ref int value, int min, int max, string? hint = null)
    {
        var editing = numberBoxId == id;
        var text = editing ? numberBoxText : hint is not null && value == 0 ? string.Empty : value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        var changed = false;
        const ImGuiInputTextFlags flags = ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.AutoSelectAll;
        if (hint is not null ? ImGui.InputTextWithHint(id, hint, ref text, 16, flags) : ImGui.InputText(id, ref text, 16, flags))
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

    /// <summary>One part of a <see cref="SegmentSwitch"/>: text (or a FontAwesome icon string), an optional grey count and a hover.</summary>
    /// <param name="Label">The text, or an icon's string when <paramref name="Icon"/> is true.</param>
    /// <param name="Count">A count shown beside the label, or null.</param>
    /// <param name="Tip">The hover text, or null.</param>
    /// <param name="Icon">True to draw the label with the icon font.</param>
    public readonly record struct Segment(string Label, string? Count = null, string? Tip = null, bool Icon = false);

    /// <summary>Gets how wide <see cref="SegmentSwitch"/> draws these segments.</summary>
    public static float SegmentSwitchWidth(IReadOnlyList<Segment> segments) =>
        segments.Sum(SegmentWidth) + (SwitchInset * 2);

    private static float SwitchInset => 2 * Scale;

    private static float SegmentWidth(Segment segment)
    {
        float label;
        using (ImRaii.PushFont(UiBuilder.IconFont, segment.Icon))
        {
            label = ImGui.CalcTextSize(segment.Label).X;
        }

        var count = segment.Count is null ? 0 : (5 * Scale) + ImGui.CalcTextSize(segment.Count).X;
        return label + count + ((segment.Icon ? 9 : 11) * Scale * 2);
    }

    /// <summary>
    /// A compact joined switch: one rounded track with the chosen part filled in the accent colour (Renomaly approved
    /// plots-toolbar-concept.png, 2026-12-17, for the Browse cycle and view pickers; tabs keep <see cref="UnderlineTabs"/>).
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
        draw.AddRectFilled(start, start + new Vector2(total, height), U32(Theme.Surface2), 6 * Scale);

        var x = start.X + inset;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var width = SegmentWidth(segment);
            var min = new Vector2(x, start.Y + inset);
            var max = new Vector2(x + width, start.Y + height - inset);
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton($"##{id}-seg-{i}", max - min) && selected != i)
            {
                selected = i;
                changed = true;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (segment.Tip is not null)
                {
                    Tooltip(segment.Tip);
                }
            }

            var on = selected == i;
            if (on || hovered)
            {
                draw.AddRectFilled(min, max, U32(on ? Theme.Accent : Theme.Surface3), 5 * Scale);
            }

            var textX = x + ((segment.Icon ? 9 : 11) * Scale);
            using (ImRaii.PushFont(UiBuilder.IconFont, segment.Icon))
            {
                var size = ImGui.CalcTextSize(segment.Label);
                draw.AddText(new Vector2(textX, start.Y + ((height - size.Y) / 2)), U32(on ? Theme.OnAccent : Theme.Muted), segment.Label);
                textX += size.X;
            }

            if (segment.Count is not null)
            {
                var size = ImGui.CalcTextSize(segment.Count);
                draw.AddText(
                    new Vector2(textX + (5 * Scale), start.Y + ((height - size.Y) / 2)),
                    U32(on ? Theme.WithAlpha(Theme.OnAccent, 0.6f) : Theme.Faint),
                    segment.Count);
            }

            x += width;
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(total, height));
        return changed;
    }

    /// <summary>Gets how wide <see cref="ToolbarButton"/> draws.</summary>
    public static float ToolbarButtonWidth(FontAwesomeIcon icon, string? text, int badge = 0, string? suffix = null, FontAwesomeIcon? trailIcon = null)
    {
        float width;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            width = ImGui.CalcTextSize(icon.ToIconString()).X;
        }

        var gap = 7 * Scale;
        if (!string.IsNullOrEmpty(text))
        {
            width += gap + ImGui.CalcTextSize(text).X;
        }

        if (trailIcon is { } trail)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                width += (5 * Scale) + (ImGui.CalcTextSize(trail.ToIconString()).X * 0.8f);
            }
        }

        if (badge > 0)
        {
            width += gap + BadgeWidth(badge);
        }

        if (!string.IsNullOrEmpty(suffix))
        {
            width += (5 * Scale) + ImGui.CalcTextSize(suffix).X;
        }

        return width + (10 * Scale * 2);
    }

    private static float BadgeWidth(int badge) =>
        Math.Max(ImGui.GetTextLineHeight(), ImGui.CalcTextSize(badge.ToString(System.Globalization.CultureInfo.InvariantCulture)).X + (10 * Scale));

    /// <summary>
    /// A frame-height button with an icon, optional text, an optional count badge and an optional coloured suffix
    /// (like "· edited"). Filled with the accent colour while <paramref name="active"/>. Text null for icon only.
    /// Returns true when clicked.
    /// </summary>
    public static bool ToolbarButton(string id, FontAwesomeIcon icon, string? text, bool active, Vector4? iconColor = null, int badge = 0, string? suffix = null, Vector4? suffixColor = null, FontAwesomeIcon? trailIcon = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var width = ToolbarButtonWidth(icon, text, badge, suffix, trailIcon);
        var clicked = ImGui.InvisibleButton(id, new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var fill = active ? (hovered ? Theme.AccentHover : Theme.Accent) : (hovered ? Theme.Surface3 : Theme.Surface2);
        draw.AddRectFilled(start, start + new Vector2(width, height), U32(fill), ImGui.GetStyle().FrameRounding);

        var gap = 7 * Scale;
        var x = start.X + (10 * Scale);
        var textColor = active ? Theme.OnAccent : Theme.Text;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = icon.ToIconString();
            var size = ImGui.CalcTextSize(glyph);
            draw.AddText(new Vector2(x, start.Y + ((height - size.Y) / 2)), U32(active ? Theme.OnAccent : iconColor ?? Theme.Text), glyph);
            x += size.X;
        }

        var textY = start.Y + ((height - ImGui.GetTextLineHeight()) / 2);
        if (!string.IsNullOrEmpty(text))
        {
            x += gap;
            draw.AddText(new Vector2(x, textY), U32(textColor), text);
            x += ImGui.CalcTextSize(text).X;
        }

        // A small trailing icon, such as the bell of a saved search that alerts (Renomaly, 2026-12-17).
        if (trailIcon is { } trail)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                var glyph = trail.ToIconString();
                var font = ImGui.GetFont();
                var fontSize = ImGui.GetFontSize() * 0.8f;
                var size = ImGui.CalcTextSize(glyph) * 0.8f;
                x += 5 * Scale;
                draw.AddText(font, fontSize, new Vector2(x, start.Y + ((height - size.Y) / 2)), U32(active ? Theme.OnAccent : iconColor ?? Theme.Accent), glyph);
                x += size.X;
            }
        }

        if (badge > 0)
        {
            x += gap;
            var number = badge.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var badgeWidth = BadgeWidth(badge);
            var badgeHeight = ImGui.GetTextLineHeight();
            draw.AddRectFilled(new Vector2(x, textY), new Vector2(x + badgeWidth, textY + badgeHeight), U32(active ? Theme.OnAccent : Theme.Accent), badgeHeight / 2);
            draw.AddText(new Vector2(x + ((badgeWidth - ImGui.CalcTextSize(number).X) / 2), textY), U32(active ? Theme.Accent : Theme.OnAccent), number);
            x += badgeWidth;
        }

        if (!string.IsNullOrEmpty(suffix))
        {
            draw.AddText(new Vector2(x + (5 * Scale), textY), U32(suffixColor ?? Theme.Muted), suffix);
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    /// <summary>Gets how wide <see cref="RemovableChip"/> draws.</summary>
    public static float RemovableChipWidth(string label, string value) =>
        (label.Length > 0 ? ImGui.CalcTextSize(label).X + (5 * Scale) : 0) + ImGui.CalcTextSize(value).X + (8 * Scale) + ImGui.CalcTextSize("×").X + (20 * Scale);

    /// <summary>
    /// An applied-filter chip in EstateKeeper's usual chip style (the Settings timeline chips: frame height, 6px corners,
    /// accent fill because the filter is on), with a grey-ish label, the value, then a × that removes it.
    /// Returns true when the × is clicked; a click elsewhere on the chip does nothing.
    /// </summary>
    public static bool RemovableChip(string id, string label, string value, string tip)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var width = RemovableChipWidth(label, value);
        var crossWidth = ImGui.CalcTextSize("×").X;
        var crossStart = start.X + width - (10 * Scale) - crossWidth - (4 * Scale);

        // The × area is the button; draw after it so the hover can brighten the chip.
        ImGui.SetCursorScreenPos(new Vector2(crossStart, start.Y));
        var clicked = ImGui.InvisibleButton(id, new Vector2(start.X + width - crossStart, height));
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(start, start + new Vector2(width, height), U32(hovered ? Theme.AccentHover : Theme.Accent), 6 * Scale);

        var x = start.X + (10 * Scale);
        var y = start.Y + ((height - ImGui.GetTextLineHeight()) / 2);
        if (label.Length > 0)
        {
            draw.AddText(new Vector2(x, y), U32(Theme.WithAlpha(Theme.OnAccent, 0.65f)), label);
            x += ImGui.CalcTextSize(label).X + (5 * Scale);
        }

        draw.AddText(new Vector2(x, y), U32(Theme.OnAccent), value);
        draw.AddText(new Vector2(crossStart + (4 * Scale), y), U32(Theme.OnAccent), "×");
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Tooltip(tip);
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
        return clicked;
    }
}
