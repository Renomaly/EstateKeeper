using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// The rows every page of Settings is made of (Renomaly approved the Daylight mock-ups, 2026-12-23): a thin line above
/// each, the setting's name with a few quiet words after it, and its control at the right, or under the name where
/// there's no room beside it. A row's name is also what the search finds it by.
/// </summary>
internal sealed partial class ConfigWindow
{
    /// <summary>One of the chips of a row, each on or off by itself.</summary>
    /// <param name="Text">Its words.</param>
    /// <param name="Tip">What it does.</param>
    /// <param name="On">Whether it's on.</param>
    /// <param name="Set">Turns it on or off.</param>
    /// <param name="Short">Its words where the row has less room, or null for the same ones.</param>
    private readonly record struct RowChip(string Text, string Tip, bool On, Action<bool> Set, string? Short = null);

    // The room between a row's name and what stands beside it, in pixels at 100% UI scale.
    private const float Beside = 8;

    // The row being drawn: where it starts, how tall it is, and where the search lights it up.
    private Vector2 rowTop;
    private float rowTall;
    private Vector2? rowFlash;

    // Where the chips of every row on this page start, so they line up.
    private float chipsAt;

    // Appearance has more to show at once, so its rows are a little closer together.
    private float RowTall => ImGui.GetFrameHeight() + ((room == Room.Wide ? 8 : 4) - (page != Page.Appearance ? 0 : room == Room.Wide ? 3 : 2)) * ImGuiHelpers.GlobalScale;

    /// <summary>Starts a row and leaves the cursor where its control goes. End it with <see cref="EndRow"/>.</summary>
    /// <param name="name">The setting's name.</param>
    /// <param name="help">What it does, shown over the name.</param>
    /// <param name="note">A few words after the name, left out when there's no room for them.</param>
    /// <param name="control">The control's size.</param>
    /// <param name="icon">An icon before the name.</param>
    /// <param name="tag">A small mark after the name, such as BETA.</param>
    private void BeginRow(string name, string? help, string? note, Vector2 control, FontAwesomeIcon? icon = null, string? tag = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        rowFlash = FlashBegin(name);
        rowTop = ImGui.GetCursorScreenPos();
        rowTall = RowTall;
        var width = ImGui.GetContentRegionAvail().X;
        Widgets.Rule(rowTop, width);

        var pen = new Lettering(ImGui.GetWindowDrawList(), rowTop);
        // ImGui rounds the height of a control's words down, so the name's is as well.
        var tall = rowTall / scale;
        var foot = pen.Foot(fonts.Medium, tall) - (0.5f / scale);
        if (icon is { } picture)
        {
            pen.Icon(picture, 9, tall / 2, 14, Theme.Muted);
        }

        var end = pen.Stand(fonts.Medium, icon is null ? 0 : 27, foot, Theme.Text, name);
        if (tag is not null)
        {
            var size = pen.Width(fonts.NoteStrong, tag) + 14;
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(end + Beside, (tall - 19) / 2), pen.At(end + Beside + size, (tall + 19) / 2), ImGui.GetColorU32(Theme.WithAlpha(Theme.Attention, 0.16f)), 9.5f * scale);
            pen.Write(fonts.NoteStrong, end + Beside + 7, 0, tall - 1, Theme.Attention, tag);
            end += Beside + size;
        }

        // The control goes on a line of its own when the name leaves no room for it.
        var beside = control.X == 0 || (width - control.X) / scale >= end + (1.5f * Beside);
        var free = beside && control.X > 0 ? ((width - control.X) / scale) - (2 * Beside) : width / scale;
        if (note is not null && end + Beside + pen.Width(fonts.Note, note) <= free)
        {
            end = pen.Stand(fonts.Note, end + Beside, foot, Theme.Muted, note);
        }

        ImGui.Dummy(new Vector2(end * scale, rowTall));
        if (help is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(help);
        }

        var top = rowTop.Y + ((rowTall - control.Y) / 2);
        if (!beside)
        {
            top = rowTop.Y + rowTall - (3 * scale);
            rowTall += control.Y + (5 * scale);
        }

        ImGui.SetCursorScreenPos(new Vector2(rowTop.X + Math.Max(0, width - control.X), MathF.Round(top)));
    }

    /// <summary>Moves on to the next control of a row, centred on the first.</summary>
    /// <param name="gap">The room before it, at 100% UI scale.</param>
    /// <param name="was">The first control's height.</param>
    /// <param name="next">The next one's.</param>
    private static void NextInRow(float gap, float was, float next)
    {
        var min = ImGui.GetItemRectMin();
        ImGui.SetCursorScreenPos(new Vector2(ImGui.GetItemRectMax().X + (gap * ImGuiHelpers.GlobalScale), MathF.Round(min.Y + ((was - next) / 2))));
    }

    /// <summary>Ends a row, and leaves the cursor under it.</summary>
    private void EndRow()
    {
        ImGui.SetCursorScreenPos(new Vector2(rowTop.X, rowTop.Y + rowTall));
        FlashEnd(rowFlash);
    }

    private static Vector2 ToggleSize => new Vector2(38, 22) * ImGuiHelpers.GlobalScale;

    /// <summary>A setting that is on or off. Returns true when the player changes it.</summary>
    /// <param name="name">The setting's name.</param>
    /// <param name="help">What it does, shown over the name.</param>
    /// <param name="value">Whether it's on.</param>
    /// <param name="set">Turns it on or off.</param>
    /// <param name="note">A few words after the name.</param>
    /// <param name="tag">A small mark after the name.</param>
    /// <param name="extra">Something before the switch, as tall as a button, and its width.</param>
    private bool SwitchRow(string name, string help, bool value, Action<bool> set, string? note = null, string? tag = null, (float Width, Action Draw)? extra = null)
    {
        var frame = ImGui.GetFrameHeight();
        var toggle = ToggleSize;
        const float gap = 14;
        if (extra is { } more)
        {
            BeginRow(name, help, note, new Vector2(more.Width + (gap * ImGuiHelpers.GlobalScale) + toggle.X, frame), tag: tag);
            var at = ImGui.GetCursorScreenPos();
            more.Draw();
            ImGui.SetCursorScreenPos(at + new Vector2(more.Width + (gap * ImGuiHelpers.GlobalScale), (frame - toggle.Y) / 2));
        }
        else
        {
            BeginRow(name, help, note, toggle, tag: tag);
        }

        var on = value;
        var changed = Widgets.Toggle($"##{name}", ref on);
        if (changed)
        {
            set(on);
        }

        EndRow();
        return changed;
    }

    /// <summary>
    /// A setting with a few choices: side by side in a wide window when they fit, else in a list. Returns true when the
    /// player picks another.
    /// </summary>
    private bool PickRow(string name, string help, IReadOnlyList<string> choices, int value, Action<int> set, string? note = null)
    {
        var picked = Math.Clamp(value, 0, choices.Count - 1);
        var frame = ImGui.GetFrameHeight();
        var parts = room == Room.Wide && choices.Count <= 4 ? choices.Select(c => new Widgets.Segment(c)).ToList() : null;
        var wide = parts is null ? 0 : Widgets.SegmentSwitchWidth(parts);
        var changed = false;
        if (parts is not null && Widgets.NameWidth(name) + (24 * ImGuiHelpers.GlobalScale) + wide <= ImGui.GetContentRegionAvail().X)
        {
            BeginRow(name, help, note, new Vector2(wide, frame));
            changed = Widgets.SegmentSwitch(name, parts, ref picked);
        }
        else
        {
            BeginRow(name, help, note, new Vector2(Widgets.PlainComboWidth(choices[picked]), frame));
            using var list = Widgets.PlainCombo($"##{name}", choices[picked]);
            if (list)
            {
                changed = PickFrom(choices, ref picked);
            }
        }

        if (changed)
        {
            set(picked);
        }

        EndRow();
        return changed;
    }

    /// <summary>The choices in an open list. Returns true when the player picks another.</summary>
    private static bool PickFrom(IReadOnlyList<string> choices, ref int picked)
    {
        var was = picked;
        for (var i = 0; i < choices.Count; i++)
        {
            if (ImGui.Selectable(choices[i], i == was))
            {
                picked = i;
            }

            if (i == was && ImGui.IsWindowAppearing())
            {
                ImGui.SetItemDefaultFocus();
            }
        }

        return picked != was;
    }

    // The unit of an amount of gil, written as a coin.
    private const string Gil = "gil";

    /// <summary>Gets the height of a field in a row, a little lower than a button so two rows' fields stay apart.</summary>
    private static float FieldTall => Math.Min(28 * ImGuiHelpers.GlobalScale, ImGui.GetFrameHeight());

    /// <summary>Makes a field <see cref="FieldTall"/> while it's held.</summary>
    private static IDisposable Field() =>
        ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(ImGui.GetStyle().FramePadding.X, (FieldTall - ImGui.GetTextLineHeight()) / 2));

    /// <summary>A setting that is a whole number. Returns true when the player changes it.</summary>
    private bool NumberRow(string id, string name, string help, long value, int min, int max, Action<int> set, string? unit = null, string? note = null)
    {
        var box = 96 * ImGuiHelpers.GlobalScale;
        BeginRow(name, help, note, new Vector2(box + UnitWidth(unit), FieldTall));
        var changed = NumberInput(id, box, value, min, max, set, unit);
        EndRow();
        return changed;
    }

    // The coin and the percent sign take the same room, so the fields above each other line up.
    private static float UnitWidth(string? unit) =>
        unit is null ? 0 : (Beside * ImGuiHelpers.GlobalScale) + Math.Max(14 * ImGuiHelpers.GlobalScale, unit == Gil ? 0 : ImGui.CalcTextSize(unit).X);

    private static bool NumberInput(string id, float width, long value, int min, int max, Action<int> set, string? unit)
    {
        var number = (int)Math.Clamp(value, min, max);
        ImGui.SetNextItemWidth(width);
        bool changed;
        using (Field())
        {
            changed = Widgets.NumberBox(id, ref number, min, max);
        }

        if (changed)
        {
            set(Math.Clamp(number, min, max));
        }

        if (unit == Gil)
        {
            var side = 14 * ImGuiHelpers.GlobalScale;
            NextInRow(Beside, FieldTall, side);
            Widgets.Coin(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), side);
            ImGui.Dummy(new Vector2(side));
        }
        else if (unit is not null)
        {
            NextInRow(Beside, FieldTall, ImGui.GetTextLineHeight());
            ImGui.TextColored(Theme.Muted, unit);
        }

        return changed;
    }

    /// <summary>Lines up the chips of a page's rows behind the longest of their names.</summary>
    private void ChipsAfter(params ReadOnlySpan<string> names)
    {
        chipsAt = room == Room.Wide ? 126 : 0;
        using var font = plugin.Fonts.Medium.Push();
        foreach (var name in names)
        {
            chipsAt = Math.Max(chipsAt, (ImGui.CalcTextSize(name).X / ImGuiHelpers.GlobalScale) + 14);
        }
    }

    /// <summary>A setting with chips that are each on or off. Returns true when the player changes one.</summary>
    /// <param name="name">The setting's name.</param>
    /// <param name="chips">Its chips.</param>
    /// <param name="note">A few words after the chips, left out when there's no room for them.</param>
    /// <param name="small">Its name in smaller windows, or null for the same one.</param>
    /// <param name="help">What it does, shown over the name.</param>
    /// <param name="ticks">Whether a chip that's on has a tick. Without them more fit on a line.</param>
    private bool ChipRow(string name, RowChip[] chips, string? note = null, string? small = null, string? help = null, bool ticks = true)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        rowFlash = FlashBegin(name);
        rowTop = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        Widgets.Rule(rowTop, width);

        var pen = new Lettering(ImGui.GetWindowDrawList(), rowTop);
        var (gap, pad) = room == Room.Smallest ? (6 * scale, 9 * scale) : (8 * scale, 10 * scale);
        var tall = Widgets.ChipHeight;
        ImGui.Dummy(new Vector2(chipsAt * scale, tall + (2 * pad)));
        if (help is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(help);
        }

        pen.Write(fonts.Medium, 0, pad / scale, tall / scale, Theme.Text, room == Room.Wide ? name : small ?? name);

        var left = rowTop.X + (chipsAt * scale);
        var right = rowTop.X + width;

        // The short words only where they save a line.
        int Lines(Func<RowChip, string> words)
        {
            var (lines, x) = (1, 0f);
            foreach (var chip in chips)
            {
                var wide = Widgets.ChipWidth(words(chip), ticks);
                if (x > 0 && x + wide > right - left + 0.5f)
                {
                    lines++;
                    x = 0;
                }

                x += wide + gap;
            }

            return lines;
        }

        var full = Lines(c => c.Text) <= Lines(c => c.Short ?? c.Text);
        var at = new Vector2(left, rowTop.Y + pad);
        var changed = false;
        foreach (var chip in chips)
        {
            var words = full ? chip.Text : chip.Short ?? chip.Text;
            var wide = Widgets.ChipWidth(words, ticks);
            if (at.X > left && at.X + wide > right + 0.5f)
            {
                at = new Vector2(left, at.Y + tall + (6 * scale));
            }

            ImGui.SetCursorScreenPos(at);
            if (Widgets.Chip($"{words}##{name}", chip.On, ticks))
            {
                chip.Set(!chip.On);
                changed = true;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(chip.Tip + (chip.On ? "\n\nOn. Click to turn it off." : "\n\nOff. Click to turn it on."));
            }

            at.X += wide + gap;
        }

        if (note is not null && at.X + (4 * scale) + Widgets.NoteWidth(note) <= right)
        {
            pen.Write(fonts.Note, ((at.X - rowTop.X) / scale) + 4, (at.Y - rowTop.Y) / scale, tall / scale, Theme.Muted, note);
        }

        rowTall = at.Y + tall + pad - rowTop.Y;
        EndRow();
        return changed;
    }

    /// <summary>A row with a button. Returns true when it's clicked.</summary>
    /// <param name="name">What it's about.</param>
    /// <param name="help">What it does, shown over the name.</param>
    /// <param name="note">A few words after the name.</param>
    /// <param name="words">The words on the button.</param>
    /// <param name="icon">An icon before the name.</param>
    /// <param name="main">Whether it's the page's main button.</param>
    /// <param name="colour">The colour of its words, or null for white.</param>
    private bool ButtonRow(string name, string? help, string? note, string words, FontAwesomeIcon? icon = null, bool main = false, Vector4? colour = null)
    {
        BeginRow(name, help, note, new Vector2(Widgets.ButtonWidth(words), FieldTall), icon);
        bool clicked;
        using (Field())
        using (ImRaii.PushColor(ImGuiCol.Text, colour ?? Theme.Text))
        {
            clicked = main ? Widgets.PrimaryButton($"{words}##{name}") : Widgets.Button($"{words}##{name}");
        }

        EndRow();
        return clicked;
    }

    /// <summary>A row that leads to where its setting is.</summary>
    /// <param name="name">What's there.</param>
    /// <param name="help">What it does, shown over the name.</param>
    /// <param name="note">A few words after the name.</param>
    /// <param name="words">What it's set to, or where it leads.</param>
    /// <param name="go">Goes there.</param>
    private void LeadRow(string name, string? help, string? note, string words, Action go)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var text = ImGui.CalcTextSize(words);
        var size = new Vector2(text.X + (17 * scale), ImGui.GetFrameHeight());
        BeginRow(name, help, note, size);
        var at = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton($"##lead-{name}", size))
        {
            go();
        }

        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var draw = ImGui.GetWindowDrawList();
        draw.AddText(at + new Vector2(0, (size.Y - text.Y) / 2), ImGui.GetColorU32(Theme.Text), words);
        Widgets.DrawIcon(FontAwesomeIcon.ChevronRight, at + new Vector2(size.X - (5 * scale), size.Y / 2), 11 * scale, ImGui.GetColorU32(hovered ? Theme.Text : Theme.Muted));
        Widgets.Outline(at - new Vector2(4 * scale, 0), at + size + new Vector2(4 * scale, 0), 6 * scale);
        EndRow();
    }

    /// <summary>A name with a value that can't be changed here.</summary>
    private void ValueRow(string name, string value, string? tip = null, Vector4? colour = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        rowTop = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        Widgets.Rule(rowTop, width);
        var line = ImGui.GetTextLineHeight();
        var pad = MathF.Round((ImGui.GetFrameHeight() - line) / 2) + scale;
        ImGui.SetCursorScreenPos(rowTop + new Vector2(0, pad));
        ImGui.TextColored(Theme.Muted, name);
        if (tip is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }

        var wide = ImGui.CalcTextSize(value).X;
        if (width - ImGui.CalcTextSize(name).X - (16 * scale) >= wide)
        {
            ImGui.SetCursorScreenPos(new Vector2(rowTop.X + width - wide, rowTop.Y + pad));
            ImGui.TextColored(colour ?? Theme.Text, value);
        }
        else
        {
            ImGui.SetCursorScreenPos(rowTop + new Vector2(12 * scale, pad + line + (2 * scale)));
            Widgets.WrappedText(colour ?? Theme.Text, value);
        }

        if (tip is not null && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }

        ImGui.SetCursorScreenPos(new Vector2(rowTop.X, ImGui.GetItemRectMax().Y + pad));
    }

    /// <summary>The name of a section, with more room above it unless it's the first thing on the page.</summary>
    private void Section(string name, bool first = false)
    {
        ImGuiHelpers.ScaledDummy(first ? 1f : room == Room.Wide ? 9f : 5f);

        var flash = FlashBegin(name);
        Widgets.Heading(name);
        FlashEnd(flash);
    }

    /// <summary>A quiet line under the rows it's about, on as many lines as it needs.</summary>
    private void Note(string text, Vector4? colour = null)
    {
        ImGuiHelpers.ScaledDummy(1f);
        using var font = plugin.Fonts.Note.Push();
        Widgets.WrappedText(colour ?? Theme.Muted, text);
    }

    /// <summary>One of a few points, with a dot before it.</summary>
    private static void Bullet(string text) => Widgets.Bullet(Theme.Muted, text);

    // ── Folds ──────────────────────────────────────────────────────────────────────────────────────────────────

    // Folds start closed unless listed here. Open states live for the session only, not in the settings file.
    private readonly HashSet<string> openFolds = new(StringComparer.Ordinal) { "help-uses", "privacy-game" };

    /// <summary>
    /// A row that opens to show more: a small arrow, its name, and a few words about what's in it at the right. Returns
    /// true when it's open; the caller then draws what's in it and calls <see cref="EndFold"/>.
    /// </summary>
    private bool Fold(string id, string title, string? summary = null)
    {
        var flash = FlashBegin(title);
        var open = openFolds.Contains(id);
        if (Widgets.FoldRow(id, title, summary, open, RowTall))
        {
            open = !open;
            if (!openFolds.Remove(id))
            {
                openFolds.Add(id);
            }
        }

        FlashEnd(flash);
        if (open)
        {
            ImGui.Indent(20 * ImGuiHelpers.GlobalScale);
        }

        return open;
    }

    private static void EndFold()
    {
        ImGui.Unindent(20 * ImGuiHelpers.GlobalScale);
        ImGuiHelpers.ScaledDummy(3f);
    }
}
