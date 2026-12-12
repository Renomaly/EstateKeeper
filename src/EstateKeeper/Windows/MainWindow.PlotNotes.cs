using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// Plot notes, the viewing checklist and visits (Renomaly approved the concept, 2026-12-12): shown on Watchlist rows
/// and edited in place, with a fuller "Your notes" section in the plot details.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Vector4 YesText = new(0.56f, 0.83f, 0.66f, 1f);
    private static readonly Vector4 YesFill = new(0.11f, 0.16f, 0.14f, 1f);
    private static readonly Vector4 YesBorder = new(0.31f, 0.62f, 0.45f, 1f);
    private static readonly Vector4 NoText = new(0.89f, 0.63f, 0.63f, 1f);
    private static readonly Vector4 NoFill = new(0.18f, 0.12f, 0.13f, 1f);
    private static readonly Vector4 NoBorder = new(0.62f, 0.31f, 0.34f, 1f);

    private static readonly string[] WatchVisitedNames = ["All", "Visited", "Not visited yet"];

    private Guid? watchNoteEditing;
    private string watchNoteDraft = string.Empty;
    private bool watchNoteFocus;
    private int watchVisitedFilter;

    private static float MarkPillHeight => ImGui.GetTextLineHeight() + (4 * ImGuiHelpers.GlobalScale);

    private void StartWatchNote(WatchedPlot plot)
    {
        watchNoteEditing = plot.Id;
        watchNoteDraft = OneLine(plot.Note);
        watchNoteFocus = true;
    }

    private static string OneLine(string note) => string.Join(" · ", note.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>The checklist marks as small green ✓ / red ✕ pills on one line, up to <paramref name="right"/>.</summary>
    private static void DrawMarkPills(WatchedPlot plot, Vector2 at, float right)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();
        var height = MarkPillHeight;
        var iconSize = line * 0.7f;
        var x = at.X;
        var marks = plot.Marks.ToList();
        for (var i = 0; i < marks.Count; i++)
        {
            var (item, yes) = marks[i];
            var text = Viewing.Name(item);
            var icon = (yes ? FontAwesomeIcon.Check : FontAwesomeIcon.Times).ToIconString();
            float iconWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                iconWidth = ImGui.CalcTextSize(icon).X * (iconSize / ImGui.GetFontSize());
            }

            var width = (14 * scale) + iconWidth + (4 * scale) + ImGui.CalcTextSize(text).X;
            if (x + width > right)
            {
                var more = $"+{marks.Count - i}";
                if (x + ImGui.CalcTextSize(more).X <= right)
                {
                    draw.AddText(new Vector2(x, at.Y + 2 * scale), ImGui.GetColorU32(Theme.Faint), more);
                }

                break;
            }

            draw.AddRectFilled(new Vector2(x, at.Y), new Vector2(x + width, at.Y + height), ImGui.GetColorU32(yes ? YesFill : NoFill), height / 2);
            draw.AddText(UiBuilder.IconFont, iconSize, new Vector2(x + (7 * scale), at.Y + ((height - iconSize) / 2)), ImGui.GetColorU32(yes ? YesText : NoText), icon);
            draw.AddText(new Vector2(x + (7 * scale) + iconWidth + (4 * scale), at.Y + ((height - line) / 2)), ImGui.GetColorU32(yes ? YesText : NoText), text);
            x += width + (5 * scale);
        }
    }

    /// <summary>"Visited 2 days ago" in green, or a faint "Not visited yet", centred on <paramref name="centreX"/>.</summary>
    private static void DrawVisited(WatchedPlot plot, float centreX, float y, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();
        if (plot.VisitedAt is not { } visited)
        {
            const string none = "Not visited yet";
            draw.AddText(new Vector2(centreX - (ImGui.CalcTextSize(none).X / 2), y), ImGui.GetColorU32(Theme.Faint), none);
            return;
        }

        var text = Viewing.VisitedText(visited, now);
        var icon = FontAwesomeIcon.ShoePrints.ToIconString();
        var iconSize = line * 0.8f;
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = ImGui.CalcTextSize(icon).X * (iconSize / ImGui.GetFontSize());
        }

        var total = iconWidth + (5 * scale) + ImGui.CalcTextSize(text).X;
        var x = centreX - (total / 2);
        draw.AddText(UiBuilder.IconFont, iconSize, new Vector2(x, y + ((line - iconSize) / 2)), ImGui.GetColorU32(YesText), icon);
        draw.AddText(new Vector2(x + iconWidth + (5 * scale), y), ImGui.GetColorU32(YesText), text);
        if (ImGui.IsMouseHoveringRect(new Vector2(x, y), new Vector2(x + total, y + line)) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
        {
            Widgets.Tooltip($"You opened this plot's placard in person on {visited.ToLocalTime():d MMM}.");
        }
    }

    /// <summary>
    /// The note line on a Watchlist row: the note in its own colour (click to edit), or the edit box while writing.
    /// Returns whether the mouse is over it.
    /// </summary>
    private bool DrawWatchNoteLine(WatchedPlot plot, Vector2 at, float right)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        if (watchNoteEditing == plot.Id)
        {
            ImGui.SetCursorScreenPos(at);
            ImGui.SetNextItemWidth(Math.Max(80 * scale, right - at.X));
            if (watchNoteFocus)
            {
                ImGui.SetKeyboardFocusHere();
                watchNoteFocus = false;
            }

            var done = ImGui.InputTextWithHint($"##watch-note-{plot.Id}", "Corner plot by the river, big yard", ref watchNoteDraft, 200, ImGuiInputTextFlags.EnterReturnsTrue);
            var hovered = ImGui.IsItemHovered();
            if (ImGui.IsItemActive() && ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                watchNoteEditing = null;
            }
            else if (done || ImGui.IsItemDeactivated())
            {
                plot.Note = watchNoteDraft.Trim();
                watchNoteEditing = null;
                plugin.Store.Save();
            }

            return hovered;
        }

        if (plot.Note.Length == 0)
        {
            return false;
        }

        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(at, new Vector2(right, at.Y + line), true);
        var shown = OneLine(plot.Note);
        draw.AddText(at, ImGui.GetColorU32(NoteColour), shown);
        draw.PopClipRect();
        ImGui.SetCursorScreenPos(at);
        ImGui.InvisibleButton($"##watch-note-edit-{plot.Id}", new Vector2(Math.Max(1, Math.Min(ImGui.CalcTextSize(shown).X, right - at.X)), line));
        var over = ImGui.IsItemHovered();
        if (over)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.TextInput);
            Widgets.Tooltip(ImGui.CalcTextSize(shown).X > right - at.X || shown != plot.Note ? plot.Note + "\n\nClick to edit" : "Click to edit the note");
        }

        if (ImGui.IsItemClicked())
        {
            StartWatchNote(plot);
        }

        return over;
    }

    /// <summary>A faint "+ Add a note" link at <paramref name="at"/>. Returns whether the mouse is over it.</summary>
    private bool DrawAddNoteLink(WatchedPlot plot, Vector2 at, float right)
    {
        const string add = "+ Add a note";
        var width = ImGui.CalcTextSize(add).X;
        if (at.X + width > right)
        {
            return false;
        }

        ImGui.SetCursorScreenPos(at);
        ImGui.InvisibleButton($"##watch-note-add-{plot.Id}", new Vector2(width, ImGui.GetTextLineHeight()));
        var over = ImGui.IsItemHovered();
        ImGui.GetWindowDrawList().AddText(at, ImGui.GetColorU32(over ? Theme.Accent : Theme.Faint), add);
        if (over)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (ImGui.IsItemClicked())
        {
            StartWatchNote(plot);
        }

        return over;
    }

    /// <summary>A checklist chip in the details: click once for ✓, twice for ✕, three times to clear.</summary>
    private bool ViewingChip(WatchedPlot plot, ViewingItem item, string scope)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var mark = plot.MarkOf(item);
        var text = Viewing.Name(item);
        var height = ImGui.GetFrameHeight();
        var iconSize = ImGui.GetTextLineHeight() * 0.75f;
        var icon = (mark == ViewingMark.No ? FontAwesomeIcon.Times : FontAwesomeIcon.Check).ToIconString();
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = mark == ViewingMark.None ? 0 : (ImGui.CalcTextSize(icon).X * (iconSize / ImGui.GetFontSize())) + (5 * scale);
        }

        var width = ImGui.CalcTextSize(text).X + iconWidth + (22 * scale);
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##viewing-{scope}{plot.Id}-{item}", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var (fill, border, colour) = mark switch
        {
            ViewingMark.Yes => (YesFill, YesBorder, YesText),
            ViewingMark.No => (NoFill, NoBorder, NoText),
            _ => (hovered ? Theme.Surface3 : Theme.Surface2, Theme.Border, Theme.Muted),
        };
        draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(fill), height / 2);
        draw.AddRect(at, at + new Vector2(width, height), ImGui.GetColorU32(border), height / 2, ImDrawFlags.None, 1f);
        var x = at.X + (11 * scale);
        if (mark != ViewingMark.None)
        {
            draw.AddText(UiBuilder.IconFont, iconSize, new Vector2(x, at.Y + ((height - iconSize) / 2)), ImGui.GetColorU32(colour), icon);
            x += iconWidth;
        }

        draw.AddText(new Vector2(x, at.Y + ((height - ImGui.GetTextLineHeight()) / 2)), ImGui.GetColorU32(colour), text);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(Viewing.Description(item));
        }

        if (clicked)
        {
            plot.Cycle(item);
            plugin.Store.Save();
        }

        return clicked;
    }

    /// <summary>The "Your notes" section of the plot details: rating, viewing checklist with the visit, and the note.</summary>
    private void DrawYourNotes(WatchedPlot? watched, string key, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGuiHelpers.ScaledDummy(6f);
        ImGui.TextColored(Theme.Faint, "YOUR NOTES");
        if (watched is null)
        {
            ImGui.TextColored(Theme.Muted, "Star this plot to rate it, keep a note and tick off a viewing checklist.");
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Muted, "Your rating");
        ImGui.SameLine(0, 10 * scale);
        foreach (var want in new[] { PlotWant.Favourite, PlotWant.Normal, PlotWant.Backup })
        {
            var on = watched.Want == want;
            using (ImRaii.PushColor(ImGuiCol.Button, on ? Theme.Accent : Theme.Surface2)
                .Push(ImGuiCol.ButtonHovered, on ? Theme.AccentHover : Theme.Surface3)
                .Push(ImGuiCol.Text, on ? Theme.OnAccent : Theme.Muted))
            {
                if (ImGui.Button($"{WatchedPlot.NameOf(want)}##want-{key}-{want}") && !on)
                {
                    watched.Want = want;
                    plugin.Store.Save();
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("The entry planner weighs this against the chance: favourites count double, backups half.");
            }

            ImGui.SameLine(0, 4 * scale);
        }

        ImGui.NewLine();
        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Muted, "Viewing checklist");
        ImGui.SameLine(0, 10 * scale);
        var visitedAt = ImGui.GetCursorScreenPos();
        var visitedText = watched.VisitedAt is { } v ? Viewing.VisitedText(v, now) : "Not visited yet";
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = watched.VisitedAt is null ? 0 : (ImGui.CalcTextSize(FontAwesomeIcon.ShoePrints.ToIconString()).X * 0.8f) + (5 * scale);
        }

        DrawVisited(watched, visitedAt.X + ((iconWidth + ImGui.CalcTextSize(visitedText).X) / 2), visitedAt.Y, now);
        ImGui.NewLine();

        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var startX = ImGui.GetCursorPosX();
        for (var i = 0; i < Viewing.All.Count; i++)
        {
            var item = Viewing.All[i];
            if (i > 0)
            {
                ImGui.SameLine(0, 6 * scale);
                var next = ImGui.CalcTextSize(Viewing.Name(item)).X + (44 * scale);
                if (ImGui.GetCursorPosX() + next > right)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(startX);
                }
            }

            ViewingChip(watched, item, key);
        }

        ImGui.TextColored(Theme.Faint, "Click once to tick, again to cross, again to clear. Visits are recorded when you open the plot's placard.");

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Muted, "Note");
        var note = watched.Note;
        if (ImGui.InputTextMultiline($"##details-note-{key}{watched.Id}", ref note, 500, new Vector2(-1, ImGui.GetTextLineHeight() * 3.2f)))
        {
            watched.Note = note;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            watched.Note = watched.Note.Trim();
            plugin.Store.Save();
        }

        ImGui.TextColored(Theme.Faint, "Shown on the Watchlist row. Stays on your computer.");
    }
}
