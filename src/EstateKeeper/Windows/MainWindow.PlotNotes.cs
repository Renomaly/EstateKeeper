using System.Globalization;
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
    private static Vector4 YesText => Theme.Good;
    private static Vector4 YesFill => Theme.WithAlpha(Theme.Good, 0.14f);
    private static Vector4 YesBorder => Theme.WithAlpha(Theme.Good, 0.6f);
    private static Vector4 NoText => Theme.Bad;
    private static Vector4 NoFill => Theme.WithAlpha(Theme.Bad, 0.12f);
    private static Vector4 NoBorder => Theme.WithAlpha(Theme.Bad, 0.55f);
    private static Vector4 MustGold => Theme.Accent;
    private static Vector4 MustFill => Theme.WithAlpha(Theme.Accent, 0.14f);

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
    private string? checklistPending;

    private List<ViewingCriterion> Checklist => plugin.Store.Data.ViewingChecklist ??= ViewingChecklist.Defaults();

    private void StartWatchNote(WatchedPlot plot)
    {
        watchNoteEditing = plot.Id;
        watchNoteDraft = OneLine(plot.Note);
        watchNoteFocus = true;
    }

    private static string OneLine(string note) => string.Join(" / ", note.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>
    /// The checklist on a Watchlist row (Renomaly chose "Score with dots", 2026-12-12): must-have status and "3 of 6", then
    /// one dot per criterion (green ticked, red crossed, grey not checked, gold ring for must-haves). Hover lists them.
    /// Returns the x where it ends.
    /// </summary>
    private float DrawChecklistScore(WatchedPlot plot, Vector2 at, float right)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();
        var checklist = Checklist.OrderByDescending(c => c.MustHave).ToList();
        if (checklist.Count == 0)
        {
            return at.X;
        }

        var must = ViewingChecklist.MustHaves(plot, Checklist);
        var ticked = checklist.Count(c => plot.MarkOf(c.Id) == ViewingMark.Yes);
        var x = at.X;
        draw.PushClipRect(new Vector2(at.X, at.Y - 2), new Vector2(right, at.Y + line + 2), true);
        if (must.AnyChecked)
        {
            var (text, colour) = MustHaveLine(must, full: false);
            if (text.StartsWith("★ ", StringComparison.Ordinal))
            {
                draw.AddText(new Vector2(x, at.Y), ImGui.GetColorU32(MustGold), "★");
                x += ImGui.CalcTextSize("★ ").X;
                text = text[2..];
            }

            draw.AddText(new Vector2(x, at.Y), ImGui.GetColorU32(colour), text);
            x += ImGui.CalcTextSize(text).X;
            draw.AddText(new Vector2(x, at.Y), ImGui.GetColorU32(Theme.Muted), ", ");
            x += ImGui.CalcTextSize(", ").X;
        }

        var score = $"{ticked} of {checklist.Count}";
        draw.AddText(new Vector2(x, at.Y), ImGui.GetColorU32(ticked > 0 ? YesText : Theme.Muted), score);
        x += ImGui.CalcTextSize(score).X + (7 * scale);

        var radius = line * 0.22f;
        var cy = at.Y + (line / 2);
        foreach (var criterion in checklist)
        {
            var mark = plot.MarkOf(criterion.Id);
            var fill = mark switch { ViewingMark.Yes => YesBorder, ViewingMark.No => NoText, _ => Theme.Surface3 };
            var centre = new Vector2(x + radius, cy);
            draw.AddCircleFilled(centre, radius, ImGui.GetColorU32(fill));
            if (criterion.MustHave)
            {
                draw.AddCircle(centre, radius + (2 * scale), ImGui.GetColorU32(MustGold), 0, 1.5f * scale);
            }

            x += (radius * 2) + ((criterion.MustHave ? 6 : 4) * scale);
        }

        draw.PopClipRect();
        var end = Math.Min(x, right);
        if (ImGui.IsMouseHoveringRect(new Vector2(at.X, at.Y), new Vector2(end, at.Y + line)) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))
        {
            var lines = checklist.Where(c => plot.MarkOf(c.Id) != ViewingMark.None)
                .Select(c => $"{(c.MustHave ? "★ " : string.Empty)}{(plot.MarkOf(c.Id) == ViewingMark.Yes ? "✓" : "✕")} {c.Name}")
                .ToList();
            var notChecked = checklist.Where(c => plot.MarkOf(c.Id) == ViewingMark.None).Select(c => c.Name).ToList();
            if (notChecked.Count > 0)
            {
                lines.Add($"Not checked: {string.Join(", ", notChecked)}");
            }

            Widgets.Tooltip(string.Join("\n", lines));
        }

        return end;
    }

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
        var iconWidth = Widgets.IconWidth(FontAwesomeIcon.ShoePrints) * 0.8f;
        var total = iconWidth + (5 * scale) + ImGui.CalcTextSize(text).X;
        var x = centreX - (total / 2);
        Widgets.DrawIcon(FontAwesomeIcon.ShoePrints, new Vector2(x + (iconWidth / 2), y + (line * 0.52f)), 13 * scale, ImGui.GetColorU32(YesText));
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

        var shown = Widgets.Fit(OneLine(plot.Note), right - at.X);
        ImGui.GetWindowDrawList().AddText(at, ImGui.GetColorU32(NoteColour), shown);
        ImGui.SetCursorScreenPos(at);
        ImGui.InvisibleButton($"##watch-note-edit-{plot.Id}", new Vector2(Math.Max(1, ImGui.CalcTextSize(shown).X), line));
        var over = ImGui.IsItemHovered();
        if (over)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.TextInput);
            Widgets.Tooltip(shown != plot.Note ? plot.Note + "\n\nClick to edit" : "Click to edit the note");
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

    // The room an icon takes in a chip, at 100% UI scale.
    private const float ChipIcon = 18;

    private static float ViewingChipWidth(ViewingCriterion item, ViewingMark mark) =>
        Widgets.NoteWidth(item.Name) + ((24 + (item.MustHave ? ChipIcon : 0) + (mark == ViewingMark.None ? 0 : ChipIcon)) * ImGuiHelpers.GlobalScale);

    /// <summary>A checklist chip in the details: click once for ✓, twice for ✕, three times to clear.</summary>
    private bool ViewingChip(WatchedPlot plot, ViewingCriterion item, string scope)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var mark = plot.MarkOf(item.Id);
        var size = new Vector2(ViewingChipWidth(item, mark), Widgets.ChipHeight);
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##viewing-{scope}{plot.Id}-{item.Id}", size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var (fill, border, colour) = mark switch
        {
            ViewingMark.Yes => (YesFill, YesBorder, YesText),
            ViewingMark.No => (NoFill, NoBorder, NoText),
            _ => (Vector4.Zero, hovered ? Theme.Text : Theme.Middle, hovered ? Theme.Text : Theme.Muted),
        };
        var inset = new Vector2(0.75f * scale);
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(fill), size.Y / 2);
        draw.AddRect(at + inset, at + size - inset, ImGui.GetColorU32(border), size.Y / 2, ImDrawFlags.None, 1.5f * scale);
        Widgets.Outline(at, at + size, size.Y / 2);
        var x = at.X + (12 * scale);
        var middle = at.Y + (size.Y / 2);
        if (item.MustHave)
        {
            Widgets.DrawIcon(FontAwesomeIcon.Star, new Vector2(x + (6 * scale), middle), 11 * scale, ImGui.GetColorU32(MustGold));
            x += ChipIcon * scale;
        }

        if (mark != ViewingMark.None)
        {
            Widgets.DrawIcon(mark == ViewingMark.No ? FontAwesomeIcon.Times : FontAwesomeIcon.Check, new Vector2(x + (6 * scale), middle), 11 * scale, ImGui.GetColorU32(colour));
            x += ChipIcon * scale;
        }

        using (plugin.Fonts.Note.Push())
        {
            draw.AddText(new Vector2(x, MathF.Round(middle - (ImGui.GetTextLineHeight() / 2))), ImGui.GetColorU32(colour), item.Name);
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            var tip = item.MustHave ? (item.Description.Length > 0 ? $"Must-have. {item.Description}" : "Must-have") : item.Description;
            Widgets.Tooltip((tip.Length > 0 ? tip + "\n\n" : string.Empty) + "Click once to tick, again to cross, again to clear.");
        }

        if (clicked)
        {
            plot.Cycle(item.Id);
            plugin.Store.Save();
        }

        return clicked;
    }

    /// <summary>The "Your notes" section of the plot details: rating, viewing checklist with the visit, and the note.</summary>
    private void DrawYourNotes(WatchedPlot? watched, string key, DateTimeOffset now, WatchedPlot? kept = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (watched is null)
        {
            // Notes from an earlier watch are kept for this address and come back when it's starred again (Renomaly, 2026-12-12).
            var keptSummary = new List<(string, Vector4)>();
            if (kept is not null)
            {
                keptSummary.Add(("Kept from before", Theme.Muted));
                if (kept.Yes.Count > 0)
                {
                    keptSummary.Add(($"{kept.Yes.Count} ticked", Theme.Muted));
                }

                if (kept.Photos.Count > 0)
                {
                    keptSummary.Add((kept.Photos.Count == 1 ? "1 photo" : $"{kept.Photos.Count} photos", Theme.Muted));
                }
            }
            else
            {
                keptSummary.Add(("Star this plot to add notes", Theme.Faint));
            }

            if (DetailFold("notes", key, "Your notes", keptSummary))
            {
                ImGui.PushTextWrapPos(0);
                if (kept is not null)
                {
                    if (kept.Note.Length > 0)
                    {
                        ImGui.TextColored(Theme.Text, kept.Note);
                    }

                    ImGui.TextColored(Theme.Muted, "Star this plot again to bring back your note, checklist, visit and photos.");
                }
                else
                {
                    ImGui.TextColored(Theme.Muted, "Star this plot to rate it, keep a note and tick off a viewing checklist.");
                }

                ImGui.PopTextWrapPos();
                ImGuiHelpers.ScaledDummy(4f);
            }

            return;
        }

        // Summary: rating, then how much of the checklist is filled in.
        var all = Checklist;
        var ticked = all.Count(c => watched.MarkOf(c.Id) == ViewingMark.Yes);
        var summary = new List<(string, Vector4)> { (WatchedPlot.NameOf(watched.Want), Theme.Muted) };
        if (all.Count > 0)
        {
            summary.Add(($"{ticked} of {all.Count} ticked", Theme.Muted));
        }

        if (DetailFold("notes", key, "Your notes", summary))
        {
            DrawNotesBody(watched, key, now, scale);
            ImGuiHelpers.ScaledDummy(4f);
        }

        if (DetailFold("photos", key, "Photos", [(watched.Photos.Count switch { 0 => "None yet", 1 => "1 photo", var n => $"{n} photos" }, Theme.Muted)]))
        {
            DrawPhotoStrip(watched, key, label: false);
            ImGuiHelpers.ScaledDummy(4f);
        }
    }

    private void DrawNotesBody(WatchedPlot watched, string key, DateTimeOffset now, float scale)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Your rating");
        ImGui.SameLine(0, 10 * scale);
        foreach (var want in new[] { PlotWant.Favourite, PlotWant.Normal, PlotWant.Backup })
        {
            var on = watched.Want == want;
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((ImGui.GetFrameHeight() - Widgets.ChipHeight) / 2));
            if (Widgets.Chip($"{WatchedPlot.NameOf(want)}##want-{key}-{want}", on, tick: false) && !on)
            {
                watched.Want = want;
                plugin.Store.Save();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("The entry planner weighs this against the chance: favourites count double, backups half.");
            }

            ImGui.SameLine(0, 6 * scale);
        }

        ImGui.NewLine();
        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Muted, "Viewing checklist");
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Visits are recorded when you open the plot's placard.");
        }

        // Only a real visit is shown here; "Not visited yet" just took up room (Renomaly, 2026-12-12).
        if (watched.VisitedAt is { } v)
        {
            ImGui.SameLine(0, 10 * scale);
            var visitedAt = ImGui.GetCursorScreenPos();
            var visitedText = Viewing.VisitedText(v, now);
            var iconWidth = (Widgets.IconWidth(FontAwesomeIcon.ShoePrints) * 0.8f) + (5 * scale);
            DrawVisited(watched, visitedAt.X + ((iconWidth + ImGui.CalcTextSize(visitedText).X) / 2), visitedAt.Y, now);
        }

        // "Edit checklist" on the right: one list of the player's own criteria for every plot.
        const string edit = "Edit checklist";
        var pencil = 12 * scale;
        var editWidth = pencil + (5 * scale) + ImGui.CalcTextSize(edit).X;
        Widgets.SameLineRight(editWidth);
        var editAt = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton($"##checklist-edit-{key}", new Vector2(editWidth, ImGui.GetTextLineHeight())))
        {
            checklistPending = null;
            ImGui.OpenPopup($"##checklist-editor-{key}");
        }

        var editHovered = ImGui.IsItemHovered();
        var editColour = ImGui.GetColorU32(editHovered ? Theme.AccentHover : Theme.Accent);
        var editLine = ImGui.GetTextLineHeight();
        Widgets.DrawIcon(FontAwesomeIcon.Pen, new Vector2(editAt.X + (pencil / 2), editAt.Y + (editLine * 0.52f)), 12 * scale, editColour);
        ImGui.GetWindowDrawList().AddText(new Vector2(editAt.X + pencil + (5 * scale), editAt.Y), editColour, edit);
        if (editHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("Add, rename, reorder or remove criteria, or start from a ready-made set. One list for every plot.");
        }

        DrawChecklistEditor(key);

        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var startX = ImGui.GetCursorPosX();
        var checklist = Checklist.OrderByDescending(c => c.MustHave).ToList();
        if (checklist.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "Your checklist is empty. Use Edit checklist to add criteria.");
        }

        for (var i = 0; i < checklist.Count; i++)
        {
            var item = checklist[i];
            if (i > 0)
            {
                ImGui.SameLine(0, 6 * scale);
                var next = ViewingChipWidth(item, watched.MarkOf(item.Id));
                if (ImGui.GetCursorPosX() + next > right)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(startX);
                }
            }

            ViewingChip(watched, item, key);
        }

        var must = ViewingChecklist.MustHaves(watched, Checklist);
        if (must.Total > 0)
        {
            var (text, colour) = MustHaveLine(must, full: true);
            ImGui.TextColored(colour, text);
        }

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

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Shown on the Watchlist row. Stays on your computer.");
        }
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
            draw.AddRectFilled(new Vector2(at.X, at.Y + size.Y - line - (6 * scale)), at + size, ImGui.GetColorU32(new Vector4(0, 0, 0, 0.45f)), rounding, ImDrawFlags.RoundCornersBottom);
            draw.AddText(new Vector2(at.X + (6 * scale), at.Y + size.Y - line - (3 * scale)), 0xFFFFFFFF, Widgets.Fit(caption, size.X - (12 * scale)));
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

    /// <summary>The photos in Your notes: thumbnails (click to open big), then "+ Add photo".</summary>
    private void DrawPhotoStrip(WatchedPlot plot, string key, bool label = true)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (label)
        {
            ImGui.TextColored(Theme.Muted, plot.Photos.Count == 0 ? "Photos" : $"Photos {plot.Photos.Count}");
        }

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
        using var popup = Widgets.Popup($"##photo-picker-{key}{plot.Id}");
        if (!popup)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Text, $"Attach a screenshot to Ward {plot.Ward}, Plot {plot.Plot}");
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
            if (Widgets.Button("Show older"))
            {
                pickerCount += 12;
            }
        }
    }

    /// <summary>The photo viewer: one photo big, with arrows to step through them, its caption, and Remove.</summary>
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
        using var look = Theme.Push(HuntPalette(), ownHeader: true);
        ImGui.SetNextWindowSize(new Vector2(720, 540) * scale, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(420, 280) * scale, new Vector2(4000, 4000));
        if (ImGui.Begin($"{plot.Label}###estatekeeper-photo", ref viewerOpen, WindowHeader.Flags | ImGuiWindowFlags.NoSavedSettings))
        {
            using var content = Theme.PushContent();
            var taken = photo.TakenAt == default ? string.Empty : $"Taken {photo.TakenAt.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.CurrentCulture)}";
            if (WindowHeader.DrawPlot("plot-photo", (plot.District, plot.Ward, plot.Plot), taken, HuntNight, [WindowHeader.Close], low: true) is not null)
            {
                viewerOpen = false;
            }

            var frame = WindowFrame.Of("plot-photo");
            frame.Body(() => DrawPhoto(photo));
            DrawPhotoFoot(frame, plot, photo);
        }

        ImGui.End();
    }

    /// <summary>The photo, as large as the window has room for.</summary>
    private void DrawPhoto(PlotPhoto photo)
    {
        if (PlotPhotos.Texture(plugin.Photos.PathOf(photo)) is not { } texture || texture.Width <= 0)
        {
            Widgets.Note("This photo can't be shown right now.");
            return;
        }

        var room = ImGui.GetContentRegionAvail();
        var size = new Vector2(texture.Width, texture.Height);
        size *= Math.Min(room.X / size.X, room.Y / size.Y);
        var at = ImGui.GetCursorScreenPos() + ((room - size) / 2);
        ImGui.GetWindowDrawList().AddImageRounded(texture.Handle, at, at + size, Vector2.Zero, Vector2.One, 0xFFFFFFFF, 10 * ImGuiHelpers.GlobalScale);
    }

    /// <summary>Under the photo: the arrows to the others, its caption, and Remove.</summary>
    private void DrawPhotoFoot(WindowFrame frame, WatchedPlot plot, PlotPhoto photo)
    {
        var scale = ImGuiHelpers.GlobalScale;
        using var shape = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, frame.ButtonPad);
        var end = ImGui.GetCursorPosX() + ImGui.GetWindowWidth() - (2 * frame.Pad.X * scale);
        if (plot.Photos.Count > 1)
        {
            if (Widgets.IconButton("##photo-prev", FontAwesomeIcon.ChevronLeft, filled: true))
            {
                OpenPhoto(plot, (viewerIndex + plot.Photos.Count - 1) % plot.Photos.Count);
            }

            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, $"{viewerIndex + 1} of {plot.Photos.Count}");
            ImGui.SameLine();
            if (Widgets.IconButton("##photo-next", FontAwesomeIcon.ChevronRight, filled: true))
            {
                OpenPhoto(plot, (viewerIndex + 1) % plot.Photos.Count);
            }

            ImGui.SameLine(0, 14 * scale);
        }

        var gap = 10 * scale;
        ImGui.SetNextItemWidth(Math.Max(80 * scale, end - ImGui.GetCursorPosX() - gap - Widgets.IconTextButtonWidth(FontAwesomeIcon.TrashAlt, "Remove")));
        if (ImGui.InputTextWithHint("##photo-caption", "Add a caption, such as View from the yard", ref viewerCaption, 80))
        {
            photo.Caption = viewerCaption;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            photo.Caption = viewerCaption.Trim();
            plugin.Store.Save();
        }

        ImGui.SameLine(0, gap);
        if (Widgets.IconTextButton(FontAwesomeIcon.TrashAlt, "Remove") && ImGui.GetIO().KeyShift)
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

    /// <summary>
    /// The checklist editor (Renomaly's approved concept, 2026-12-12): ready-made sets, then one row per criterion with a
    /// drag handle, its name and hover description edited in place, and ✕. Removing a ticked criterion, or replacing the
    /// list with a set while plots have ticks, asks first.
    /// </summary>
    private void DrawChecklistEditor(string key)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowSizeConstraints(new Vector2(520 * scale, 0), new Vector2(720 * scale, 900 * scale));
        using var popup = Widgets.Popup($"##checklist-editor-{key}");
        if (!popup)
        {
            return;
        }

        var data = plugin.Store.Data;
        var list = Checklist;
        Widgets.Heading("Your viewing checklist");
        ImGui.TextColored(Theme.Muted, "These criteria show on every plot you watch.");
        ImGuiHelpers.ScaledDummy(4f);

        // Ready-made sets.
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Start from a set:");
        foreach (var set in ViewingChecklist.Sets)
        {
            ImGui.SameLine();
            if (Widgets.Button($"{set.Name}##checklist-set-{set.Name}"))
            {
                if (ViewingChecklist.PlotsMarked(data) > 0)
                {
                    checklistPending = "set:" + set.Name;
                }
                else
                {
                    ViewingChecklist.Apply(data, set);
                    plugin.Store.Save();
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(string.Join("\n", set.Items.Select(i => i.Name)));
            }
        }

        if (checklistPending is { } pending && pending.StartsWith("set:", StringComparison.Ordinal))
        {
            var set = ViewingChecklist.Sets.First(s => "set:" + s.Name == pending);
            var marked = ViewingChecklist.PlotsMarked(data);
            ImGui.TextColored(Theme.Caution, $"Replace your checklist with {set.Name}? Ticks on {(marked == 1 ? "1 plot" : $"{marked} plots")} are cleared where a criterion goes.");
            if (Widgets.Button("Replace##checklist-set-yes"))
            {
                ViewingChecklist.Apply(data, set);
                plugin.Store.Save();
                checklistPending = null;
            }

            ImGui.SameLine();
            if (Widgets.Button("Cancel##checklist-set-no"))
            {
                checklistPending = null;
            }
        }

        ImGuiHelpers.ScaledDummy(4f);

        // One row per criterion.
        var frame = ImGui.GetFrameHeight();
        var nameWidth = 170 * scale;
        Guid? remove = null;
        for (var i = 0; i < list.Count; i++)
        {
            var criterion = list[i];
            using var id = ImRaii.PushId(criterion.Id.ToString());
            var rowStart = ImGui.GetCursorScreenPos();
            var rowWidth = ImGui.GetContentRegionAvail().X;
            var rowHeight = frame + (10 * scale);
            Widgets.Rule(rowStart, rowWidth);
            ImGui.SetCursorScreenPos(rowStart + new Vector2(0, 5 * scale));

            // Drag handle: drag up or down to reorder.
            var handleAt = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##handle", new Vector2(frame * 0.7f, frame));
            var handleActive = ImGui.IsItemActive();
            if (ImGui.IsItemHovered() || handleActive)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            Widgets.DrawIcon(FontAwesomeIcon.GripVertical, handleAt + new Vector2(frame * 0.35f, frame / 2), 13 * scale, ImGui.GetColorU32(handleActive ? Theme.Accent : Theme.Muted));

            if (handleActive && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                var delta = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Y;
                var target = delta < -rowHeight / 2 ? i - 1 : delta > rowHeight / 2 ? i + 1 : i;
                if (target != i && target >= 0 && target < list.Count)
                {
                    ViewingChecklist.Move(data, i, target);
                    ImGui.ResetMouseDragDelta(ImGuiMouseButton.Left);
                    plugin.Store.Save();
                }
            }

            // Name and description, edited in place; they look like plain text until hovered or clicked.
            using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Theme.Surface2).Push(ImGuiCol.FrameBgActive, Theme.Background))
            {
                ImGui.SameLine();
                var name = criterion.Name;
                ImGui.SetNextItemWidth(nameWidth);
                if (ImGui.InputTextWithHint("##name", "Name", ref name, 32))
                {
                    criterion.Name = name;
                }

                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    criterion.Name = criterion.Name.Trim().Length > 0 ? criterion.Name.Trim() : "Untitled";
                    plugin.Store.Save();
                }

                ImGui.SameLine();
                var description = criterion.Description;
                ImGui.SetNextItemWidth(Math.Max(60 * scale, ImGui.GetContentRegionAvail().X - frame - MustToggleWidth() - (18 * scale)));
                using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted))
                {
                    if (ImGui.InputTextWithHint("##description", "Hover description (optional)", ref description, 120))
                    {
                        criterion.Description = description;
                    }
                }

                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    criterion.Description = criterion.Description.Trim();
                    plugin.Store.Save();
                }
            }

            ImGui.SameLine();
            if (MustToggle(criterion))
            {
                plugin.Store.Save();
            }

            ImGui.SameLine();
            if (Widgets.IconButton("##remove", FontAwesomeIcon.Times))
            {
                if (ViewingChecklist.PlotsMarked(data, criterion.Id) > 0)
                {
                    checklistPending = "remove:" + criterion.Id;
                }
                else
                {
                    remove = criterion.Id;
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Remove this criterion");
            }

            ImGui.SetCursorScreenPos(rowStart + new Vector2(0, rowHeight));

            if (checklistPending == "remove:" + criterion.Id)
            {
                var marked = ViewingChecklist.PlotsMarked(data, criterion.Id);
                ImGui.TextColored(Theme.Caution, $"Remove {criterion.Name}? It's ticked or crossed on {(marked == 1 ? "1 plot" : $"{marked} plots")}.");
                ImGui.SameLine();
                if (Widgets.SmallButton("Remove##confirm"))
                {
                    remove = criterion.Id;
                    checklistPending = null;
                }

                ImGui.SameLine();
                if (Widgets.SmallButton("Keep##cancel"))
                {
                    checklistPending = null;
                }
            }
        }

        if (remove is { } gone)
        {
            ViewingChecklist.Remove(data, gone);
            plugin.Store.Save();
        }

        // Add a criterion.
        Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        ImGuiHelpers.ScaledDummy(4f);
        using (ImRaii.Disabled(list.Count >= ViewingChecklist.Max))
        {
            if (Widgets.LinkText("Add a criterion"))
            {
                ViewingChecklist.Add(data, "New criterion");
                plugin.Store.Save();
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, $"{list.Count} of {ViewingChecklist.Max}");
        Widgets.SameLineRight(Widgets.ButtonWidth("Done"));
        if (Widgets.PrimaryButton("Done"))
        {
            checklistPending = null;
            plugin.Store.Save();
            ImGui.CloseCurrentPopup();
        }
    }

    private static float MustToggleWidth() => Widgets.ChipWidth("Must-have", tick: false) + (ChipIcon * ImGuiHelpers.GlobalScale);

    /// <summary>The "★ Must-have" pill in the checklist editor. Returns true when it was switched.</summary>
    private static bool MustToggle(ViewingCriterion criterion)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var room = new Vector2(MustToggleWidth(), ImGui.GetFrameHeight());
        var start = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##must", room);
        var hovered = ImGui.IsItemHovered();
        var on = criterion.MustHave;
        var size = new Vector2(room.X, Widgets.ChipHeight);
        var at = start + new Vector2(0, (room.Y - size.Y) / 2);
        var draw = ImGui.GetWindowDrawList();
        var inset = new Vector2(0.75f * scale);
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(on ? MustFill : Vector4.Zero), size.Y / 2);
        draw.AddRect(at + inset, at + size - inset, ImGui.GetColorU32(on ? MustGold : hovered ? Theme.Text : Theme.Middle), size.Y / 2, ImDrawFlags.None, 1.5f * scale);
        Widgets.Outline(at, at + size, size.Y / 2);
        var colour = ImGui.GetColorU32(on ? MustGold : hovered ? Theme.Text : Theme.Muted);
        var middle = at.Y + (size.Y / 2);
        Widgets.DrawIcon(FontAwesomeIcon.Star, new Vector2(at.X + (18 * scale), middle), 11 * scale, colour);
        using (Theme.Fonts.Note.Push())
        {
            draw.AddText(new Vector2(at.X + ((12 + ChipIcon) * scale), MathF.Round(middle - (ImGui.GetTextLineHeight() / 2))), colour, "Must-have");
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(on
                ? "A must-have. Plots you've checked and crossed on it are ranked lower, left out of the entry planner and skip favourable alerts, unless you rated them Favourite: your rating always wins."
                : "Make this a must-have. Only plots you've actually checked are affected.");
        }

        if (clicked)
        {
            criterion.MustHave = !on;
        }

        return clicked;
    }

    /// <summary>The must-have status line: all met, the missing ones, or how many are checked.</summary>
    private static (string Text, Vector4 Colour) MustHaveLine(MustHaveStatus must, bool full)
    {
        if (must.IsMissing)
        {
            return ($"✕ {string.Join(", ", must.Missing.Select(c => c.Name))}", NoText);
        }

        if (must.AllMet)
        {
            return ("★ All must-haves", YesText);
        }

        if (!must.AnyChecked)
        {
            return (full ? (must.Total == 1 ? "1 must-have not checked yet" : $"{must.Total} must-haves not checked yet") : string.Empty, Theme.Faint);
        }

        var left = must.Unchecked.Count;
        return (full
            ? $"{(left == 1 ? "1 must-have" : $"{left} must-haves")} not checked yet: {string.Join(", ", must.Unchecked.Select(c => c.Name))}"
            : $"{must.Met.Count} of {must.Total} must-haves checked", Theme.Faint);
    }

    /// <summary>Whether a must-have rules the plot out (checked, crossed, and not a favourite).</summary>
    private bool RuledOut(string world, Core.Housing.ResidentialDistrict district, int ward, int plot) =>
        ViewingChecklist.RuledOut(plugin.Store.Watchlist.All.FirstOrDefault(p => p.IsAt(world, district, ward, plot)), Checklist);

    /// <summary>Where a plot stands on the player's must-haves.</summary>
    private MustHaveStatus MustHavesOf(string world, Core.Housing.ResidentialDistrict district, int ward, int plot) =>
        ViewingChecklist.MustHaves(plugin.Store.Watchlist.All.FirstOrDefault(p => p.IsAt(world, district, ward, plot)), Checklist);

    /// <summary>
    /// The "Your checklist" section of a Compare card (Renomaly's approved concept, 2026-12-12): visit on the right,
    /// a summary line (must-haves, ticks, Best), one row per criterion with ✓ / ✕ / Not checked (click to change),
    /// then the note on one line.
    /// </summary>
    private void DrawCompareChecklist(WatchedPlot plot, bool best, int slot)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var now = DateTimeOffset.UtcNow;
        var checklist = Checklist.OrderByDescending(c => c.MustHave).ToList();

        // Section label with the visit on the right.
        ImGuiHelpers.ScaledDummy(5f);
        var rule = ImGui.GetCursorScreenPos();
        var areaRight = rule.X + ImGui.GetContentRegionAvail().X;
        Widgets.Rule(rule, areaRight - rule.X);
        ImGui.Dummy(new Vector2(0, 5 * scale));
        Widgets.GroupName("Your checklist");
        var labelY = ImGui.GetItemRectMin().Y;
        var visited = plot.VisitedAt is { } v ? Viewing.VisitedText(v, now) : "Not visited yet";
        float shoe;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            shoe = plot.VisitedAt is null ? 0 : (ImGui.CalcTextSize(FontAwesomeIcon.ShoePrints.ToIconString()).X * 0.8f) + (5 * scale);
        }

        var visitedWidth = shoe + ImGui.CalcTextSize(visited).X;
        DrawVisited(plot, areaRight - (visitedWidth / 2), labelY, now);

        if (checklist.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "Your checklist is empty");
            return;
        }

        // Summary.
        var must = ViewingChecklist.MustHaves(plot, checklist);
        var ticked = checklist.Count(c => plot.Yes.Contains(c.Id));
        if (!plot.HasMarks)
        {
            ImGui.TextColored(Theme.Faint, "Not checked yet");
        }
        else
        {
            if (must.Total > 0 && must.AnyChecked && (must.IsMissing || must.AllMet))
            {
                var (text, colour) = MustHaveLine(must, full: false);
                ImGui.TextColored(colour, text);
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Muted, ", ");
                ImGui.SameLine(0, 0);
            }

            ImGui.TextColored(Theme.Text, $"{ticked} of {checklist.Count} ticked");
            if (best)
            {
                ImGui.SameLine();
                BestPill();
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("The best checklist here: every must-have ticked and the most ticks. It only compares checklists; your own rating is separate and always wins.");
                }
            }
        }

        // One row per criterion.
        var iconSize = ImGui.GetTextLineHeight() * 0.8f;
        foreach (var criterion in checklist)
        {
            var x = ImGui.GetCursorScreenPos();
            if (criterion.MustHave)
            {
                Widgets.DrawIcon(FontAwesomeIcon.Star, new Vector2(x.X + (iconSize / 2), x.Y + (ImGui.GetTextLineHeight() * 0.52f)), 12 * scale, ImGui.GetColorU32(MustGold));
                ImGui.SetCursorScreenPos(new Vector2(x.X + iconSize + (5 * scale), x.Y));
            }

            ImGui.TextColored(Theme.Muted, criterion.Name);
            if (ImGui.IsItemHovered() && (criterion.MustHave || criterion.Description.Length > 0))
            {
                Widgets.Tooltip(criterion.MustHave ? (criterion.Description.Length > 0 ? $"Must-have. {criterion.Description}" : "Must-have") : criterion.Description);
            }

            var mark = plot.MarkOf(criterion.Id);
            const string notChecked = "Not checked";
            var icon = mark == ViewingMark.Yes ? FontAwesomeIcon.Check : FontAwesomeIcon.Times;
            var valueWidth = mark == ViewingMark.None ? ImGui.CalcTextSize(notChecked).X : Widgets.IconWidth(icon);
            Widgets.SameLineRight(valueWidth);
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##cmp-check-{slot}-{criterion.Id}", new Vector2(valueWidth, ImGui.GetTextLineHeight())))
            {
                plot.Cycle(criterion.Id);
                plugin.Store.Save();
            }

            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            if (mark == ViewingMark.None)
            {
                draw.AddText(at, ImGui.GetColorU32(hovered ? Theme.Text : Theme.Muted), notChecked);
            }
            else
            {
                Widgets.DrawIcon(icon, at + new Vector2(valueWidth / 2, ImGui.GetTextLineHeight() * 0.52f), 14 * scale, ImGui.GetColorU32(mark == ViewingMark.Yes ? YesText : NoText));
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Click to tick, again to cross, again to clear");
            }
        }

        // The note on one line.
        if (plot.Note.Length > 0)
        {
            ImGuiHelpers.ScaledDummy(2f);
            var at = ImGui.GetCursorScreenPos();
            var line = OneLine(plot.Note);
            var fits = Widgets.Fit(line, areaRight - at.X);
            ImGui.TextColored(NoteColour, fits);
            if (ImGui.IsItemHovered() && fits != line)
            {
                Widgets.Tooltip(plot.Note);
            }
        }
    }
}
