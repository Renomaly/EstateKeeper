using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Travel;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The Watchlist page of the Plots tab: compact cards, one per watched plot, sortable, and never affected by the
/// Browse filters. Plots that aren't open right now stay on it.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] WatchlistSortNames = ["Your rating", "Winning chance", "Price", "Competition"];

    // The "Add a plot" form, for watching a plot that isn't open right now.
    private int addWorld;
    private int addDistrict;
    private int addWard = 1;
    private int addPlot = 1;
    private int addSize;

    private void DrawWatchlist(DateTimeOffset now)
    {
        var config = plugin.Configuration;
        var plots = plugin.Store.Watchlist.All;
        var scale = ImGuiHelpers.GlobalScale;

        // The page's tab already says "Watchlist (N)", so the header only holds sort and Add, with a short note. In a small
        // window the note goes first, then the sort and Add move to a line of their own.
        const string AddLabel = "Add a plot";
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var about = plots.Count == 1 ? "1 plot you're keeping an eye on" : $"{plots.Count} plots you're keeping an eye on";
        var chips = plots.Count == 0 ? 0 : WatchVisitedNames.Sum(n => Widgets.ChipWidth(n, tick: false) + (6 * scale));
        var room = ImGui.GetContentRegionAvail().X;
        var sortWidth = WatchlistSortNames.Max(n => ImGui.CalcTextSize("Sort: " + n).X) + Widgets.ComboRoom();
        var controls = sortWidth + spacing + Widgets.IconTextButtonWidth(FontAwesomeIcon.Plus, AddLabel);
        var aboutWidth = ImGui.CalcTextSize(about).X + (12 * scale);
        var says = plots.Count == 0 || aboutWidth + chips <= room;
        if (says)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, about);
        }

        if (plots.Count > 0)
        {
            var middle = says ? (ImGui.GetFrameHeight() - Widgets.ChipHeight) / 2 : 0;
            for (var i = 0; i < WatchVisitedNames.Length; i++)
            {
                if (i > 0 || says)
                {
                    ImGui.SameLine(0, (i == 0 ? 12 : 6) * scale);
                }

                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + middle);
                if (Widgets.Chip($"{WatchVisitedNames[i]}##watch-visited-{i}", watchVisitedFilter == i, tick: false))
                {
                    watchVisitedFilter = i;
                }
            }
        }

        if ((says ? aboutWidth : 0) + chips + spacing + controls <= room)
        {
            Widgets.SameLineRight(controls);
        }

        var sort = (int)config.WatchlistSort;
        ImGui.SetNextItemWidth(sortWidth);
        if (Choice("##watch-sort", ref sort, WatchlistSortNames.Select(n => "Sort: " + n).ToArray()))
        {
            config.WatchlistSort = (WatchlistSort)sort;
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Sort the Watchlist.");
        }

        ImGui.SameLine();
        if (Widgets.PrimaryButton(AddLabel, icon: FontAwesomeIcon.Plus))
        {
            ImGui.OpenPopup("##watch-add");
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Watch a plot by its address, even if it isn't for sale right now.");
        }

        DrawAddWatchPopup(now);

        ImGuiHelpers.ScaledDummy(2f);
        if (plots.Count == 0)
        {
            Widgets.Hint(plugin.Configuration.AskToWatchPlacards
                ? "Open a For Sale placard in game, star a plot in Browse, or use Add a plot to watch one."
                : "Star a plot in Browse, or use Add a plot to watch one. (Asking at placards is off in settings.)");
            return;
        }

        // One card of rows (Renomaly's approved concept, 2026-12-11), like the Split list.
        WatchedPlot? remove = null;
        var sorted = SortWatchlist(plots, config.WatchlistSort, now)
            .Where(p => watchVisitedFilter switch { 1 => p.VisitedAt is not null, 2 => p.VisitedAt is null, _ => true })
            .ToList();
        var line = ImGui.GetTextLineHeightWithSpacing();
        var anyRough = false;
        var keyTags = sorted.Select(p => plugin.Store.FindLive(p.World, p.District, p.Ward, p.Plot) is null ? null
                : OpportunitiesOf(p.World, now).FirstOrDefault(o => o.Plot.IsAt(p.World, p.District, p.Ward, p.Plot)))
            .OfType<Opportunity>()
            .Select(TagOf)
            .OfType<PlotTag>()
            .ToList();
        var keyExtra = sorted.Any(p => p.VisitedAt is not null)
            ? new[] { (FontAwesomeIcon.ShoePrints, Theme.Good, "Visited", "You've been to this plot. Hover the footprints on a row for when.") }
            : [];
        DrawTagLegend(keyTags, "Key", keyExtra);
        AutoCard("##watch-rows", Theme.Surface, () =>
        {
            var layout = WatchColumns.For(ImGui.GetContentRegionAvail().X, scale);
            var start = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new Vector2(start.X + layout.TextX, start.Y));
            ImGui.TextColored(Theme.Muted, "Plot");
            ImGui.SetCursorScreenPos(new Vector2(start.X + layout.EntriesX, start.Y));
            ImGui.TextColored(Theme.Muted, "Entries");
            if (layout.ShowClose)
            {
                ImGui.SetCursorScreenPos(new Vector2(start.X + layout.CloseX, start.Y));
                ImGui.TextColored(Theme.Muted, "At close");
            }

            ImGui.SetCursorScreenPos(new Vector2(start.X + layout.ChanceRight - ImGui.CalcTextSize("Chance").X, start.Y));
            ImGui.TextColored(Theme.Muted, "Chance");
            if (!layout.Stacked)
            {
                ImGui.SetCursorScreenPos(new Vector2(start.X + layout.RatingX + ((layout.RatingWidth - ImGui.CalcTextSize("Your rating").X) / 2), start.Y));
                ImGui.TextColored(Theme.Muted, "Your rating");
            }

            ImGuiHelpers.ScaledDummy(2f);
            DetailRule();

            if (sorted.Count == 0)
            {
                ImGuiHelpers.ScaledDummy(4f);
                ImGui.TextColored(Theme.Muted, watchVisitedFilter == 1
                    ? "You haven't visited any watched plots yet. Visits are recorded when you open a plot's placard in person."
                    : "You've visited every plot on your watchlist.");
                ImGuiHelpers.ScaledDummy(4f);
            }

            foreach (var plot in sorted)
            {
                var focused = BeginFocus(NavTarget.PlotKey(plot.World, plot.District, plot.Ward, plot.Plot));
                var (unwatch, rough) = DrawWatchRow(plot, now, layout);
                anyRough |= rough;
                if (unwatch)
                {
                    remove = plot;
                }

                EndFocus(focused);
            }

            DetailRule();
            const string Assume = "Chances assume one entry until you enter";
            const string Rough = "rough estimate, click a row for details";
            ImGui.TextColored(Theme.Muted, anyRough ? Assume : Assume + ", click a row for details");
            if (anyRough)
            {
                if (ImGui.CalcTextSize(Assume + Rough).X + (40 * scale) <= ImGui.GetContentRegionAvail().X)
                {
                    ImGui.SameLine(0, 14 * scale);
                }

                Widgets.Tilde(Theme.Muted);
                ImGui.SameLine(0, 2 * scale);
                ImGui.TextColored(Theme.Muted, Rough);
            }
        }, estimate: Widgets.CardHeightFor(line * (4 + sorted.Sum(p => 2.4f + (p.Note.Length > 0 ? 1.1f : 0)))));

        if (remove is not null)
        {
            plugin.Store.Watchlist.Remove(remove.Id);
            plugin.Store.Save();
            plugin.Photos.Sweep();
        }
    }

    /// <summary>
    /// Where each Watchlist column sits, from the row's left edge. In a small window the rating, Travel, the star and •••
    /// go under the plot instead of beside it.
    /// </summary>
    private sealed record WatchColumns(float TextX, float EntriesX, float CloseX, float ChanceRight, float RatingX, float RatingWidth, float MenuX, bool ShowClose, float TravelX, float StarX, bool Stacked = false, bool ShowLikely = true)
    {
        // Narrow windows (Renomaly, 2026-12-12): columns first shrink to fixed widths, then "At close" drops out, so the
        // plot column keeps room; anything still too long is clipped at the Entries column.
        public static WatchColumns For(float width, float scale)
        {
            var menu = ImGui.GetFrameHeight();
            var rating = new[] { PlotWant.Favourite, PlotWant.Normal, PlotWant.Backup }.Max(w => ImGui.CalcTextSize(WatchedPlot.NameOf(w)).X) + Widgets.ComboRoom();
            var gap = 12 * scale;
            var menuX = width - menu;
            // Travel and the star sit on the row before ••• (Renomaly approved estatekeeper/watchlist-actions-concept.png, 2026-12-17).
            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var starX = menuX - spacing - menu;
            var travelX = starX - spacing - TravelWidth(TravelLook.Plain);
            var ratingX = travelX - gap - rating;
            var chanceRight = ratingX - gap;
            var textX = (6 * scale) + (ImGui.GetTextLineHeight() * 1.15f) + (10 * scale);
            var plotNeeds = 225 * scale;

            var closeX = chanceRight - (width * 0.13f) - (width * 0.11f);
            var entriesX = closeX - (width * 0.15f);
            if (entriesX - textX >= plotNeeds)
            {
                return new WatchColumns(textX, entriesX, closeX, chanceRight, ratingX, rating, menuX, true, travelX, starX);
            }

            var chanceLeft = chanceRight - (100 * scale);
            closeX = chanceLeft - (80 * scale);
            entriesX = closeX - (90 * scale);
            if (entriesX - textX >= plotNeeds)
            {
                return new WatchColumns(textX, entriesX, closeX, chanceRight, ratingX, rating, menuX, true, travelX, starX);
            }

            entriesX = chanceLeft - (90 * scale);
            if (entriesX - textX >= plotNeeds)
            {
                return new WatchColumns(textX, entriesX, chanceLeft, chanceRight, ratingX, rating, menuX, false, travelX, starX);
            }

            var likely = width >= 440 * scale;
            chanceLeft = width - ((likely ? 112 : 62) * scale);
            return new WatchColumns(textX, chanceLeft - ((likely ? 84 : 64) * scale), chanceLeft, width, textX, rating, menuX, false, textX + rating + spacing, starX, Stacked: true, likely);
        }
    }

    private IEnumerable<WatchedPlot> SortWatchlist(IReadOnlyList<WatchedPlot> plots, WatchlistSort sort, DateTimeOffset now)
    {
        var rows = plots.Select(p =>
        {
            var live = plugin.Store.FindLive(p.World, p.District, p.Ward, p.Plot);
            return (Plot: p, Live: live, Outlook: live is null ? null : OutlookOf(live, now));
        }).ToList();

        static int Preference(PlotWant want) => want switch
        {
            PlotWant.Favourite => 0,
            PlotWant.Normal => 1,
            _ => 2,
        };

        var ordered = sort switch
        {
            WatchlistSort.WinningChance => rows.OrderBy(r => (r.Outlook?.ProjectedChance ?? r.Outlook?.CurrentChance) is null ? 1 : 0)
                .ThenByDescending(r => r.Outlook?.ProjectedChance ?? r.Outlook?.CurrentChance ?? 0),
            WatchlistSort.Price => rows.OrderBy(r => (r.Live?.Price ?? r.Plot.LastPrice) > 0 ? 0 : 1)
                .ThenBy(r => r.Live?.Price ?? r.Plot.LastPrice),
            WatchlistSort.Competition => rows.OrderBy(r => r.Outlook?.OthersAtClose is null && r.Outlook?.Count.Reported is null ? 1 : 0)
                .ThenBy(r => r.Outlook?.OthersAtClose?.Likely ?? r.Outlook?.Count.Reported ?? 0),
            _ => rows.OrderBy(r => Preference(r.Plot.Want)),
        };

        return ordered.ThenBy(r => r.Plot.Label, StringComparer.Ordinal).Select(r => r.Plot);
    }

    /// <summary>
    /// One watched plot as a row: icon, address (click to copy) and its tag over size and price; entries over
    /// the scan age; expected at close; chance over its likely range; your rating; •••. Clicking the row opens details.
    /// Returns whether to stop watching, and whether its chance is a rough estimate.
    /// </summary>
    private (bool Unwatch, bool Rough) DrawWatchRow(WatchedPlot plot, DateTimeOffset now, WatchColumns cols)
    {
        var live = plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
        var fetched = plugin.Store.LiveWorld(plot.World);
        var outlook = live is null ? null : OutlookOf(live, now);
        var opportunity = live is null ? null : OpportunitiesOf(plot.World, now).FirstOrDefault(o => o.Plot.IsAt(plot.World, plot.District, plot.Ward, plot.Plot));
        var unwatch = false;
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        // Two lines, then the checklist pills and the note when there are any (Renomaly's approved concept, 2026-12-12).
        // A visited plot gets a little more height, so "Visited today" has room under the rating (Renomaly, 2026-12-12).
        var twoLines = (line * 2) + (14 * scale);
        var hasMarks = plot.HasMarks;
        var editingNote = watchNoteEditing == plot.Id;
        // The checklist sits on the second line as a score with dots (Renomaly's choice, 2026-12-12), so it adds no height.
        var noteHeight = editingNote ? ImGui.GetFrameHeight() + (4 * scale) : plot.Note.Length > 0 ? line + (4 * scale) : 0;
        var words = twoLines + noteHeight;
        var height = words + (cols.Stacked ? ImGui.GetFrameHeight() + (8 * scale) : 0);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        var shown = live is not null && Details.Shows(live);
        var hovered = ImGui.IsMouseHoveringRect(start, start + new Vector2(width, height)) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        if (hovered || shown)
        {
            draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(shown ? Theme.Surface3 : Theme.Surface2), 10 * scale);
        }

        var y1 = start.Y + (7 * scale);
        var y2 = y1 + line;
        var midY = start.Y + ((twoLines - line) / 2);

        // Plot. Clipped at the Entries column, so a long tag or sub line never runs into the numbers.
        ImGui.PushClipRect(start, new Vector2(start.X + cols.EntriesX - (8 * scale), start.Y + height), true);
        ImGui.SetCursorScreenPos(new Vector2(start.X + (6 * scale), midY));
        Widgets.DistrictIcon(plot.District);
        ImGui.SetCursorScreenPos(new Vector2(start.X + cols.TextX, y1));
        PlotTag? shownTag = opportunity is null ? null : TagOf(opportunity);
        var marks = (shownTag is { } t ? (8 * scale) + Widgets.IconWidth(TagIcon(t.Kind)) : 0) + (plot.VisitedAt is null ? 0 : (6 * scale) + Widgets.IconWidth(FontAwesomeIcon.ShoePrints));
        Widgets.Name(AddressIn(cols.EntriesX - cols.TextX - (8 * scale) - marks, plot.District, plot.Ward, plot.Plot));
        var addressHovered = ImGui.IsItemHovered();
        CopyAddressOnClick(plot.District, plot.Ward, plot.Plot);
        if (shownTag is { } tag)
        {
            ImGui.SameLine(0, 8 * scale);
            Widgets.Icon(TagIcon(tag.Kind), TagColour(tag));

            // Icon only; the Key above the table names it (Renomaly approved estatekeeper/watchlist-key-concept.png, 2026-12-17).
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"{tag.Text}\n{tag.Description}");
            }
        }

        if (plot.VisitedAt is { } visitedAt)
        {
            ImGui.SameLine(0, 6 * scale);
            Widgets.Icon(FontAwesomeIcon.ShoePrints, Theme.Good);

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(Viewing.VisitedText(visitedAt, now));
            }
        }

        var pen = new Lettering(draw, start);
        var end = DrawPlotAbout(pen, cols.TextX / scale, (y2 - start.Y) / scale, line / scale, (cols.EntriesX / scale) - 8, plot.Size, live?.Price ?? plot.LastPrice, live);
        if (plugin.Configuration.WatchedWorlds.Count > 1)
        {
            end = pen.Write(plugin.Fonts.Note, end, (y2 - start.Y) / scale, line / scale, Theme.Muted, pen.Fit(plugin.Fonts.Note, $", {plot.World}", (cols.EntriesX / scale) - 8 - end));
        }

        var subEnd = pen.At(end, 0).X;
        ImGui.PopClipRect();

        // The first photo, small, with how many there are, at the right of the plot column.
        var plotRight = start.X + cols.EntriesX - (8 * scale);
        var photoHovered = false;
        if (plot.Photos.Count > 0)
        {
            var thumb = new Vector2(line * 2.6f, (line * 2) + (4 * scale));
            var count = plot.Photos.Count.ToString(CultureInfo.InvariantCulture);
            var countWidth = plot.Photos.Count > 1 ? ImGui.CalcTextSize(count).X + (5 * scale) : 0;
            var thumbX = plotRight - countWidth - thumb.X;
            if (thumbX > subEnd + (10 * scale))
            {
                ImGui.SetCursorScreenPos(new Vector2(thumbX, start.Y + ((twoLines - thumb.Y) / 2)));
                if (PhotoThumb($"##rowphoto-{plot.Id}", plugin.Photos.PathOf(plot.Photos[0]), thumb))
                {
                    OpenPhoto(plot, 0);
                }

                photoHovered = ImGui.IsItemHovered();
                if (photoHovered)
                {
                    Widgets.Tooltip(plot.Photos.Count == 1 ? "Open the photo" : $"Open {plot.Photos.Count} photos");
                }

                if (countWidth > 0)
                {
                    draw.AddText(new Vector2(thumbX + thumb.X + (5 * scale), start.Y + ((twoLines - line) / 2)), ImGui.GetColorU32(Theme.Muted), count);
                }

                plotRight = thumbX - (8 * scale);
            }
        }

        // The checklist score beside the sub line, then the note (click to edit). With no note, "+ Add a note" shows on hover.
        var notesRight = start.X + (cols.Stacked ? width : cols.RatingX - (12 * scale));
        var y3 = start.Y + twoLines - (2 * scale);
        if (hasMarks)
        {
            subEnd = DrawChecklistScore(plot, new Vector2(subEnd + (10 * scale), y2), plotRight);
        }

        var noteHovered = false;
        if (editingNote || plot.Note.Length > 0)
        {
            noteHovered = DrawWatchNoteLine(plot, new Vector2(start.X + cols.TextX, y3), notesRight);
        }
        else if (hovered)
        {
            noteHovered = DrawAddNoteLink(plot, new Vector2(subEnd + (12 * scale), y2), plotRight);
        }

        // The number columns and the controls sit centred in the row, however tall the pills and note make it (Renomaly, 2026-12-12).
        var cy1 = start.Y + (((cols.Stacked ? twoLines : height) - (line * 2)) / 2);
        var cy2 = cy1 + line;
        var rough = false;
        if (live is null)
        {
            ImGui.SetCursorScreenPos(new Vector2(start.X + cols.EntriesX, cy1));
            ImGui.TextColored(Theme.Muted, "Not for sale right now");
            ImGui.SetCursorScreenPos(new Vector2(start.X + cols.EntriesX, cy2));
            ImGui.TextColored(Theme.Faint, fetched is not null && plot.LastSeenAt != default && fetched.FetchedAt > plot.LastSeenAt ? "It may have sold" : "Shows again if it opens");
        }
        else if (!live.IsLottery)
        {
            ImGui.SetCursorScreenPos(new Vector2(start.X + cols.EntriesX, cy1 + (line / 2)));
            ImGui.TextColored(Theme.Muted, "First come, first served");
        }
        else
        {
            // Entries over the scan age.
            var liveStatus = plugin.Store.Status(live, DateTimeOffset.UtcNow);
            ImGui.SetCursorScreenPos(new Vector2(start.X + cols.EntriesX, cy1));
            if (outlook?.Count.Reported is { } n)
            {
                ImGui.TextColored(Theme.Text, n.ToString(CultureInfo.InvariantCulture));
                if (!cols.Stacked || cols.ShowLikely)
                {
                    ImGui.SameLine(0, 4 * scale);
                    ImGui.TextColored(Theme.Muted, n == 1 ? "entry" : "entries");
                }
            }
            else if (outlook is null)
            {
                // Not confirmed in this lottery: say what EstateKeeper believes instead of a count from an earlier one.
                ImGui.TextColored(liveStatus.Status == PlotAvailabilityStatus.AwaitingConfirmation ? Theme.Caution : Theme.Muted, liveStatus.ShortLabel);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip($"{liveStatus.Label}. {liveStatus.Explanation}");
                }
            }
            else
            {
                ImGui.TextColored(Theme.Faint, "—");
            }

            ImGui.SetCursorScreenPos(new Vector2(start.X + cols.EntriesX, cy2));
            if (outlook?.Count.Reported is not null && outlook.CountAge is { } age)
            {
                Widgets.Note(ShortAge(age), age > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted);
            }
            else if (outlook is null && liveStatus.ObservedAt is { } seen)
            {
                Widgets.Note(LastSeenAge(live) ?? "last " + ShortAge(DateTimeOffset.UtcNow - seen), Theme.Caution);
            }
            else
            {
                ImGui.TextColored(Theme.Faint, "Not scanned yet");
            }

            // Expected at close (dropped in narrow windows).
            if (cols.ShowClose)
            {
                ImGui.SetCursorScreenPos(new Vector2(start.X + cols.CloseX, cy1));
                // A plot with no outlook has no count from this lottery: a dash, not "Final".
                ImGui.TextColored(Theme.Faint, outlook is null ? string.Empty : outlook.Count.EntriesOpen ? "Expected" : "Final");
                ImGui.SetCursorScreenPos(new Vector2(start.X + cols.CloseX, cy2));
                ImGui.TextColored(Theme.Text, outlook is { Count.EntriesOpen: true, ExpectedTotal: not null } ? outlook.ProjectedText : outlook?.Count.Reported?.ToString(CultureInfo.InvariantCulture) ?? "—");
            }

            // Chance over the likely range.
            var open = outlook is { Count.EntriesOpen: true };
            var chance = outlook is null ? null : (open ? outlook.ProjectedChance : null) ?? outlook.CurrentChance;
            rough = open && chance is not null && outlook!.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
            var text = chance is { } c ? OddsFormat.Percent(c) : "–";
            var likely = open && outlook!.ProjectedChanceLow is { } l && outlook.ProjectedChanceHigh is { } h ? $"Likely {OddsFormat.Percent(l).TrimEnd('%')} to {OddsFormat.Percent(h)}" : null;
            var textWidth = Widgets.NameWidth(text) + (rough ? Widgets.TildeWidth() : 0);
            ImGui.SetCursorScreenPos(new Vector2(start.X + cols.ChanceRight - textWidth, cy1));
            if (rough)
            {
                Widgets.Tilde(Theme.Muted);
                ImGui.SameLine(0, 0);
            }

            Widgets.Name(text);
            if (likely is not null && !cols.ShowLikely && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(likely);
            }
            else if (likely is not null && cols.ShowLikely)
            {
                using var note = plugin.Fonts.Note.Push();
                ImGui.SetCursorScreenPos(new Vector2(start.X + cols.ChanceRight - ImGui.CalcTextSize(likely).X, cy2));
                ImGui.TextColored(Theme.Muted, likely);
            }
        }

        // Your rating and the ••• menu.
        var controlsBlock = ImGui.GetFrameHeight();
        var controlsY = start.Y + (cols.Stacked ? words : (height - controlsBlock) / 2);
        ImGui.SetCursorScreenPos(new Vector2(start.X + cols.RatingX, controlsY));
        DrawWantCombo(plot, cols.RatingWidth);
        var controlsHovered = ImGui.IsItemHovered();
        ImGui.SetCursorScreenPos(new Vector2(start.X + cols.TravelX, controlsY));
        DrawTravel(new TravelPlace(plot.World, plot.District, plot.Ward, plot.Plot), $"##watch-travel-{plot.Id}", TravelLook.Plain, PlotTip);
        controlsHovered |= ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);

        ImGui.SetCursorScreenPos(new Vector2(start.X + cols.StarX, controlsY));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
        if (Widgets.IconButton($"##watch-star-{plot.Id}", FontAwesomeIcon.Star))
        {
            unwatch = true;
        }

        ImGui.PopStyleColor();
        controlsHovered |= ImGui.IsItemHovered();
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Stop watching this plot.");
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X + cols.MenuX, controlsY));
        if (Widgets.IconButton($"##watchmore-{plot.Id}", FontAwesomeIcon.EllipsisH))
        {
            ImGui.OpenPopup($"##watchmenu-{plot.Id}");
        }

        controlsHovered |= ImGui.IsItemHovered();
        using (var menu = Widgets.Popup($"##watchmenu-{plot.Id}"))
        {
            if (menu)
            {
                ImGui.TextColored(Theme.Muted, $"{plot.Label}, {plot.World}");
                Widgets.Divider();
                if (live is { IsLottery: true } && ImGui.MenuItem(Details.Shows(live) ? "Close details" : "Open details"))
                {
                    Details.Toggle(live);
                }

                if (ImGui.MenuItem("Compare"))
                {
                    plugin.OpenCompare(plot.Id);
                }

                if (ImGui.MenuItem(plot.Note.Length > 0 ? "Edit note" : "Add a note"))
                {
                    StartWatchNote(plot);
                }

                // The menu already names the plot at the top (QA on PR 49 saw it twice).
                PlotMenuItems(plot.World, plot.District, plot.Ward, plot.Plot, plot.Label, travel: false, header: false);
            }
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
        PlotMenu($"watchrow-{plot.Id}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        if (hovered && !addressHovered && !controlsHovered && !noteHovered && !photoHovered && !editingNote && !ImGui.IsPopupOpen($"##watchmenu-{plot.Id}") && live is { IsLottery: true })
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (RowClick())
            {
                Details.Toggle(live);
            }
        }

        // An alert's "Open plot" (or any link to this plot) opens its card once the row is drawn.
        if (pendingDetails is not null && string.Equals(pendingDetails, NavTarget.PlotKey(plot.World, plot.District, plot.Ward, plot.Plot), StringComparison.OrdinalIgnoreCase))
        {
            pendingDetails = null;
            if (live is { IsLottery: true })
            {
                Details.Open(live);
            }
        }

        return (unwatch, rough);
    }

    /// <summary>A drop-down over <paramref name="names"/>. Returns true when the choice changed.</summary>
    private static bool Choice(string label, ref int index, string[] names)
    {
        var changed = false;
        index = Math.Clamp(index, 0, names.Length - 1);
        using var combo = Widgets.Combo(label, names[index]);
        if (combo)
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (ImGui.Selectable(names[i], i == index))
                {
                    index = i;
                    changed = true;
                }
            }
        }

        return changed;
    }

    /// <summary>The "Add a plot" popup: world, district, ward, plot and size, for a plot that isn't open right now.</summary>
    private void DrawAddWatchPopup(DateTimeOffset now)
    {
        using var popup = Widgets.Popup("##watch-add");
        if (!popup)
        {
            return;
        }

        var worlds = plugin.Configuration.WatchedWorlds;
        if (worlds.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "Add a world in Settings › Housing › Worlds first.");
            return;
        }

        var width = 180 * ImGuiHelpers.GlobalScale;
        Widgets.Heading("Watch a plot");
        ImGui.TextColored(Theme.Faint, "Even if it isn't for sale right now.");
        ImGuiHelpers.ScaledDummy(2f);

        addWorld = Math.Clamp(addWorld, 0, worlds.Count - 1);
        var worldNames = worlds.ToArray();
        ImGui.SetNextItemWidth(width);
        Choice("World##add-world", ref addWorld, worldNames);

        var districts = Enum.GetValues<ResidentialDistrict>();
        var districtNames = districts.Select(d => HousingInfo.Name(d)).ToArray();
        ImGui.SetNextItemWidth(width);
        Choice("District##add-district", ref addDistrict, districtNames);

        Number("Ward", ref addWard, HousingInfo.Wards);
        Number("Plot", ref addPlot, HousingInfo.PlotsPerWard);

        var sizes = Enum.GetValues<PlotSize>();
        var sizeNames = sizes.Select(s => s.ToString()).ToArray();
        ImGui.SetNextItemWidth(width);
        Choice("Size##add-size", ref addSize, sizeNames);

        ImGuiHelpers.ScaledDummy(2f);
        var world = worlds[addWorld];
        var district = districts[Math.Clamp(addDistrict, 0, districts.Length - 1)];
        var already = plugin.Store.Watchlist.All.Any(p => p.IsAt(world, district, addWard, addPlot));
        using (ImRaii.Disabled(already))
        {
            if (Widgets.PrimaryButton(already ? "Already watched" : "Watch this plot"))
            {
                plugin.Store.Watchlist.AddAddress(world, district, addWard, addPlot, sizes[Math.Clamp(addSize, 0, sizes.Length - 1)], now);
                plugin.Store.Save();
                ImGui.CloseCurrentPopup();
            }
        }

        // Its name stands where the names of the drop-downs are.
        void Number(string name, ref int value, int max)
        {
            var left = ImGui.GetCursorPosX();
            Widgets.Stepper($"add-{name}", ref value, 1, max, inForm: true);
            ImGui.SameLine(left + width + ImGui.GetStyle().ItemInnerSpacing.X);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(name);
        }
    }
}
