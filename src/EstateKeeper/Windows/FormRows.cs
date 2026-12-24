using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace EstateKeeper.Windows;

/// <summary>
/// The rows of a form that stands right on the page: a name at the left, then what's chosen, and amounts that end in one
/// line with room for a small arrow or cross after them. Every size is at 100% UI scale.
/// </summary>
/// <param name="pen">What to write with, from the page's corner.</param>
/// <param name="mark">What the names of its parts start with for DalamudQA.</param>
/// <param name="x">Where the rows start.</param>
/// <param name="y">Where the first row starts.</param>
/// <param name="width">How wide they are.</param>
internal sealed class FormRows(Lettering pen, string mark, float x, float y, float width)
{
    // The room for an arrow or a cross after an amount, and between two parts of a row.
    private const float After = 17, Gap = 7;
    private readonly float scale = ImGuiHelpers.GlobalScale;
    private readonly float tall = ImGui.GetFrameHeight() / ImGuiHelpers.GlobalScale;

    // The height of a line whose letters stand on the same pixel as those in the boxes and lists beside it.
    private readonly float letters = (ImGui.GetTextLineHeight() + (2 * MathF.Floor(ImGui.GetStyle().FramePadding.Y))) / ImGuiHelpers.GlobalScale;

    // Where the next part of this row starts, or null for right after the names.
    private float? next;
    private float top = Whole(pen, y);

    /// <summary>Gets the room for the names.</summary>
    public float Names { get; init; } = 98;

    /// <summary>
    /// Gets or sets where the row starts. That's always on a whole pixel, because the words of boxes and lists are drawn
    /// rounded down, and those beside them to the nearest one.
    /// </summary>
    public float Y
    {
        get => top;
        set => top = Whole(pen, value);
    }

    private static Fonts Fonts => Theme.Fonts;

    /// <summary>Goes on to the next row, with room before it.</summary>
    public void Next(float room = 0)
    {
        Y += tall + room;
        next = null;
    }

    public void Rule() => Widgets.Rule(pen.At(x, Y), width * scale);

    /// <summary>The name of a few rows that belong together.</summary>
    public void Group(string words)
    {
        pen.Write(Fonts.NoteStrong, x, Y, 21, Theme.Pale, words);
        Y += 23;
    }

    /// <summary>Sentences over the full width, with a link after them. Returns true when that's clicked.</summary>
    public bool Text(string words, string? link = null, Vector4? ink = null)
    {
        const float Line = 21;
        var end = x;
        foreach (var line in pen.Wrap(Fonts.Body, words, width))
        {
            end = pen.Write(Fonts.Body, x, Y, Line, ink ?? Theme.Text, line) + 8;
            Y += Line;
        }

        if (link is null)
        {
            return false;
        }

        if (end + pen.Width(Fonts.Medium, link) > x + width)
        {
            end = x;
            Y += Line;
        }

        ImGui.SetCursorScreenPos(pen.At(end, Y - (Line / 2)) - new Vector2(0, ImGui.GetTextLineHeight() / 2));
        var clicked = Widgets.LinkText(link);
        Mark(link.ToLowerInvariant().Replace(' ', '-'), ref clicked);
        return clicked;
    }

    /// <summary>A quieter sentence or two under a row, in line with what's chosen there.</summary>
    public void Note(string words, Vector4 ink)
    {
        foreach (var line in pen.Wrap(Fonts.Note, words, width - Names))
        {
            pen.Write(Fonts.Note, x + Names, Y, 18.9f, ink, line);
            Y += 18.9f;
        }

        Y += 3;
    }

    /// <summary>What a row is about.</summary>
    public void Name(string words) => pen.Write(Fonts.Body, x, Y, letters, Theme.Muted, words);

    /// <summary>A row's own words, up to the amount at its end.</summary>
    public void Title(string words, string amount) =>
        pen.Write(Fonts.Body, x, Y, letters, Theme.Text, pen.Fit(Fonts.Body, words, width - After - 12 - pen.Width(Fonts.Body, amount)));

    /// <summary>Words among what's chosen in a row.</summary>
    public void Words(string words, Vector4 ink) =>
        next = pen.Write(Fonts.Body, x + Here, Y, letters, ink, pen.Fit(Fonts.Body, words, width - Here)) - x + Gap;

    /// <summary>An amount at the end of the row, or nothing when it's empty.</summary>
    public void Amount(string words, Vector4 ink) => pen.Right(Fonts.Body, x + width - After, Y, letters, ink, words);

    /// <summary>A line of the sum: what it is, and how much.</summary>
    public void Sum(string words, long gil, IFontHandle font, Vector4 ink)
    {
        const float Line = 25;
        pen.Write(font, x, Y, Line, font == Fonts.Strong ? ink : Theme.Muted, words);
        pen.Right(font, x + width - After, Y, Line, ink, gil.ToString("N0", CultureInfo.InvariantCulture) + Lettering.Coin);
        Y += Line;
    }

    /// <summary>Shortens the words of a list to the room before the amount at the row's end.</summary>
    public string Fit(string words, string amount) =>
        pen.Fit(Fonts.Body, words, width - Here - After - (amount.Length > 0 ? pen.Width(Fonts.Body, amount) + 12 + After : 0));

    /// <summary>A list to choose from, where the row is.</summary>
    public Widgets.OpenList List(string id, string words)
    {
        Place();
        var list = Widgets.PlainCombo($"##{id}", words, ImGuiComboFlags.HeightLarge);
        Took(id, Widgets.PlainComboWidth(words) / scale);
        return list;
    }

    /// <summary>A list to choose an amount from, at the row's end.</summary>
    public Widgets.OpenList EndList(string id, string words)
    {
        ImGui.SetCursorScreenPos(pen.At(x + width, Y) - new Vector2(Widgets.PlainComboWidth(words), 0));
        var list = Widgets.PlainCombo($"##{id}", words, ImGuiComboFlags.HeightLarge);
        Mark(id);
        return list;
    }

    /// <summary>What opens a small panel. Returns true when it's clicked.</summary>
    public bool Menu(string id, string words, bool open)
    {
        Place();
        var clicked = Widgets.PlainMenu($"##{id}", words, open);
        Took(id, Widgets.PlainComboWidth(words) / scale, ref clicked);
        return clicked;
    }

    /// <summary>A link among the row's words.</summary>
    public bool Link(string id, string words, float? at = null)
    {
        ImGui.SetCursorScreenPos(pen.At(x + (at ?? Here), Y + (tall / 2)) - new Vector2(0, ImGui.GetTextLineHeight() / 2));
        var clicked = Widgets.LinkText($"{words}##{id}");
        Took(id, Widgets.LinkWidth(words) / scale, ref clicked);
        return clicked;
    }

    /// <summary>A small cross after the row's amount, which takes it away.</summary>
    public bool Cross(string id, string tip)
    {
        const float Side = 22;
        var at = pen.At(x + width - 5.5f - (Side / 2), Y + ((tall - Side) / 2));
        var size = new Vector2(Side) * scale;
        ImGui.SetCursorScreenPos(at);
        var clicked = ImGui.InvisibleButton($"##{id}", size);
        Mark(id, ref clicked);
        var hovered = ImGui.IsItemHovered();
        pen.Icon(FontAwesomeIcon.Times, x + width - 5.5f, Y + (tall / 2), 11, hovered ? Theme.Text : Theme.Muted);
        Widgets.Outline(at, at + size, 5 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(tip);
        }

        return clicked;
    }

    public bool NumberBox(string id, ref int value, int max)
    {
        const float Box = 62;
        Place();
        ImGui.SetNextItemWidth(Box * scale);
        var changed = Widgets.NumberBox($"##{id}", ref value, 0, max);
        Typed(id, ref value, max, ref changed);
        next = Here + Box + Gap;
        return changed;
    }

    /// <summary>A box for an amount at the row's end.</summary>
    public bool GilBox(string id, ref long gil)
    {
        const float Box = 118;
        ImGui.SetCursorScreenPos(pen.At(x + width - Box - After - 3, Y));
        var changed = Widgets.GilInput($"##{id}", ref gil, Box * scale);
        Typed(id, ref gil, ref changed);
        Widgets.Coin(ImGui.GetWindowDrawList(), pen.At(x + width - 13, Y + ((tall - 13) / 2)), 13 * scale);
        return changed;
    }

    /// <summary>The boxes for another cost. Returns true once the player adds it.</summary>
    public bool CostBoxes(ref string title, ref long gil)
    {
        const string Add = "Add";
        const float Box = 104;
        var button = Widgets.ButtonWidth(Add) / scale;
        ImGui.SetCursorScreenPos(pen.At(x, Y));
        ImGui.SetNextItemWidth((width - Box - button - (2 * Gap)) * scale);
        var typed = ImGui.InputTextWithHint("##cost", "Such as the outside walls", ref title, 50);
        Typed("cost", ref title, 50, ref typed);
        ImGui.SetCursorScreenPos(pen.At(x + width - Box - button - Gap, Y));
        typed = Widgets.GilInput("##cost-gil", ref gil, Box * scale);
        Typed("cost-gil", ref gil, ref typed);
        var entered = ImGui.IsItemFocused() && ImGui.IsKeyPressed(ImGuiKey.Enter);
        ImGui.SetCursorScreenPos(pen.At(x + width - button, Y));
        var added = Widgets.Button(Add);
        Mark("cost-add", ref added);
        return added || entered;
    }

    public bool TextBox(string id, ref string text, int length)
    {
        Place();
        ImGui.SetNextItemWidth((width - Names) * scale);
        var changed = ImGui.InputText($"##{id}", ref text, length);
        Typed(id, ref text, length, ref changed);
        return changed;
    }

    public bool Checkbox(string id, string words, ref bool value)
    {
        Place();
        var on = value;
        var clicked = Widgets.Checkbox($"{words}##{id}", ref value);
        Mark(id, ref clicked, on ? "ticked" : null);
        value = clicked ? !on : on;
        return clicked;
    }

    public bool Switch(string id, IReadOnlyList<string> labels, ref int selected)
    {
        Place();
        var changed = Widgets.Segmented(id, labels, ref selected);
        Mark(id);
        return changed;
    }

    /// <summary>A number to slide, with the number itself at the row's end.</summary>
    public bool Slider(string id, ref int value, int min, int max)
    {
        const float Number = 34;
        Place();
        ImGui.SetNextItemWidth((width - Names - Number) * scale);
        var changed = Widgets.Slider($"##{id}", ref value, min, max);
        Typed(id, ref value, max, ref changed);
        value = Math.Max(min, value);
        pen.Right(Fonts.Strong, x + width, Y, letters, Theme.Text, value.ToString("N0", CultureInfo.InvariantCulture));
        return changed;
    }

    /// <summary>What something comes to, with a quieter line under it.</summary>
    public void Result(string words, string amount, string note)
    {
        var end = pen.Right(Fonts.Stat, x + width, Y, 21, Theme.Text, amount) - 12;
        pen.Write(Fonts.Body, x, Y, 21, Theme.Text, pen.Fit(Fonts.Body, words, end - x));
        Y += 21;
        foreach (var line in pen.Wrap(Fonts.Note, note, width))
        {
            pen.Write(Fonts.Note, x, Y, 18.9f, Theme.Muted, line);
            Y += 18.9f;
        }

        Y += 6;
    }

    /// <summary>Choices that can be on together, on as many lines as they need.</summary>
    /// <param name="chosen">Those that are on.</param>
    /// <param name="all">All there are.</param>
    /// <param name="name">What each is called.</param>
    /// <param name="none">What it says when none is on.</param>
    public bool Chips<T>(List<T> chosen, IReadOnlyList<T> all, Func<T, string> name, string none)
    {
        var changed = false;
        foreach (var one in all)
        {
            var wide = Widgets.ChipWidth(name(one)) / scale;
            if (next is not null && Here + wide > width)
            {
                Next(2);
            }

            ImGui.SetCursorScreenPos(pen.At(x + Here, Y) + new Vector2(0, ((tall * scale) - Widgets.ChipHeight) / 2));
            var clicked = Widgets.Chip(name(one), chosen.Contains(one));
            Took(name(one), wide, ref clicked, chosen.Contains(one) ? "on" : null);
            if (clicked)
            {
                changed = true;
                if (!chosen.Remove(one))
                {
                    chosen.Add(one);
                }
            }
        }

        if (chosen.Count == 0 && Here + pen.Width(Fonts.Body, none) <= width)
        {
            Words(none, Theme.Muted);
        }

        return changed;
    }

    private static float Whole(Lettering pen, float y)
    {
        var at = pen.At(0, y).Y;
        return y + ((MathF.Round(at) - at) / ImGuiHelpers.GlobalScale);
    }

    private float Here => next ?? Names;

    private void Place() => ImGui.SetCursorScreenPos(pen.At(x + Here, Y));

    private void Took(string id, float wide)
    {
        Mark(id);
        next = Here + wide + Gap;
    }

    private void Took(string id, float wide, ref bool clicked, string? value = null)
    {
        Mark(id, ref clicked, value);
        next = Here + wide + Gap;
    }

    // Names what was just drawn for the QA build's tests, which can also press it or type in it.
    private void Mark(string id)
    {
#if QA_BUILD
        Qa.QaProbe.MarkItem($"{mark}.{id}");
#else
        _ = (mark, id);
#endif
    }

    private void Mark(string id, ref bool clicked, string? value = null)
    {
#if TEST_COMMANDS
        Qa.TestHook.Press($"{mark}.{id}", ref clicked, value);
#else
        _ = (mark, id, clicked, value);
#endif
    }

    private void Typed(string id, ref int number, int max, ref bool changed)
    {
#if TEST_COMMANDS
        var typed = number;
        Qa.TestHook.Number($"{mark}.{id}", ref typed);
        changed |= typed != number;
        number = Math.Clamp(typed, 0, max);
#else
        _ = (mark, id, number, max, changed);
#endif
    }

    private void Typed(string id, ref long gil, ref bool changed)
    {
#if TEST_COMMANDS
        var number = (int)Math.Clamp(gil, 0, int.MaxValue);
        var typed = number;
        Qa.TestHook.Number($"{mark}.{id}", ref typed);
        if (typed != number)
        {
            (gil, changed) = (Math.Max(0, typed), true);
        }
#else
        _ = (mark, id, gil, changed);
#endif
    }

    private void Typed(string id, ref string text, int length, ref bool changed)
    {
#if TEST_COMMANDS
        var (before, entered) = (text, false);
        Qa.TestHook.Text($"{mark}.{id}", ref text, ref entered, length);
        changed |= entered || text != before;
#else
        _ = (mark, id, text, length, changed);
#endif
    }
}
