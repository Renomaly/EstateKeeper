using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Travel;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The plot list's rows (Renomaly approved the Daylight mock-ups, 2026-12-23): where a plot is and who it's for, with what it
/// costs and who can buy it, its entries and how old that count is, what they may end at, the chance, and a star to watch it.
/// Two lines each, or one line under column headings when the player wants more rows than pictures. The rows of the watched
/// plots also have the player's note, checklist and photos, and a way to travel there.
/// </summary>
internal sealed partial class MainWindow
{
    // The line under a watched plot's row that has the player's note, and the box it's typed into.
    private const float RowNoteTall = 20;
    private const float RowNoteBoxTall = 35;

    // "observed 42m ago" is as wide as this column. The letters are a little wider or narrower at other sizes, so it may take
    // some of the gap after it.
    private const float SeenWide = 118;
    private const float SeenRoom = SeenWide + 6;

    /// <summary>
    /// Where a row's parts go, at 100% UI scale and counted from the window's edge. Amounts stand against their right edge,
    /// words start at their left one. A part without a place isn't shown.
    /// </summary>
    private readonly record struct PlotRowShape(
        bool Narrow, int Lines, float Height, float Left, Vector2 Picture, float Name, float NameEnd, float? Size, float? Price, float? OpenTo, float Entries, float? Read, float? Close, float Chance, float? Travel, float Star)
    {
        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">The list's width.</param>
        /// <param name="closes">Whether any row says what its entries may end at.</param>
        /// <param name="rough">Whether any row's chance is a rough one, which stands behind a wave.</param>
        /// <param name="travel">Whether the rows have a way to travel there.</param>
        /// <param name="chances">Whether any row has a chance. Without one its column isn't there.</param>
        public static PlotRowShape For(float width, bool closes, bool rough, bool travel, bool chances = true)
        {
            var narrow = width < PlotColumnsFrom;
            var minimal = Theme.Display == DisplayOption.Minimal;
            var go = travel ? 30f : 0;
            if (narrow ? !minimal : Theme.Display == DisplayOption.Immersive)
            {
                // The smallest window needs its room for the longest addresses, such as "Lavender Beds, W14 P33".
                var small = width < 480;
                var (left, right) = narrow ? (18f, 18f) : (32f, 24f);
                var picture = small ? new Vector2(44, 32) : narrow ? new Vector2(56, 38) : new Vector2(66, 39);
                var (gap, star) = narrow ? (small ? 9f : 11f, 14f) : (14f, 16f);
                var room = chances ? Math.Max(narrow ? 52 : 62, rough ? 70 : 0) : narrow ? 0 : 20;
                var chance = width - right - star - gap - go;
                float? close = closes && !narrow ? chance - room - gap - 92 : null;
                var entries = narrow ? chance - room - gap : (close ?? chance - room) - gap - SeenWide;
                return new PlotRowShape(
                    narrow, 2, narrow && Theme.Display == DisplayOption.Immersive ? 54 : 48, left, picture, left + picture.X + gap, entries - gap,
                    null, null, null, entries, null, close, chance, travel ? chance + 21 : null, width - right - (star / 2));
            }

            if (narrow)
            {
                var chance = width - 42 - go;
                float? close = closes ? chance - (rough ? 68 : 58) : null;
                var entries = close is { } at ? at - 46 : chance - (rough ? 68 : 58);

                // The smallest window needs its room for the address.
                var picture = minimal || width < 480 ? new Vector2(24) : new Vector2(40, 25);
                return new PlotRowShape(true, 1, 34, 18, picture, 18 + picture.X + 9, entries - 42, null, null, null, entries, null, close, chance, travel ? chance + 21 : null, width - 25);
            }

            // One line. The buyers give way first, then the size, then the expected end: an address needs this much.
            const float Address = 170;
            var icon = minimal ? new Vector2(20) : new Vector2(46, 28);
            const float From = 32;
            var name = From + icon.X + 12;
            var end = width - 46 - go;
            foreach (var (openTo, size, close) in new[] { (true, true, closes), (false, true, closes), (false, false, closes), (false, false, false) })
            {
                var closeAt = end - 62;
                var read = close ? closeAt - 68 : closeAt;
                var entries = read - 74;
                var openAt = entries - 62 - 58;
                var price = openTo ? openAt - 12 : entries - 62;
                var sizeAt = price - 70 - 54;
                var nameEnd = (size ? sizeAt : price - 58) - 12;
                if (nameEnd - name >= Address || !(openTo || size || close))
                {
                    return new PlotRowShape(
                        false, 1, minimal ? 28 : 36, From, icon, name, nameEnd, size ? sizeAt : null, price, openTo ? openAt : null, entries, read, close ? closeAt : null, end, travel ? end + 21 : null, width - 27);
                }
            }

            throw new System.Diagnostics.UnreachableException();
        }
    }

    // Whether a plot's chance is only a rough one, with little data behind it so far.
    private static bool IsRough(Opportunity? o) => IsRough(o?.Outlook);

    private static bool IsRough(PlotOutlook? outlook) => outlook is { Count.EntriesOpen: true, Confidence.Level: ConfidenceLevel.Low or ConfidenceLevel.InsufficientData };

    // What a plot's entries may end at, while they're still coming in.
    private static ProjectedEntries? AtClose(Opportunity? o) => o?.Outlook is { Count.EntriesOpen: true } outlook ? outlook.Projected : null;

    /// <summary>
    /// The column headings over one-line rows. A click on one sorts by it; the sorted one is bright. Returns their height,
    /// which is 0 over rows of two lines.
    /// </summary>
    private float DrawPlotHeadings(Vector2 at, float width, PlotRowShape shape)
    {
        if (shape.Lines > 1)
        {
            return 0;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var tall = shape.Narrow ? 22f : 26f;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + (new Vector2(width, tall) * scale), ImGui.GetColorU32(Theme.Surface));
        var pen = new Lettering(draw, at);
        var font = plugin.Fonts.Note;
        var config = plugin.Configuration;
        var filter = plugin.Store.Data.PlotFilter;

        void Heading(string text, float x, bool right, PlotSort? by, WatchlistSort? watched = null, string? about = null)
        {
            var sorts = plotsWatching ? watched is not null : by is not null;
            var sorted = plotsWatching ? config.WatchlistSort == watched : by == filter.Sort || (by == PlotSort.BestOdds && filter.Sort == PlotSort.BestOddsInBudget);
            var wide = pen.Width(font, text);
            var left = right ? x - wide : x;
            ImGui.SetCursorScreenPos(pen.At(left - 3, 0));
            var clicked = ImGui.InvisibleButton($"##plots-by-{text}", new Vector2(wide + 6, tall) * scale);
            var pointed = ImGui.IsItemHovered();
            var hovered = sorts && pointed;
            var colour = sorted || hovered ? Theme.Text : Theme.Muted;
            pen.Write(font, left, 0, tall, colour, text);
            if (sorted)
            {
                // Amounts have free room at their left; after the chance comes the star's column, which has no heading.
                pen.Icon(FontAwesomeIcon.CaretDown, right && x != shape.Chance ? left - 8 : left + wide + 8, tall / 2, 11, colour);
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Sort by " + (plotsWatching ? WatchlistSortNames[(int)watched!] : Opportunities.SortName(by!.Value)).ToLowerInvariant());
            }
            else if (pointed && about is not null)
            {
                Widgets.Tooltip(about);
            }

            if (!clicked || !sorts || sorted)
            {
                return;
            }

            if (plotsWatching)
            {
                config.WatchlistSort = watched!.Value;
                plugin.SaveConfiguration();
            }
            else
            {
                filter.Sort = by!.Value;
                plugin.Store.Save();
            }
        }

        Heading("Plot", shape.Name, false, PlotSort.Location);
        if (shape.Size is { } size)
        {
            Heading("Size", size, false, null);
        }

        if (shape.Price is { } price)
        {
            Heading("Price", price, true, PlotSort.Cheapest, WatchlistSort.Price);
        }

        if (shape.OpenTo is { } openTo)
        {
            Heading("Open to", openTo, false, null, about: "Who can buy the plot: one person for a personal house, two for a Free Company's.");
        }

        Heading(shape.Narrow ? "Now" : "Entries", shape.Entries, true, PlotSort.LowestCurrent, WatchlistSort.Competition);
        if (shape.Read is { } read)
        {
            Heading("Observed", read, true, null, about: PlotReading.AboutCount);
        }

        if (shape.Close is { } close)
        {
            Heading(shape.Narrow ? "Close" : "At close", close, true, null, about: "How many entries EstateKeeper expects once entries close, yours included.");
        }

        Heading("Chance", shape.Chance, true, PlotSort.BestOdds, WatchlistSort.WinningChance);
        return tall;
    }

    /// <summary>Draws one plot's row at the cursor. Returns true when it was clicked, other than on something with a click of its own.</summary>
    /// <param name="row">The plot.</param>
    /// <param name="shape">Where its parts go.</param>
    /// <param name="width">The row's width at 100% UI scale.</param>
    /// <param name="ruled">Whether a thin line goes above it.</param>
    /// <param name="selected">Whether it's the one that is open.</param>
    /// <param name="now">The time.</param>
    private bool DrawPlotRow(PlotLine row, PlotRowShape shape, float width, bool ruled, bool selected, DateTimeOffset now)
    {
        var spot = row.At;
        var key = spot.Key;
        var scale = ImGuiHelpers.GlobalScale;
        var editing = row.Watched is { } watched && watchNoteEditing == watched.Id;
        var noted = row.Watched is { } w && (editing || (shape.Lines == 2 && w.Note.Length > 0));
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, shape.Height + (editing ? RowNoteBoxTall : noted ? RowNoteTall : 0)) * scale;
        var after = start + new Vector2(0, size.Y);
        var focused = BeginFocus(key);
        if (focused is null && !ImGui.IsRectVisible(start, start + size))
        {
            ImGui.Dummy(size);
            ImGui.SetCursorScreenPos(after);
            return false;
        }

        // The whole row takes the clicks, and what's on it is drawn by hand.
        bool clicked;
        using (ImRaii.PushColor(ImGuiCol.Header, Vector4.Zero).Push(ImGuiCol.HeaderHovered, Vector4.Zero).Push(ImGuiCol.HeaderActive, Vector4.Zero))
        {
            clicked = ImGui.Selectable($"##plot-row-{key}", selected, ImGuiSelectableFlags.AllowItemOverlap, size);
        }

#if TEST_COMMANDS
        Qa.TestHook.Press($"plots.row.{HousingInfo.ShortAddress(spot.District, spot.Ward, spot.Plot)}", ref clicked, selected);
#endif
        var hovered = ImGui.IsItemHovered();
        DrawRowMenu(row);
        var draw = ImGui.GetWindowDrawList();
        if (selected || hovered)
        {
            draw.AddRectFilled(start, start + size, ImGui.GetColorU32(selected ? Theme.Surface : Theme.WithAlpha(Theme.Surface, 0.6f)));
        }

        if (ruled)
        {
            Widgets.Rule(start, size.X);
        }

        if (Lantern.Any)
        {
            Lantern.Spot(RowKey(spot), start + (new Vector2(12, 4) * scale), start + size - (new Vector2(14, 4) * scale));
        }

        var pen = new Lettering(draw, start);
        DrawRowPicture(spot.District, pen.At(shape.Left, (shape.Height - shape.Picture.Y) / 2), shape.Picture);
        var taken = shape.Lines == 2 ? DrawPlotTwoLines(row, pen, shape, hovered, now) : DrawPlotOneLine(row, pen, shape, now);
        if (noted)
        {
            using var body = plugin.Fonts.Body.Push();
            taken |= DrawWatchNoteLine(row.Watched!, pen.At(shape.Name, shape.Height - 3), pen.At(width - 24, 0).X);
        }

        DrawPlotChance(row.Offer, pen, shape);
        if (shape.Travel is { } go)
        {
            using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(4 * scale, ((26 * scale) - ImGui.GetTextLineHeight()) / 2));
            ImGui.SetCursorScreenPos(pen.At(go, shape.Height / 2) - new Vector2(ImGui.GetFrameHeight() / 2));
            DrawTravel(new TravelPlace(spot.World, spot.District, spot.Ward, spot.Plot), $"##watch-travel-{key}", TravelLook.QuietIcon, PlotTip);
            taken |= ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        }

        taken |= DrawWatchStar(spot, row.Live, pen.At(shape.Star, shape.Height / 2), Math.Min(26, shape.Height) * scale, now);
        if (hovered && !taken)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        ImGui.SetCursorScreenPos(after);
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorScreenPos(after);
        EndFocus(focused is null ? null : (start + (new Vector2(10, 5) * scale), (width - 20) * scale));
        return clicked && !taken && !editing;
    }

    // The district as a small picture of its house, or its round icon where there's only room for that: the houses are easier
    // to tell apart (Renomaly, 2026-12-25). It's day on them at night too, when they'd all be as blue at this size.
    private static void DrawRowPicture(ResidentialDistrict district, Vector2 at, Vector2 size)
    {
        if (size.X <= size.Y)
        {
            Widgets.Disc(district, at, size.Y * ImGuiHelpers.GlobalScale);
            return;
        }

        DrawHouse(new Landscape(ImGui.GetWindowDrawList(), at, size.X, size.Y) { Corner = 7, Whole = true }, district, dark: false, size.Y, whole: true);
    }

    private bool DrawPlotTwoLines(PlotLine row, Lettering pen, PlotRowShape shape, bool hovered, DateTimeOffset now)
    {
        var fonts = plugin.Fonts;
        var (count, seen, countColour, ageColour) = CountText(row);

        // The two lines stand in the middle of the row: 21 and 18.9 px high.
        var top = (shape.Height - 39.9f) / 2;
        var second = top + 21;
        var (end, secondEnd) = (shape.NameEnd, shape.NameEnd);
        if (shape.Narrow)
        {
            // Each line has the room up to what stands at its own end.
            var age = pen.Fit(fonts.Note, seen, SeenRoom);
            var (countWidth, ageWidth) = (pen.Width(fonts.Body, count), pen.Width(fonts.Note, age));
            pen.Write(fonts.Body, shape.Entries - countWidth, top, 21, countColour, count);
            pen.Write(fonts.Note, shape.Entries - ageWidth, second, 18.9f, ageColour, age);
            (end, secondEnd) = (shape.Entries - countWidth - 11, shape.Entries - ageWidth - 11);
        }
        else
        {
            pen.Write(fonts.Body, shape.Entries, top, 21, countColour, count);
            pen.Write(fonts.Note, shape.Entries, second, 18.9f, ageColour, pen.Fit(fonts.Note, seen, SeenRoom));
            if (shape.Close is { } close && AtClose(row.Offer) is { } final)
            {
                pen.Write(fonts.Note, close, 0, shape.Height, Theme.Estimate, $"{Figure(final.Likely)} at close");
            }
        }

        var taken = false;
        if (row.Watched is { Photos.Count: > 0 } pictured && !shape.Narrow)
        {
            taken |= DrawRowPhoto(pictured, pen, end, shape.Height);
            (end, secondEnd) = (end - 62, secondEnd - 62);
        }

        taken |= DrawPlotAddress(row, pen, fonts.Strong, shape.Name, top, 21, end, shape.Narrow, oneLine: false, now, out _);
        var after = DrawPlotAbout(pen, shape.Name, second, 18.9f, secondEnd, row.Size, row.Price, row.Live);
        if (row.Watched is not { } watched)
        {
            return taken;
        }

        if (plugin.Configuration.WatchedWorlds.Count > 1)
        {
            after = pen.Write(fonts.Note, after, second, 18.9f, Theme.Muted, pen.Fit(fonts.Note, $", {watched.World}", secondEnd - after));
        }

        // What the player ticked on the visit. Without a note under it, "+ Add a note" shows while the row is pointed at.
        using var note = fonts.Note.Push();
        var scale = ImGuiHelpers.GlobalScale;
        var right = pen.At(secondEnd, 0).X;
        var line = second + ((18.9f - (ImGui.GetTextLineHeight() / scale)) / 2);
        if (watched.HasMarks)
        {
            after = (DrawChecklistScore(watched, pen.At(after + 10, line), right) - pen.At(0, 0).X) / scale;
        }

        if (hovered && watched.Note.Length == 0 && watchNoteEditing != watched.Id)
        {
            taken |= DrawAddNoteLink(watched, pen.At(after + 12, line), right);
        }

        return taken;
    }

    private bool DrawPlotOneLine(PlotLine row, Lettering pen, PlotRowShape shape, DateTimeOffset now)
    {
        var fonts = plugin.Fonts;
        var tall = shape.Height;
        var counted = row.Live is { IsLottery: true } && row.Offer?.Outlook?.Count.Reported is not null;
        var (count, seen, countColour, ageColour) = CountText(row);
        if (shape.Narrow)
        {
            if (counted)
            {
                pen.Right(fonts.Body, shape.Entries, 0, tall, countColour, count.Split(' ')[0]);
            }
            else
            {
                pen.Right(fonts.Note, shape.Close ?? shape.Entries, 0, tall, countColour, count);
            }

            if (counted && shape.Close is { } end && AtClose(row.Offer) is { } likely)
            {
                pen.Right(fonts.Body, end, 0, tall, Theme.Estimate, Figure(likely.Likely));
            }

            var nameEnd = counted ? shape.NameEnd : (shape.Close ?? shape.Entries) - pen.Width(fonts.Note, count) - 10;
            var on = DrawPlotAddress(row, pen, fonts.Strong, shape.Name, 0, tall, nameEnd, shortForm: true, oneLine: true, now, out var after, brief: row.Watched is null);
            if (row.Watched is null)
            {
                DrawPlotAbout(pen, after + 8, 0, tall, nameEnd, row.Size, row.Price, buyers: null);
            }

            return on;
        }

        if (counted)
        {
            pen.Right(fonts.Note, shape.Entries, 0, tall, countColour, count.Split(' ')[0]);
            pen.Right(fonts.Note, shape.Read!.Value, 0, tall, ageColour, seen.Count > 0 ? seen[^1] : string.Empty);
        }
        else
        {
            pen.Right(fonts.Note, shape.Read!.Value, 0, tall, countColour, count);
        }

        if (shape.Close is { } close && AtClose(row.Offer) is { } final)
        {
            pen.Right(fonts.Note, close, 0, tall, Theme.Estimate, Figure(final.Likely));
        }

        if (shape.Size is { } size)
        {
            pen.Write(fonts.Note, size, 0, tall, Theme.Muted, row.Size.ToString());
        }

        if (row.Price > 0)
        {
            pen.Right(fonts.Note, shape.Price!.Value, 0, tall, Theme.Text, Gil.Short(row.Price));
        }

        if (shape.OpenTo is { } openTo && row.Live is { } live)
        {
            Buyers.Draw(pen, openTo, tall / 2, live, Theme.Muted);
        }

        return DrawPlotAddress(row, pen, fonts.NoteStrong, shape.Name, 0, tall, shape.NameEnd, shortForm: true, oneLine: true, now, out _);
    }

    /// <summary>A watched plot's first photo at the end of its name, which opens them all.</summary>
    private bool DrawRowPhoto(WatchedPlot plot, Lettering pen, float end, float tall)
    {
        ImGui.SetCursorScreenPos(pen.At(end - 52, (tall - 34) / 2));
        if (PhotoThumb($"##rowphoto-{plot.Id}", plugin.Photos.PathOf(plot.Photos[0]), new Vector2(52, 34) * ImGuiHelpers.GlobalScale))
        {
            OpenPhoto(plot, 0);
        }

        if (!ImGui.IsItemHovered())
        {
            return false;
        }

        Widgets.Tooltip(plot.Photos.Count == 1 ? "Open the photo" : $"Open {plot.Photos.Count} photos");
        return true;
    }

    /// <summary>Gets a plot's address, such as "Goblet, Ward 9, Plot 12" or "Goblet, W9 P12".</summary>
    private static string AddressOf(PlotSpot plot, bool shortForm) =>
        shortForm ? HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot) : HousingInfo.Address(plot.District, plot.Ward, plot.Plot);

    /// <summary>
    /// What a row says after its address: who enters there first, then what stands out about the plot. Without its words it's
    /// an icon that says them when it's pointed at.
    /// </summary>
    private IEnumerable<(StatusText Text, FontAwesomeIcon Icon, bool Worded)> MarksOf(PlotLine row, bool oneLine, bool brief, DateTimeOffset now)
    {
        foreach (var tie in brief ? [] : TiesOf(row.At))
        {
            yield return (tie.Text, tie.Icon, true);
        }

        // Who enters is what stands out in the list, so the rest is only an icon there.
        foreach (var tag in row.Offer is { } offer ? TagsOf(offer) : [])
        {
            if (!brief || tag.Kind == PlotTagKind.CantEnter)
            {
                yield return (tag.Text, TagIcon(tag.Kind), plotsWatching);
            }
        }

        if (brief || row.Watched is not { } watched)
        {
            yield break;
        }

        if (watched.Want == PlotWant.Backup && WatchedPlot.RatingOf(PlotWant.Backup) is { } rating)
        {
            yield return (rating, FontAwesomeIcon.LifeRing, true);
        }

        if (watched.VisitedAt is { } visited)
        {
            yield return (new(Viewing.VisitedText(visited, now), Tone.Plain), FontAwesomeIcon.ShoePrints, false);
        }

        // Rows of one line have no room for the player's note under them.
        if (oneLine && watched.Note.Length > 0)
        {
            yield return (new(watched.Note, Tone.Plain), FontAwesomeIcon.StickyNote, false);
        }
    }

    /// <summary>
    /// Writes a plot's address, then what there is to say about it as long as there's room: in words, or with an icon that says
    /// them when it's pointed at. Returns true while the pointer is on an address that copies itself.
    /// </summary>
    /// <param name="after">Where all of it ends.</param>
    /// <param name="brief">Whether only the icons of the badges follow the address, and that nobody can enter.</param>
    private bool DrawPlotAddress(PlotLine row, Lettering pen, IFontHandle font, float x, float top, float line, float end, bool shortForm, bool oneLine, DateTimeOffset now, out float after, bool brief = false)
    {
        const float Badge = 28;
        var badges = BadgesOf(row.At, row.Offer);
        List<(StatusText Text, FontAwesomeIcon Icon, bool Worded)> marks = [.. MarksOf(row, oneLine, brief, now)];

        // The address takes a shorter form when that leaves room for the first badge, but it stays whole.
        var room = end - x;
        if (badges.Count > 0 && pen.Width(font, HousingInfo.BriefAddress(row.At.District, row.At.Ward, row.At.Plot)) <= room - Badge)
        {
            room -= Badge;
        }

        var address = pen.FitAddress(font, row.At.District, row.At.Ward, row.At.Plot, room, shortForm);
        after = pen.Write(font, x, top, line, Theme.Text, address);
        var addressEnd = after;

        // The player's own marks come first, as badges: in words as long as the rest has room for its icons.
        for (var i = 0; i < badges.Count; i++)
        {
            var rest = ((badges.Count - 1 - i) * Badge) + (marks.Count * 23f);
            var worded = !brief && PlotBadgeWidth(pen, badges[i], true) + 9 + rest <= end - after;
            if (!worded && after + Badge > end)
            {
                break;
            }

            after = DrawPlotBadge(pen, after + 9, top + (line / 2), badges[i], worded, 19);
        }

        foreach (var (text, icon, worded) in marks)
        {
            after += 9;
            var from = after;
            var ink = Theme.Quiet(text.Tone);
            var written = worded && after + pen.Width(plugin.Fonts.Note, text.Words) <= end;
            if (written)
            {
                after = pen.Write(plugin.Fonts.Note, after, top, line, ink, text.Words);
            }
            else if (after + 14 <= end)
            {
                pen.Icon(icon, after + 6, top + (line / 2), 12, ink);
                after += 13;
            }
            else
            {
                break;
            }

            if (OnRow(pen.At(from - 2, top), pen.At(after + 2, top + line)))
            {
                AboutTip(text, written);
            }
        }

        // Beside its details a click anywhere on the row opens it there, where the address copies itself.
        if (CurrentPlotsView == PlotsView.Split || !OnRow(pen.At(x, top), pen.At(addressEnd, top + line)))
        {
            return false;
        }

        // Only the address copies itself (Renomaly, 2026-12-11): the rest of the row opens the plot.
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        CopyTip(row.At.District, row.At.Ward, row.At.Plot, address);
        if (RowClick())
        {
            CopyAddress(row.At.District, row.At.Ward, row.At.Plot);
        }

        return true;
    }

    // The row takes the pointer, so what's on it is found by its place.
    private static bool OnRow(Vector2 min, Vector2 max) => ImGui.IsMouseHoveringRect(min, max) && ImGui.IsWindowHovered() && CaretakerLight.TipIsAbout(min, max);

    // The row with a button that's held down.
    private Guid heldRow;

    /// <summary>
    /// Gets whether the last item, a row, is pointed at. ImGui says that the pointer has left a row while a button on it is
    /// held down, so a button that only shows on the row that's pointed at would be gone before it's let go.
    /// </summary>
    private bool RowPointedAt(Guid row) => ImGui.IsItemHovered() || heldRow == row;

    /// <summary>Keeps in mind whether the last item, a button that only shows on the row that's pointed at, is held down.</summary>
    private void HoldRow(Guid row)
    {
        if (ImGui.IsItemActive())
        {
            heldRow = row;
        }
        else if (heldRow == row)
        {
            heldRow = Guid.Empty;
        }
    }

    /// <summary>
    /// Writes "Medium, 16M", and who can buy it when that fits too, or only "Medium" or "M" where there's little room. Returns
    /// where it ends.
    /// </summary>
    /// <param name="pen">What to write with.</param>
    /// <param name="x">Where it starts.</param>
    /// <param name="top">The line's top.</param>
    /// <param name="line">The line's height.</param>
    /// <param name="end">Where the room ends.</param>
    /// <param name="size">The plot's size.</param>
    /// <param name="price">Its price, or 0 when it isn't known.</param>
    /// <param name="buyers">The plot, to say who can buy it, or null.</param>
    private float DrawPlotAbout(Lettering pen, float x, float top, float line, float end, PlotSize size, long price, LivePlot? buyers)
    {
        var note = plugin.Fonts.Note;
        var words = $"{size}, {Gil.Short(price)}";
        if (price <= 0 || x + pen.Width(note, words) > end)
        {
            words = size.ToString();
            words = x + pen.Width(note, words) <= end ? words : words[..1];
            return x + pen.Width(note, words) <= end ? pen.Write(note, x, top, line, Theme.Muted, words) : x;
        }

        var after = pen.Write(note, x, top, line, Theme.Muted, words);
        if (buyers is null)
        {
            return after;
        }

        // One person, two for a Free Company, as on the cards.
        return after + 11 + 38 <= end ? Buyers.Draw(pen, after + 11, top + (line / 2), buyers, Theme.Muted) : after;
    }

    /// <summary>
    /// Gets the words for a plot's entries, or its status where it has none, and under them when somebody last saw it, in fewer
    /// and fewer words, with their colours.
    /// </summary>
    private (string Count, IReadOnlyList<string> Seen, Vector4 CountInk, Vector4 SeenInk) CountText(PlotLine row) =>
        CountText(row.Live, row.Watched, row.Live is { } plot ? row.Offer?.Status ?? plugin.Store.Status(plot, DateTimeOffset.UtcNow) : null, row.Offer?.Outlook);

    private (string Count, IReadOnlyList<string> Seen, Vector4 CountInk, Vector4 SeenInk) CountText(LivePlot? live, WatchedPlot? watched, PlotStatus? status, PlotOutlook? outlook)
    {
        if (live is not { } plot)
        {
            var sold = watched is not null && watched.LastSeenAt != default && plugin.Store.LiveWorld(watched.World)?.FetchedAt > watched.LastSeenAt;
            return ("Not for sale", [sold ? "may have sold" : "right now"], Theme.Muted, Theme.Muted);
        }

        if (outlook is { Count.Reported: { } entries })
        {
            return (PlotCard.EntriesOf(entries), outlook.CountAge is { } seen ? OddsFormat.Observed(seen) : [], Theme.Text, Doubt());
        }

        // Not seen in this lottery, or without one: the words its card and details use.
        if (status is { InCurrentLottery: false })
        {
            var age = DateTimeOffset.UtcNow - status.ObservedAt;
            return (status.Text.Brief, age is { } known ? OddsFormat.Observed(known) : [], Theme.Of(status.Tone), Doubt());
        }

        return ("No count yet", [], Theme.Muted, Theme.Muted);

        // How long ago that was is only a fact, until it can lead the player astray.
        Vector4 Doubt() => Theme.Quiet(status is null ? Tone.Plain : PlotReading.Of(plot, status, outlook).Doubt?.Tone ?? Tone.Plain);
    }

    /// <summary>Writes the chance, the row's largest number, with a wave before it when it's only a rough one.</summary>
    private void DrawPlotChance(Opportunity? o, Lettering pen, PlotRowShape shape)
    {
        var fonts = plugin.Fonts;
        var font = shape.Lines == 2 ? fonts.Heading : shape.Narrow ? fonts.Stat : fonts.NoteStrong;
        var outlook = o?.Outlook;
        var open = outlook is { Count.EntriesOpen: true };
        var chance = o is not { Plot.IsLottery: true } ? null : ExpectedChance(o) ?? outlook?.CurrentChance;
        var text = chance is { } c ? OddsFormat.Percent(c) : string.Empty;
        var left = pen.Right(font, shape.Chance, 0, shape.Height, chance is null ? Theme.Muted : Theme.Text, text);
        if (chance is null)
        {
            return;
        }

        var rough = IsRough(o);
        if (rough)
        {
            using var pushed = font.Push();
            var line = ImGui.GetTextLineHeight();
            Widgets.DrawTilde(pen.At(left, shape.Height / 2) - new Vector2(Widgets.TildeWidth(), line / 2), Theme.Muted);
        }

        if (!OnRow(pen.At(left - 12, 0), pen.At(shape.Chance, shape.Height)))
        {
            return;
        }

        List<string> about = [];
        if (open && outlook!.ProjectedChanceLow is { } low && outlook.ProjectedChanceHigh is { } high)
        {
            about.Add($"Likely {OddsFormat.Between(low, high)}");
        }

        if (AtClose(o) is { } final)
        {
            about.Add(final.Low == final.High ? $"{final.Likely} entries expected at close" : $"{final.Low} to {final.High} entries expected at close");
        }

        if (rough)
        {
            about.Add("A rough estimate, little data so far");
        }

        if (about.Count > 0)
        {
            Widgets.Tooltip(string.Join("\n", about));
        }
    }

    /// <summary>Draws the star that adds a plot to the watchlist or takes it off. Returns true while the pointer is on it.</summary>
    /// <param name="spot">The plot.</param>
    /// <param name="live">The plot while it's for sale.</param>
    /// <param name="middle">The star's middle on the screen.</param>
    /// <param name="side">How large its area is, in pixels.</param>
    /// <param name="now">The time.</param>
    private bool DrawWatchStar(PlotSpot spot, LivePlot? live, Vector2 middle, float side, DateTimeOffset now)
    {
        var watched = WatchedAt(spot);
        ImGui.SetCursorScreenPos(middle - new Vector2(side / 2));
        var clicked = ImGui.InvisibleButton($"##star-{spot.Key}", new Vector2(side));
        var hovered = ImGui.IsItemHovered();
        var colour = watched is not null || hovered ? Theme.Text : Theme.Border;
        Widgets.DrawIcon(FontAwesomeIcon.Star, middle, 14 * ImGuiHelpers.GlobalScale, ImGui.GetColorU32(colour));
        Widgets.Outline(middle - new Vector2(side / 2), middle + new Vector2(side / 2), side / 2);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
        }

        if (clicked)
        {
            ToggleWatched(spot, live, now);
        }

        return hovered;
    }

    private WatchedPlot? WatchedAt(PlotSpot spot) => plugin.Store.Watchlist.All.FirstOrDefault(w => spot.Is(PlotSpot.Of(w)));

    private void ToggleWatched(LivePlot live, DateTimeOffset now) => ToggleWatched(PlotSpot.Of(live), live, now);

    private void ToggleWatched(PlotSpot spot, LivePlot? live, DateTimeOffset now)
    {
        if (WatchedAt(spot) is { } watched)
        {
            plugin.Store.Watchlist.Remove(watched.Id);
            plugin.Photos.Sweep();
        }
        else if (live is not null)
        {
            plugin.Store.Watchlist.Add(live.World, ToPlacard(live), now);
        }

        plugin.Store.Save();
    }
}
