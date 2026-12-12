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
    private Guid? viewerPlot;
    private int viewerIndex;
    private bool viewerOpen;
    private string viewerCaption = string.Empty;
    private int pickerCount = 12;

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
        DrawPhotoStrip(watched, key);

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

    /// <summary>
    /// Draws a photo cropped to fill <paramref name="size"/> (a placeholder while it loads), with rounded corners.
    /// Returns true when clicked.
    /// </summary>
    private static bool PhotoThumb(string id, string path, Vector2 size, string? caption = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var rounding = 6 * scale;
        if (PlotPhotos.Texture(path) is { } texture && texture.Width > 0 && texture.Height > 0)
        {
            // Crop the middle so the picture fills the box without stretching.
            var boxRatio = size.X / size.Y;
            var imageRatio = (float)texture.Width / texture.Height;
            Vector2 uv0, uv1;
            if (imageRatio > boxRatio)
            {
                var cut = (1 - (boxRatio / imageRatio)) / 2;
                uv0 = new Vector2(cut, 0);
                uv1 = new Vector2(1 - cut, 1);
            }
            else
            {
                var cut = (1 - (imageRatio / boxRatio)) / 2;
                uv0 = new Vector2(0, cut);
                uv1 = new Vector2(1, 1 - cut);
            }

            draw.AddImageRounded(texture.Handle, at, at + size, uv0, uv1, hovered ? 0xFFFFFFFF : 0xF0E6E6E6, rounding);
        }
        else
        {
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.Surface3), rounding);
        }

        if (caption is { Length: > 0 } && size.Y > ImGui.GetTextLineHeight() * 2.5f)
        {
            var line = ImGui.GetTextLineHeight();
            draw.PushClipRect(at, at + size, true);
            draw.AddRectFilled(new Vector2(at.X, at.Y + size.Y - line - (6 * scale)), at + size, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.45f)), rounding, ImDrawFlags.RoundCornersBottom);
            draw.AddText(new Vector2(at.X + (6 * scale), at.Y + size.Y - line - (3 * scale)), 0xFFFFFFFF, caption);
            draw.PopClipRect();
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    private void OpenPhoto(WatchedPlot plot, int index)
    {
        viewerPlot = plot.Id;
        viewerIndex = index;
        viewerOpen = true;
        viewerCaption = plot.Photos[index].Caption;
    }

    /// <summary>The "PHOTOS · N" strip in Your notes: thumbnails (click to open big), then "+ Add photo".</summary>
    private void DrawPhotoStrip(WatchedPlot plot, string key)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Muted, plot.Photos.Count == 0 ? "Photos" : $"Photos · {plot.Photos.Count}");
        var thumb = new Vector2(118, 66) * scale;
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var startX = ImGui.GetCursorPosX();
        for (var i = 0; i <= plot.Photos.Count; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine(0, 8 * scale);
                if (ImGui.GetCursorPosX() + thumb.X > right)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(startX);
                }
            }

            if (i < plot.Photos.Count)
            {
                var photo = plot.Photos[i];
                if (PhotoThumb($"##photo-{key}{photo.Id}", plugin.Photos.PathOf(photo), thumb, photo.Caption.Length > 0 ? photo.Caption : photo.TakenAt.ToLocalTime().ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture)))
                {
                    OpenPhoto(plot, i);
                }

                continue;
            }

            // "+ Add photo": a dashed-looking box that opens the list of recent screenshots.
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##photo-add-{key}{plot.Id}", thumb))
            {
                pickerCount = 12;
                ImGui.OpenPopup($"##photo-picker-{key}{plot.Id}");
            }

            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            draw.AddRect(at, at + thumb, ImGui.GetColorU32(hovered ? Theme.Accent : Theme.Border), 6 * scale, ImDrawFlags.None, 1.5f);
            const string add = "+ Add photo";
            var size = ImGui.CalcTextSize(add);
            draw.AddText(at + ((thumb - size) / 2), ImGui.GetColorU32(hovered ? Theme.Accent : Theme.Muted), add);
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Attach one of your game screenshots. Tip: take one with the game's screenshot key right after opening the plot's placard, and EstateKeeper offers to attach it.");
            }
        }

        DrawPhotoPicker(plot, key);
    }

    /// <summary>The list of recent game screenshots, newest first. Clicking one attaches it.</summary>
    private void DrawPhotoPicker(WatchedPlot plot, string key)
    {
        using var popup = ImRaii.Popup($"##photo-picker-{key}{plot.Id}");
        if (!popup)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Text, $"Attach a screenshot to Ward {plot.Ward} · Plot {plot.Plot}");
        ImGui.TextColored(Theme.Faint, "Your newest game screenshots first. EstateKeeper keeps its own copy.");
        ImGuiHelpers.ScaledDummy(4f);
        var files = PlotPhotos.Recent(pickerCount);
        if (files.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "No screenshots found. Take one with the game's screenshot key, then try again.");
            return;
        }

        var thumb = new Vector2(160, 90) * scale;
        for (var i = 0; i < files.Count; i++)
        {
            if (i % 3 != 0)
            {
                ImGui.SameLine(0, 8 * scale);
            }

            var file = files[i];
            using (ImRaii.Group())
            {
                if (PhotoThumb($"##pick-{i}", file.FullName, thumb))
                {
                    if (plugin.Photos.Attach(plot, file.FullName) is not null)
                    {
                        ImGui.CloseCurrentPopup();
                    }
                }

                ImGui.TextColored(Theme.Faint, file.LastWriteTime.ToString("d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        if (files.Count == pickerCount && pickerCount < 60)
        {
            ImGuiHelpers.ScaledDummy(2f);
            if (ImGui.Button("Show older"))
            {
                pickerCount += 12;
            }
        }
    }

    /// <summary>The photo viewer: one photo big, ‹ › to step through, its caption, and Remove.</summary>
    internal void DrawPhotoViewer()
    {
        if (!viewerOpen || viewerPlot is not { } id)
        {
            return;
        }

        var plot = plugin.Store.Watchlist.All.FirstOrDefault(p => p.Id == id);
        if (plot is null || plot.Photos.Count == 0)
        {
            viewerOpen = false;
            return;
        }

        viewerIndex = Math.Clamp(viewerIndex, 0, plot.Photos.Count - 1);
        var photo = plot.Photos[viewerIndex];
        var scale = ImGuiHelpers.GlobalScale;
        using var colours = ImRaii.PushColor(ImGuiCol.WindowBg, Theme.WithAlpha(Theme.Surface, 0.98f))
            .Push(ImGuiCol.TitleBg, Theme.Surface).Push(ImGuiCol.TitleBgActive, Theme.Surface2).Push(ImGuiCol.Border, Theme.Border);
        ImGui.SetNextWindowSize(new Vector2(720, 470) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(320, 240) * scale, new Vector2(4000, 4000));
        if (ImGui.Begin($"Ward {plot.Ward} · Plot {plot.Plot}, {Core.Housing.HousingInfo.Name(plot.District)}###estatekeeper-photo", ref viewerOpen, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings))
        {
            var footer = ImGui.GetFrameHeightWithSpacing() + (6 * scale);
            var avail = ImGui.GetContentRegionAvail() - new Vector2(0, footer);
            if (PlotPhotos.Texture(plugin.Photos.PathOf(photo)) is { } texture && texture.Width > 0)
            {
                var fit = Math.Min(avail.X / texture.Width, avail.Y / texture.Height);
                var size = new Vector2(texture.Width, texture.Height) * fit;
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((avail.X - size.X) / 2));
                ImGui.Image(texture.Handle, size);
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, avail.Y - size.Y - ImGui.GetStyle().ItemSpacing.Y));
            }
            else
            {
                ImGui.Dummy(avail);
            }

            ImGuiHelpers.ScaledDummy(2f);
            using (ImRaii.Disabled(plot.Photos.Count < 2))
            {
                if (Widgets.IconButton("##photo-prev", FontAwesomeIcon.ChevronLeft))
                {
                    OpenPhoto(plot, (viewerIndex + plot.Photos.Count - 1) % plot.Photos.Count);
                }

                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Muted, $"{viewerIndex + 1} of {plot.Photos.Count}");
                ImGui.SameLine();
                if (Widgets.IconButton("##photo-next", FontAwesomeIcon.ChevronRight))
                {
                    OpenPhoto(plot, (viewerIndex + 1) % plot.Photos.Count);
                }
            }

            ImGui.SameLine(0, 14 * scale);
            var removeWidth = Dalamud.Interface.Components.ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.TrashAlt, "Remove");
            ImGui.SetNextItemWidth(Math.Max(80 * scale, ImGui.GetContentRegionAvail().X - removeWidth - (10 * scale)));
            if (ImGui.InputTextWithHint("##photo-caption", "Add a caption, such as View from the yard", ref viewerCaption, 80))
            {
                photo.Caption = viewerCaption;
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                photo.Caption = viewerCaption.Trim();
                plugin.Store.Save();
            }

            ImGui.SameLine();
            if (Dalamud.Interface.Components.ImGuiComponents.IconButtonWithText(FontAwesomeIcon.TrashAlt, "Remove") && ImGui.GetIO().KeyShift)
            {
                plugin.Photos.Remove(plot, photo);
                if (plot.Photos.Count > 0)
                {
                    OpenPhoto(plot, Math.Min(viewerIndex, plot.Photos.Count - 1));
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Hold Shift and click to remove this photo. EstateKeeper's copy is deleted; your original screenshot stays.");
            }
        }

        ImGui.End();
    }
}
