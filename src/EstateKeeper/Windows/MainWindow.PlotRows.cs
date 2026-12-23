using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Windows;

/// <summary>
/// The plot list's rows (Renomaly approved the Daylight mock-ups, 2026-12-23): where a plot is, with what it costs and who
/// can buy it, its entries and how old that count is, what they may end at, the chance, and a star to watch it. Two lines
/// each, or one line under column headings when the player wants more rows than pictures.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>
    /// Where a row's parts go, at 100% UI scale and counted from the row's left. Amounts stand against their right edge,
    /// words start at their left one. A part without a place isn't shown.
    /// </summary>
    private readonly record struct PlotRowShape(
        bool Narrow, int Lines, float Height, float Inset, float Disc, float Name, float NameEnd, float? Size, float? Price, float? OpenTo, float Entries, float? Read, float? Close, float Chance, float Star)
    {
        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        /// <param name="width">The row's width.</param>
        /// <param name="closes">Whether any row says what its entries may end at.</param>
        /// <param name="rough">Whether any row's chance is a rough one, which stands behind a wave.</param>
        public static PlotRowShape For(float width, bool closes, bool rough)
        {
            // The smallest window needs its room for the longest addresses, such as "Lavender Beds, W14 P33".
            var (inset, side) = width < 440 ? (4f, 30f) : (8f, 36f);
            var narrow = width < 640;
            var minimal = Theme.Display == DisplayOption.Minimal;
            var room = rough ? 70 : 54;
            if (narrow ? !minimal : Theme.Display == DisplayOption.Immersive)
            {
                var gap = narrow ? width < 440 ? 9 : 11 : 14;
                var chance = width - inset - 15 - gap;
                float? close = closes && !narrow ? chance - Math.Max(room, 62) - gap - 92 : null;
                var entries = narrow ? chance - room - gap : (close ?? chance - Math.Max(room, 62)) - gap - 88;
                return new PlotRowShape(narrow, 2, narrow && Theme.Display == DisplayOption.Immersive ? 54 : 48, inset, side, inset + side + gap, entries - gap, null, null, null, entries, null, close, chance, width - inset - 7);
            }

            if (narrow)
            {
                var chance = width - inset - 24;
                float? close = closes ? chance - (rough ? 66 : 54) : null;
                var entries = (close ?? chance - (rough ? 20 : 12)) - 42;
                return new PlotRowShape(true, 1, 34, inset, 24, inset + 33, entries - 38, null, null, null, entries, null, close, chance, width - inset - 7);
            }

            // One line. The buyers give way first, then the size, then the expected end: an address needs this much.
            const float Address = 170;
            var disc = minimal ? 20 : 26;
            var name = inset + disc + 12;
            var right = width - inset - 26;
            foreach (var (openTo, size, close) in new[] { (true, true, closes), (false, true, closes), (false, false, closes), (false, false, false) })
            {
                var closeAt = right - 62;
                var read = close ? closeAt - 68 : closeAt;
                var entries = read - 74;
                var openAt = entries - 62 - 58;
                var price = openTo ? openAt - 12 : entries - 62;
                var sizeAt = price - 70 - 54;
                var end = (size ? sizeAt : price - 58) - 12;
                if (end - name >= Address || !(openTo || size || close))
                {
                    return new PlotRowShape(false, 1, minimal ? 28 : 36, inset, disc, name, end, size ? sizeAt : null, price, openTo ? openAt : null, entries, read, close ? closeAt : null, right, width - inset - 7);
                }
            }

            throw new System.Diagnostics.UnreachableException();
        }
    }

    /// <summary>The plots as a list. A click on a row opens its details.</summary>
    private void DrawPlotList(List<Opportunity> shown, PlotSort sort, DateTimeOffset now)
    {
        var shape = ShapeFor(shown);
        DrawPlotHeadings(shape, sort);
        for (var i = 0; i < shown.Count; i++)
        {
            var o = shown[i];
            if (DrawPlotRow(o, shape, i > 0, o.Outlook is not null && Details.Shows(o.Plot), copies: true, now))
            {
                Details.Toggle(o.Plot);
            }
            else if (pendingDetails is not null && string.Equals(pendingDetails, PlotKey(o.Plot), StringComparison.OrdinalIgnoreCase))
            {
                pendingDetails = null;
                Details.Open(o.Plot);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    private static PlotRowShape ShapeFor(List<Opportunity> shown) =>
        PlotRowShape.For(ImGui.GetContentRegionAvail().X / ImGuiHelpers.GlobalScale, shown.Any(o => AtClose(o) is not null), shown.Any(IsRough));

    // Whether a plot's chance is only a rough one, with little data behind it so far.
    private static bool IsRough(Opportunity o) => o.Outlook is { Count.EntriesOpen: true, Confidence.Level: ConfidenceLevel.Low or ConfidenceLevel.InsufficientData };

    // What a plot's entries may end at, while they're still coming in.
    private static ProjectedEntries? AtClose(Opportunity o) => o.Outlook is { Count.EntriesOpen: true } outlook ? outlook.Projected : null;

    /// <summary>The column headings over one-line rows. A click on one sorts by it; the sorted one is yellow.</summary>
    private void DrawPlotHeadings(PlotRowShape shape, PlotSort sort)
    {
        if (shape.Lines > 1)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var tall = shape.Narrow ? 22f : 26f;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + new Vector2(ImGui.GetContentRegionAvail().X, tall * scale), ImGui.GetColorU32(Theme.Surface), 8 * scale);
        var pen = new Lettering(draw, start);
        var font = plugin.Fonts.Note;

        void Heading(string text, float at, bool right, PlotSort? by, params PlotSort[] also)
        {
            var sorted = by == sort || also.Contains(sort);
            var width = pen.Width(font, text);
            var left = right ? at - width : at;
            ImGui.SetCursorScreenPos(pen.At(left - 3, 0));
            var clicked = ImGui.InvisibleButton($"##plots-by-{text}", new Vector2(width + 6, tall) * scale);
            var hovered = by is not null && ImGui.IsItemHovered();
            var colour = sorted ? Theme.Accent : hovered ? Theme.Text : Theme.Muted;
            pen.Write(font, left, 0, tall, colour, text);
            if (sorted)
            {
                // Amounts have free room at their left; after the chance comes the star's column, which has no heading.
                pen.Icon(FontAwesomeIcon.CaretDown, right && at != shape.Chance ? left - 8 : left + width + 8, tall / 2, 11, colour);
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Sort by " + Opportunities.SortName(by!.Value).ToLowerInvariant());
            }

            if (clicked && by is { } next && !sorted)
            {
                plugin.Store.Data.PlotFilter.Sort = next;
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
            Heading("Price", price, true, PlotSort.Cheapest);
        }

        if (shape.OpenTo is { } openTo)
        {
            Heading("Open to", openTo, false, null);
        }

        Heading(shape.Narrow ? "Now" : "Entries", shape.Entries, true, PlotSort.LowestCurrent);
        if (shape.Read is { } read)
        {
            Heading("Read", read, true, null);
        }

        if (shape.Close is { } close)
        {
            Heading(shape.Narrow ? "Close" : "At close", close, true, null);
        }

        Heading("Chance", shape.Chance, true, PlotSort.BestOdds, PlotSort.BestOddsInBudget);
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(ImGui.GetContentRegionAvail().X, tall * scale));
        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * scale));
    }

    /// <summary>Draws one plot's row at the cursor. Returns true when it was clicked, other than on its address or its star.</summary>
    /// <param name="o">The plot.</param>
    /// <param name="shape">Where its parts go.</param>
    /// <param name="ruled">Whether a thin line goes above it.</param>
    /// <param name="selected">Whether it's the one that is open.</param>
    /// <param name="copies">Whether a click on the address copies it.</param>
    /// <param name="now">The time.</param>
    private bool DrawPlotRow(Opportunity o, PlotRowShape shape, bool ruled, bool selected, bool copies, DateTimeOffset now)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, shape.Height * scale);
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
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 0)))
        {
            clicked = ImGui.Selectable($"##plot-row-{key}", selected, ImGuiSelectableFlags.AllowItemOverlap, size);
        }

        var hovered = ImGui.IsItemHovered();
        PlotMenu($"plot-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        var draw = ImGui.GetWindowDrawList();
        if (selected || hovered)
        {
            draw.AddRectFilled(start, start + size, ImGui.GetColorU32(selected ? Theme.Surface : Theme.WithAlpha(Theme.Surface, 0.6f)), 10 * scale);
        }
        else if (ruled)
        {
            Widgets.Rule(start, size.X);
        }

        // A plot none of the player's characters can buy is dimmed.
        using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.55f, o.Eligibility.Status == EligibilityStatus.Ineligible);
        var pen = new Lettering(draw, start);
        Widgets.Disc(plot.District, pen.At(shape.Inset, (shape.Height - shape.Disc) / 2), shape.Disc * scale);
        var onAddress = shape.Lines == 2 ? DrawPlotTwoLines(o, pen, shape, copies) : DrawPlotOneLine(o, pen, shape, copies);
        DrawPlotChance(o, pen, shape);
        var onStar = DrawWatchStar(plot, pen.At(shape.Star, shape.Height / 2), Math.Min(26, shape.Height) * scale, now);
        if (hovered && !onStar)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        ImGui.SetCursorScreenPos(after);
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorScreenPos(after);
        EndFocus(focused);
        return clicked && !onAddress && !onStar;
    }

    private bool DrawPlotTwoLines(Opportunity o, Lettering pen, PlotRowShape shape, bool copies)
    {
        var fonts = plugin.Fonts;
        var plot = o.Plot;
        var (count, age, countColour, ageColour) = CountText(o);

        // The two lines stand in the middle of the row: 21 and 18.9 px high.
        var top = (shape.Height - 39.9f) / 2;
        var end = shape.NameEnd;
        if (shape.Narrow)
        {
            var (countWidth, ageWidth) = (pen.Width(fonts.Body, count), pen.Width(fonts.Note, age));
            pen.Write(fonts.Body, shape.Entries - countWidth, top, 21, countColour, count);
            pen.Write(fonts.Note, shape.Entries - ageWidth, top + 21, 18.9f, ageColour, age);
            end = shape.Entries - Math.Max(countWidth, ageWidth) - 11;
        }
        else
        {
            pen.Write(fonts.Body, shape.Entries, top, 21, countColour, count);
            pen.Write(fonts.Note, shape.Entries, top + 21, 18.9f, ageColour, age);
            if (shape.Close is { } close && AtClose(o) is { } final)
            {
                pen.Write(fonts.Note, close, 0, shape.Height, Theme.Prediction, $"{final.Likely.ToString("N0", CultureInfo.InvariantCulture)} at close");
            }
        }

        var hovered = DrawPlotAddress(o, pen, fonts.Strong, shape.Name, top, 21, end, shape.Narrow, copies);
        DrawPlotAbout(pen, shape.Name, top + 21, 18.9f, end, plot.Size, plot.Price, plot);
        return hovered;
    }

    private bool DrawPlotOneLine(Opportunity o, Lettering pen, PlotRowShape shape, bool copies)
    {
        var fonts = plugin.Fonts;
        var plot = o.Plot;
        var tall = shape.Height;
        var counted = plot.IsLottery && o.Outlook?.Count.Reported is not null;
        var (count, age, countColour, ageColour) = CountText(o);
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

            if (counted && shape.Close is { } end && AtClose(o) is { } likely)
            {
                pen.Right(fonts.Body, end, 0, tall, Theme.Prediction, likely.Likely.ToString("N0", CultureInfo.InvariantCulture));
            }

            var nameEnd = counted ? shape.NameEnd : (shape.Close ?? shape.Entries) - pen.Width(fonts.Note, count) - 10;
            var on = DrawPlotAddress(o, pen, fonts.Strong, shape.Name, 0, tall, nameEnd, shortForm: true, copies, tag: false);
            var after = shape.Name + pen.Width(fonts.Strong, AddressOf(plot, shortForm: true)) + 8;
            DrawPlotAbout(pen, after, 0, tall, nameEnd, plot.Size, plot.Price, buyers: null);
            return on;
        }

        if (counted)
        {
            pen.Right(fonts.Note, shape.Entries, 0, tall, countColour, count.Split(' ')[0]);
            pen.Right(fonts.Note, shape.Read!.Value, 0, tall, ageColour, age);
        }
        else
        {
            pen.Right(fonts.Note, shape.Read!.Value, 0, tall, countColour, count);
        }

        if (shape.Close is { } close && AtClose(o) is { } final)
        {
            pen.Right(fonts.Note, close, 0, tall, Theme.Prediction, final.Likely.ToString("N0", CultureInfo.InvariantCulture));
        }

        if (shape.Size is { } size)
        {
            pen.Write(fonts.Note, size, 0, tall, Theme.Muted, plot.Size.ToString());
        }

        pen.Right(fonts.Note, shape.Price!.Value, 0, tall, Theme.Text, Gil.Short(plot.Price) + Lettering.Coin);
        if (shape.OpenTo is { } openTo)
        {
            pen.Write(fonts.Note, openTo, 0, tall, Theme.Muted, OpenToText(plot, "FC"));
        }

        return DrawPlotAddress(o, pen, fonts.NoteStrong, shape.Name, 0, tall, shape.NameEnd, shortForm: true, copies);
    }

    /// <summary>Gets a plot's address, such as "Goblet, Ward 9, Plot 12" or "Goblet, W9 P12". The district is left out when the whole list is in one.</summary>
    private string AddressOf(LivePlot plot, bool shortForm) =>
        listDistrict is not null ? $"Ward {plot.Ward}, Plot {plot.Plot}"
        : shortForm ? HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot)
        : HousingInfo.Address(plot.District, plot.Ward, plot.Plot);

    private static string OpenToText(LivePlot plot, string company) => (plot.AllowsPersonal, plot.AllowsFreeCompany) switch
    {
        (true, false) => "Personal",
        (false, true) => company,
        _ => "Anyone",
    };

    /// <summary>
    /// Writes a plot's address, then its one tag when there's room for it. Returns true while the pointer is on an address
    /// that copies itself.
    /// </summary>
    private bool DrawPlotAddress(Opportunity o, Lettering pen, IFontHandle font, float x, float top, float line, float end, bool shortForm, bool copies, bool tag = true)
    {
        var plot = o.Plot;
        var address = pen.Fit(font, AddressOf(plot, shortForm), end - x);
        var after = pen.Write(font, x, top, line, Theme.Text, address) + 9;
        if (tag && TagOf(o) is { } found)
        {
            var colour = TagColour(found);
            if (after + pen.Width(plugin.Fonts.Note, found.Text) <= end)
            {
                pen.Write(plugin.Fonts.Note, after, top, line, colour, found.Text);
            }
            else if (after + 14 <= end)
            {
                // Its icon alone, which says the words when the pointer is on it.
                pen.Icon(TagIcon(found.Kind), after + 6, top + (line / 2), 12, colour);
                if (OnRow(pen.At(after - 2, top), pen.At(after + 14, top + line)))
                {
                    Widgets.Tooltip($"{found.Text}\n{found.Description}");
                }
            }
        }

        if (!copies || !OnRow(pen.At(x, top), pen.At(after - 9, top + line)))
        {
            return false;
        }

        // Only the address copies itself (Renomaly, 2026-12-11): the rest of the row opens the plot.
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        Widgets.Tooltip("Click to copy the address.");
        if (RowClick())
        {
            CopyAddress(plot.District, plot.Ward, plot.Plot);
        }

        return true;
    }

    // The row takes the pointer, so what's on it is found by its place.
    private static bool OnRow(Vector2 min, Vector2 max) => ImGui.IsMouseHoveringRect(min, max) && ImGui.IsWindowHovered();

    /// <summary>Writes "Medium, 16M" with a coin, and who can buy it when that fits too. Returns where it ends.</summary>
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
        var words = $"{size}, {Gil.Short(price)}{Lettering.Coin}";
        if (price <= 0 || x + pen.Width(note, words) > end)
        {
            return x + pen.Width(note, size.ToString()) <= end ? pen.Write(note, x, top, line, Theme.Muted, size.ToString()) : x;
        }

        var after = pen.Write(note, x, top, line, Theme.Muted, words);
        if (buyers is null)
        {
            return after;
        }

        var who = new[] { "Free Company", "FC" }.Select(c => ", " + OpenToText(buyers, c)).FirstOrDefault(w => after + pen.Width(note, w) <= end);
        return who is null ? after : pen.Write(note, after, top, line, Theme.Muted, who);
    }

    /// <summary>Gets the words for a plot's entries and for how old they are, with their colours.</summary>
    private (string Count, string Age, Vector4 CountColour, Vector4 AgeColour) CountText(Opportunity o)
    {
        var plot = o.Plot;
        if (!plot.IsLottery)
        {
            return ("First come", "no lottery", Theme.Text, Theme.Muted);
        }

        if (o.Outlook is { Count.Reported: { } n } outlook)
        {
            var colour = outlook.CountAge is not { } old ? Theme.Muted
                : old > TimeSpan.FromDays(1) ? Theme.Bad
                : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted;
            return ($"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? "entry" : "entries")}", outlook.CountAge is { } age ? ShortAge(age) : string.Empty, Theme.Text, colour);
        }

        // Not seen in this lottery: the words its card and details use, and when PaissaDB last saw it.
        if (plugin.Store.Status(plot, DateTimeOffset.UtcNow) is { InCurrentLottery: false } status)
        {
            return (status.ShortLabel, LastSeenAge(plot) ?? string.Empty, status.Status == PlotAvailabilityStatus.AwaitingConfirmation ? Theme.Caution : Theme.Muted, Theme.Caution);
        }

        return ("No count yet", "not scanned", Theme.Muted, Theme.Muted);
    }

    /// <summary>Writes the chance, the row's largest number, with a wave before it when it's only a rough one.</summary>
    private void DrawPlotChance(Opportunity o, Lettering pen, PlotRowShape shape)
    {
        var fonts = plugin.Fonts;
        var font = shape.Lines == 2 ? fonts.Heading : shape.Narrow ? fonts.Stat : fonts.NoteStrong;
        var outlook = o.Outlook;
        var open = outlook is { Count.EntriesOpen: true };
        var chance = !o.Plot.IsLottery ? null : (open ? outlook!.ProjectedChance : null) ?? outlook?.CurrentChance;
        var text = chance is { } c ? OddsFormat.Percent(c) : "–";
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
            about.Add($"Likely {OddsFormat.Percent(low).TrimEnd('%')} to {OddsFormat.Percent(high)}");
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
    /// <param name="plot">The plot.</param>
    /// <param name="middle">The star's middle on the screen.</param>
    /// <param name="side">How large its area is, in pixels.</param>
    /// <param name="now">The time.</param>
    private bool DrawWatchStar(LivePlot plot, Vector2 middle, float side, DateTimeOffset now)
    {
        var watched = plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot));
        ImGui.SetCursorScreenPos(middle - new Vector2(side / 2));
        var clicked = ImGui.InvisibleButton($"##star-{PlotKey(plot)}", new Vector2(side));
        var hovered = ImGui.IsItemHovered();
        var colour = watched is not null ? Theme.Accent : hovered ? Theme.Text : Theme.Border;
        Widgets.DrawIcon(FontAwesomeIcon.Star, middle, 14 * ImGuiHelpers.GlobalScale, ImGui.GetColorU32(colour));
        Widgets.Outline(middle - new Vector2(side / 2), middle + new Vector2(side / 2), side / 2);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
        }

        if (clicked)
        {
            ToggleWatched(plot, now);
        }

        return hovered;
    }

    private void ToggleWatched(LivePlot plot, DateTimeOffset now)
    {
        if (plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot)) is { } watched)
        {
            plugin.Store.Watchlist.Remove(watched.Id);
        }
        else
        {
            plugin.Store.Watchlist.Add(plot.World, ToPlacard(plot), now);
        }

        plugin.Store.Save();
    }
}
