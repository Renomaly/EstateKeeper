using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Windows;

/// <summary>
/// Phase 7: the plot browser as a ranked list of housing opportunities. One row per plot (district tile, name,
/// ward and plot, one coloured reason, the odds on the right, a watch star); click a row for the property details.
/// </summary>
internal sealed partial class MainWindow
{
    private readonly Dictionary<string, (DateTimeOffset At, DateTimeOffset Fetched, int Revision, IReadOnlyList<Opportunity> List)> opportunityCache = new(StringComparer.OrdinalIgnoreCase);
    private string plotSearchText = string.Empty;

    // The Plots tab's page: 0 Browse, 1 Watchlist, 2 Compare. Navigation sets the pending page for one frame.
    private int plotsSection;

    /// <summary>The Browse layout last picked. Older settings that chose Cards keep them; everyone else starts on the compact table.</summary>
    private PlotsView CurrentPlotsView =>
        plugin.Configuration.PlotsView ?? (plugin.Configuration.PlotsAsCards ? PlotsView.Comfortable : PlotsView.Table);

    /// <summary>The one district the current plot list shows, so rows can leave it out; null when it mixes districts.</summary>
    private ResidentialDistrict? listDistrict;
    private int? pendingPlotsSection;
    private bool showUnbuyable;

    /// <summary>Gets a world's opportunities, rebuilt at most every 20 seconds or when its data changes.</summary>
    private IReadOnlyList<Opportunity> OpportunitiesOf(string world, DateTimeOffset now)
    {
        var data = plugin.Store.LiveWorld(world);
        if (data is null)
        {
            return [];
        }

        if (opportunityCache.TryGetValue(world, out var cached) && cached.Fetched == data.FetchedAt && cached.Revision == data.Revision && now - cached.At < TimeSpan.FromSeconds(20))
        {
            return cached.List;
        }

        var list = plugin.Store.Opportunities(world, now, plugin.Store.Profile(), live => OutlookOf(live, now));
        opportunityCache[world] = (now, data.FetchedAt, data.Revision, list);
        return list;
    }

    /// <summary>Gets the opportunity for one live plot, if its world has been loaded.</summary>
    private Opportunity? OpportunityOf(LivePlot live, DateTimeOffset now) =>
        OpportunitiesOf(live.World, now).FirstOrDefault(o => ReferenceEquals(o.Plot, live) || o.Plot.IsAt(live.World, live.District, live.Ward, live.Plot));

    private void DrawOpportunities(DateTimeOffset now)
    {
        var filter = plugin.Store.Data.PlotFilter;
        var worlds = plugin.Configuration.WatchedWorlds;
        if (worlds.Count == 0)
        {
            Widgets.Hint("No worlds watched. Add one in Settings to browse its plots.");
            return;
        }

        var search = PlotSearch.Parse(plotSearchText);
        bool Shows(LivePlot plot) => filter.MatchesBrowse(plot, plugin.Store.Clock, now) && search.Matches(plot);

        // One watched world at a time: a tab per world when there are several.
        var world = worlds.FirstOrDefault(w => w.Equals(plugin.Configuration.PlotsWorld, StringComparison.OrdinalIgnoreCase)) ?? worlds[0];
        if (worlds.Count > 1)
        {
            var index = Math.Max(0, worlds.FindIndex(w => w.Equals(world, StringComparison.OrdinalIgnoreCase)));
            var counts = worlds.Select(w => (string?)(plugin.Store.LiveWorld(w) is not null ? OpportunitiesOf(w, now).Count(o => Shows(o.Plot)) : 0).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            if (Widgets.UnderlineTabs("plots-worlds", worlds, ref index, counts))
            {
                world = worlds[index];
                plugin.Configuration.PlotsWorld = world;
                plugin.SaveConfiguration();
            }
        }

        var data = plugin.Store.LiveWorld(world);

        // The Title font (Trump Gothic) has no middle dot, so headings use plain words.
        using (plugin.Fonts.Title.Push())
        {
            ImGui.TextColored(Theme.Text, $"Housing opportunities on {world}");
        }

        DrawConnectionStatus();
        ImGuiHelpers.ScaledDummy(2f);

        List<Opportunity> matching = [];
        List<Opportunity> shown = [];
        void Build()
        {
            search = PlotSearch.Parse(plotSearchText);
            matching = data is null ? [] : OpportunitiesOf(world, now).Where(o => Shows(o.Plot)).ToList();
            shown = Opportunities.Order(
                    matching.Where(o => (showUnbuyable || o.Eligibility.Status != EligibilityStatus.Ineligible) && (filter.Sort != PlotSort.BestOddsInBudget || o.Budget.Fits != false)),
                    filter.Sort)
                // Plots the player checked and crossed on a must-have go below the rest (not when sorted by location).
                .OrderBy(o => filter.Sort != PlotSort.Location && RuledOut(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot) ? 1 : 0)
                .ToList();
        }

#if DEV_BUILD || QA_BUILD
        // With the tab total ([perf] tab 2), splits a first-open hitch on Plots: the list, the toolbar, then the results.
        var perfStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        Build();
#if DEV_BUILD || QA_BUILD
        PerfNote("plots list", perfStarted);
        perfStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif

        // The toolbar stays put; only the results below it scroll.
        if (DrawPlotsToolbar(filter, search, shown.Count, data, now))
        {
            plugin.Store.Save();
            Build();
        }
#if DEV_BUILD || QA_BUILD
        PerfNote("plots toolbar", perfStarted);
#endif

        ImGuiHelpers.ScaledDummy(2f);
        using var results = ImRaii.Child("##plots-results", new Vector2(-1, -1), false);
        if (!results)
        {
            return;
        }

        DrawEntriesClosedNotice(now);
        if (data is null)
        {
            Widgets.Hint($"{world}: waiting for PaissaDB…");
            return;
        }

        viewedBaseline.TryGetValue(world, out var baseline);
        var cantBuy = matching.Count(o => o.Eligibility.Status == EligibilityStatus.Ineligible);
        var overBudget = filter.Sort == PlotSort.BestOddsInBudget ? matching.Count(o => o.Budget.Fits == false && o.Eligibility.Status != EligibilityStatus.Ineligible) : 0;

        if (filter.Sort == PlotSort.Relocation && !shown.Any(o => o.Relocation is not null))
        {
            Widgets.Hint("No relocation targets. Set a housing goal to replace one of your houses (Planner > Goals & budgets), or add a relocation plan.");
        }

        void Footer()
        {
            if (cantBuy > 0)
            {
                ImGui.TextColored(Theme.Faint, $"{cantBuy} {(cantBuy == 1 ? "plot" : "plots")} {(showUnbuyable ? "shown that" : "hidden:")} your characters can't buy.");
                ImGui.SameLine();
                if (ImGui.SmallButton((showUnbuyable ? "Hide" : "Show") + "##unbuyable-" + world))
                {
                    showUnbuyable = !showUnbuyable;
                }
            }

            if (overBudget > 0)
            {
                ImGui.TextColored(Theme.Faint, $"{overBudget} over your budget hidden. Pick another sort to see them.");
            }
        }

        if (shown.Count == 0)
        {
            Widgets.Hint(search.IsEmpty ? "No open plots match your filters right now." : $"No open plots match \"{search.Text}\". Try a ward or plot number, like 11 or W11 P26.");
            Footer();
            return;
        }

        // One district: name it once as a heading and leave it off the rows. Several: each row keeps it,
        // so a list sorted by chance still says where each plot is.
        var districts = shown.Select(o => o.Plot.District).Distinct().ToList();
        listDistrict = districts.Count == 1 ? districts[0] : null;
        var mode = CurrentPlotsView;
        if (listDistrict is { } only && mode != PlotsView.Comfortable)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Widgets.DistrictIcon(only);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, HousingInfo.Name(only));
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, $"{shown.Count} {(shown.Count == 1 ? "plot" : "plots")}");
            ImGuiHelpers.ScaledDummy(2f);
        }

        if (mode == PlotsView.Comfortable)
        {
            // Said once above the cards rather than on each: the one-entry default, and what "~" means.
            ImGui.TextColored(Theme.Faint, "Chances assume one entry until you enter or plan entries");
            if (shown.Any(o => o.Outlook is { Count.EntriesOpen: true } ol && ol.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData))
            {
                // The same drawn "~" as on the cards.
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Faint, " · ");
                ImGui.SameLine(0, 0);
                Widgets.Tilde(Theme.Faint);
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Faint, "rough estimate, little data so far");
            }

            ImGuiHelpers.ScaledDummy(2f);

            DrawOpportunityCards(world, shown, baseline, filter.Sort, now);
        }
        else if (mode == PlotsView.Split && ImGui.GetContentRegionAvail().X >= SplitMinWidth * ImGuiHelpers.GlobalScale)
        {
            // Split view with room to spare: the list on the left, the selected plot's details beside it.
            // A narrow window falls back to the table.
            DrawPlotSplit(world, shown, baseline, now, Footer);
            return;
        }
        else
        {
            DrawOpportunityTable(world, shown, baseline, filter.Sort, now);
        }

        Footer();
        ImGuiHelpers.ScaledDummy(6f);
    }

    /// <summary>"Connected" (or Connecting… / Not connected) at the right of the heading, so a quiet list is explained.</summary>
    private void DrawConnectionStatus()
    {
        var live = plugin.Live;
        var (text, colour) = live.IsConnected ? ("Connected", Theme.Entry)
            : live.IsFetching ? ("Connecting…", Theme.Muted)
            : ("Not connected", Theme.Caution);
        var icon = (live.IsConnected ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.Circle).ToIconString();
        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconWidth = ImGui.CalcTextSize(icon).X;
        }

        Widgets.SameLineRight(iconWidth + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(text).X);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(colour, icon);
        }

        ImGui.SameLine();
        ImGui.TextColored(colour, text);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(live.IsConnected
                ? "Connected to PaissaDB. New plots and entry counts arrive as players scan them."
                : $"{live.Status}. Settings › Integrations can reconnect.");
        }
    }

    /// <summary>In the results period nothing can be entered, so say when entries reopen rather than look empty.</summary>
    private void DrawEntriesClosedNotice(DateTimeOffset now)
    {
        var cycle = plugin.Store.Clock.CycleAt(now);
        if (cycle.PhaseAt(now) != LotteryPhase.Results)
        {
            return;
        }

        var opens = cycle.EndsAt;
        Widgets.Hint($"Entries are closed. They reopen in {AlertMessages.Duration(opens - now)} ({opens.ToLocalTime():ddd d MMM, h:mm tt}). Plots below are in their results period.");
        ImGuiHelpers.ScaledDummy(2f);
    }

    private static Vector4 ToneColour(OpportunityTone tone) => tone switch
    {
        OpportunityTone.Good => Theme.Entry,
        OpportunityTone.Caution => Theme.Results,
        _ => Theme.Muted,
    };

    /// <summary>One opportunity row. Clicking it opens the property details below it.</summary>
    /// <summary>
    /// The plot list as a compact table, one short row per plot: plot, size, price, entries, chance, scan age, star.
    /// Everything else is in the tooltip and the details window, opened by clicking the row.
    /// </summary>
    private void DrawOpportunityTable(string world, List<Opportunity> shown, DateTimeOffset? baseline, PlotSort sort, DateTimeOffset now)
    {
        // Renomaly's approved concept (2026-12-11): one line per plot; entries and scan age side by side, then the chance
        // and its likely range. Click a header to sort by it; the sorted column is highlighted.
        var font = ImGui.GetFontSize();
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.SizingFixedFit
            | ImGuiTableFlags.Hideable | ImGuiTableFlags.NoSavedSettings;
        using var table = ImRaii.Table($"##plots-table-{world}", 8, flags);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Size", ImGuiTableColumnFlags.WidthFixed, font * 2.4f);
        ImGui.TableSetupColumn("Price", ImGuiTableColumnFlags.WidthFixed, font * 4.2f);
        ImGui.TableSetupColumn("Entries", ImGuiTableColumnFlags.WidthFixed, font * 4f);
        ImGui.TableSetupColumn("Scanned", ImGuiTableColumnFlags.WidthFixed, font * 6.2f);
        ImGui.TableSetupColumn("Chance", ImGuiTableColumnFlags.WidthFixed, font * 4.8f);
        ImGui.TableSetupColumn("Likely", ImGuiTableColumnFlags.WidthFixed, font * 5.6f);
        ImGui.TableSetupColumn("##star", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());

        // Narrow windows (Renomaly, 2026-12-12): the plot name keeps room; Likely, then Size, then Price drop out.
        // ImGui only hides columns of a Hideable table, and the choice is set every frame so they come back when wider.
        var avail = ImGui.GetContentRegionAvail().X;
        var plotNeeds = font * 11f;
        var fixedWidth = (font * (2.4f + 4.2f + 4f + 6.2f + 4.8f + 5.6f)) + ImGui.GetFrameHeight() + (ImGui.GetStyle().CellPadding.X * 16);
        var drop = new[] { (Column: 6, Width: font * 5.6f), (Column: 1, Width: font * 2.4f), (Column: 2, Width: font * 4.2f) };
        foreach (var (column, width) in drop)
        {
            var show = avail - fixedWidth >= plotNeeds;
            ImGui.TableSetColumnEnabled(column, show);
            if (!show)
            {
                fixedWidth -= width + (ImGui.GetStyle().CellPadding.X * 2);
            }
        }

        // Header: muted labels, numbers right-aligned like their columns; sortable ones click.
        var headers = new (string Label, bool Right, PlotSort? Sort)[]
        {
            ("Plot", false, PlotSort.Location),
            ("Size", false, null),
            ("Price", true, PlotSort.Cheapest),
            ("Entries", true, PlotSort.LowestCurrent),
            ("Scanned", true, null),
            ("Chance", true, PlotSort.BestOdds),
            ("Likely", true, null),
        };
        var sortedColumn = sort switch
        {
            PlotSort.Location => 0,
            PlotSort.Cheapest => 2,
            PlotSort.LowestCurrent => 3,
            PlotSort.BestOdds or PlotSort.BestOddsInBudget => 5,
            _ => -1,
        };
        ImGui.TableNextRow();
        for (var i = 0; i < headers.Length; i++)
        {
            ImGui.TableNextColumn();
            var (label, right, columnSort) = headers[i];
            var sorted = i == sortedColumn;
            var caret = FontAwesomeIcon.CaretDown.ToIconString();
            float caretWidth = 0;
            if (sorted)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    caretWidth = ImGui.CalcTextSize(caret).X + (3 * ImGuiHelpers.GlobalScale);
                }
            }

            if (right)
            {
                var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(label).X - caretWidth;
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, offset));
            }

            ImGui.TextColored(sorted ? Theme.Accent : Theme.Faint, label);
            var clicked = columnSort is not null && ImGui.IsItemClicked();
            var hovered = columnSort is not null && ImGui.IsItemHovered();
            if (sorted)
            {
                ImGui.SameLine(0, 3 * ImGuiHelpers.GlobalScale);
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(Theme.Accent, caret);
                }
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Sort by " + Opportunities.SortName(columnSort!.Value).ToLowerInvariant() + ".");
            }

            if (clicked && columnSort is { } newSort && newSort != sort)
            {
                plugin.Store.Data.PlotFilter.Sort = newSort;
                plugin.Store.Save();
            }
        }

        ImGui.TableNextColumn();

        foreach (var o in shown)
        {
            DrawOpportunityTableRow(o, baseline is { } seen && o.Plot.FirstSeen > seen, sort, now);
        }
    }

    private void DrawOpportunityTableRow(Opportunity o, bool isNew, PlotSort sort, DateTimeOffset now)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        var rowHeight = ImGui.GetFrameHeight() + (4 * ImGuiHelpers.GlobalScale);
        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
        ImGui.TableNextColumn();

        // Scroll to a plot that was navigated to, and keep it selected while it's highlighted.
        var focused = BeginFocus(key) is not null;
        using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f);

        // The whole row is one clickable selectable; the star on the right still takes its own clicks.
        var selected = focused || (o.Outlook is not null && Details.Shows(plot));
        var clicked = ImGui.Selectable($"##plot-row-{key}", selected, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, rowHeight));
        var hovered = ImGui.IsItemHovered();
        if (selected)
        {
            // The accent bar on the selected row's left edge.
            var min = ImGui.GetItemRectMin();
            ImGui.GetWindowDrawList().AddRectFilled(min, new Vector2(min.X + (3 * ImGuiHelpers.GlobalScale), ImGui.GetItemRectMax().Y), ImGui.GetColorU32(Theme.Accent));
        }

        PlotMenu($"opp-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        ImGui.SameLine(0, 0);
        var middle = (rowHeight - ImGui.GetTextLineHeight()) / 2;

        // Plot: district icon, "Ward 11 · Plot 26" bright, the district name when the list mixes them, the one tag.
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (6 * ImGuiHelpers.GlobalScale));
        // Every piece sits on one text line: ImGui.SameLine returns to the line's first Y, so each item resets it.
        var textY = ImGui.GetCursorPosY() + middle - 2;
        ImGui.SetCursorPosY(textY);
        Widgets.DistrictIcon(plot.District);
        ImGui.SameLine();
        ImGui.SetCursorPosY(textY);
        ImGui.TextColored(Theme.Text, $"Ward {plot.Ward} · Plot {plot.Plot}");

        // "Ward 6 · Plot 1" only copies the address (Renomaly, 2026-12-11); the rest of the row selects it. The row's
        // selectable owns the hover, so test the text's rectangle directly.
        var addressHovered = ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax()) && ImGui.IsWindowHovered();
        if (addressHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("Click to copy the address.");
            if (RowClick())
            {
                CopyAddress(plot.District, plot.Ward, plot.Plot);
            }
        }

        // Who can buy it, as icons (Renomaly, 2026-12-12).
        ImGui.SameLine(0, 7 * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorPosY(textY);
        Widgets.BuyerIcons(plot.AllowsPersonal, plot.AllowsFreeCompany, Theme.Muted);

        if (listDistrict is null)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosY(textY);
            ImGui.TextColored(Theme.Muted, HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal));
        }

        if (TagOf(o) is { } rowTag)
        {
            ImGui.SameLine(0, 10 * ImGuiHelpers.GlobalScale);
            ImGui.SetCursorPosY(textY);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(TagColour(rowTag), TagIcon(rowTag.Kind).ToIconString());
            }

            ImGui.SameLine(0, 4 * ImGuiHelpers.GlobalScale);
            ImGui.SetCursorPosY(textY);
            ImGui.TextColored(TagColour(rowTag), rowTag.Text);
        }

        void Cell()
        {
            ImGui.TableNextColumn();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + middle - 2);
        }

        // Size and price, muted.
        Cell();
        ImGui.TextColored(Theme.Muted, plot.Size switch { PlotSize.Small => "S", PlotSize.Medium => "M", _ => "L" });
        Cell();
        RightText(Gil.Short(plot.Price), Theme.Muted);

        // Entries: a bright number, or a dash when nobody has scanned it.
        var outlook = o.Outlook;
        Cell();
        if (!plot.IsLottery)
        {
            RightText("FCFS", Theme.Faint);
        }
        else
        {
            RightText(outlook?.Count.Reported is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "—", outlook?.Count.Reported is null ? Theme.Faint : Theme.Text);
        }

        // Scanned: the back-arrow clock and age, grey when fresh, amber when stale, red after a day.
        Cell();
        if (plot.IsLottery && outlook?.CountAge is { } age && outlook.Count.Reported is not null)
        {
            var colour = age > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted;
            ClockAge(ShortAge(age), colour, rightAlign: true);
        }
        else if (LastSeenAge(plot) is { } lastSeen)
        {
            ClockAge(lastSeen, Theme.Caution, rightAlign: true);
        }
        else
        {
            RightText(plot.IsLottery ? "Not scanned" : string.Empty, Theme.Faint);
        }

        // Chance in accent, a faint "~" first when it's a rough estimate; then its likely range.
        Cell();
        var shaky = outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        var projected = outlook is { Count.EntriesOpen: true } ? outlook.ProjectedChance : null;
        var chanceValue = !plot.IsLottery ? null : projected ?? outlook?.CurrentChance;
        var chance = chanceValue is { } c ? OddsFormat.Percent(c) : "—";
        var chanceColour = chanceValue is null || o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction;
        if (shaky && chanceValue is not null)
        {
            var offset = ImGui.GetContentRegionAvail().X - Widgets.TildeWidth() - ImGui.CalcTextSize(chance).X;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, offset));
            Widgets.Tilde(Theme.Faint);
            ImGui.SameLine(0, 0);
            ImGui.TextColored(chanceColour, chance);
        }
        else
        {
            RightText(chance, chanceColour);
        }

        Cell();
        if (projected is not null && outlook!.ProjectedChanceLow is { } low && outlook.ProjectedChanceHigh is { } high)
        {
            RightText($"{OddsFormat.Percent(low).TrimEnd('%')}–{OddsFormat.Percent(high)}", Theme.Faint);
        }

        // Star.
        ImGui.TableNextColumn();
        var watched = plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, watched is null ? Theme.Faint : Theme.Accent);
        if (Widgets.IconButton($"##opp-star-{key}", FontAwesomeIcon.Star))
        {
            if (watched is null)
            {
                plugin.Store.Watchlist.Add(plot.World, ToPlacard(plot), now);
            }
            else
            {
                plugin.Store.Watchlist.Remove(watched.Id);
            }

            plugin.Store.Save();
        }

        ImGui.PopStyleColor(2);
        var starHovered = ImGui.IsItemHovered();
        if (starHovered)
        {
            Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
        }

        if (hovered && !starHovered && !addressHovered && !ImGui.IsAnyItemActive())
        {
            // No hover summary on plot rows (Renomaly, 2026-12-12): the row already shows it; the details hold the rest.
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (clicked && !addressHovered)
        {
            Details.Toggle(plot);
        }
        else if (pendingDetails is not null && string.Equals(pendingDetails, key, StringComparison.OrdinalIgnoreCase))
        {
            pendingDetails = null;
            Details.Open(plot);
        }
    }

    /// <summary>The plot list as cards, two to a row, each a little more than a table row: where, what, chance, count, reason.</summary>
    /// <summary>
    /// The card grid. Columns follow the space: as many as fit at a minimum usable card width (set in font sizes,
    /// so it grows with the player's font), one in a narrow window, three or more in a wide one.
    /// </summary>
    /// <summary>Each card's rule-and-buttons block height from the last frame, to push it to the card's bottom.</summary>
    private readonly Dictionary<string, float> cardActionHeights = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"Tags  ♥ Dream plot  ◎ Matches your goal …": the tags on the cards shown, in one line that wraps if needed.</summary>
    private static void DrawTagLegend(IEnumerable<PlotTag> shownTags, string title, (FontAwesomeIcon Icon, Vector4 Colour, string Text, string Description)[]? extra = null)
    {
        var tags = shownTags.GroupBy(t => t.Kind).OrderBy(g => g.Key)
            .Select(g => (Icon: TagIcon(g.Key), Colour: TagColour(g.First()), g.First().Text, g.First().Description))
            .Concat(extra ?? [])
            .ToList();
        if (tags.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Faint, title);
        foreach (var tag in tags)
        {
            var icon = tag.Icon.ToIconString();
            float iconWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                iconWidth = ImGui.CalcTextSize(icon).X;
            }

            var needed = iconWidth + (5 * scale) + ImGui.CalcTextSize(tag.Text).X;
            ImGui.SameLine(0, 16 * scale);
            if (ImGui.GetContentRegionAvail().X < needed)
            {
                ImGui.NewLine();
            }

            ImGui.BeginGroup();
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(tag.Colour, icon);
            }

            ImGui.SameLine(0, 5 * scale);
            ImGui.TextColored(Theme.Muted, tag.Text);
            ImGui.EndGroup();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(tag.Description);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    private void DrawOpportunityCards(string world, List<Opportunity> shown, DateTimeOffset? baseline, PlotSort sort, DateTimeOffset now)
    {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var available = ImGui.GetContentRegionAvail().X;
        var minimum = ImGui.GetFontSize() * CardMinWidthEms;
        var columns = Math.Clamp((int)((available + spacing) / (minimum + spacing)), 1, 4);
        var width = (available - (spacing * (columns - 1))) / columns;
        cardChanceScale = ChanceScaleFor(shown);
        DrawTagLegend(shown.Select(TagOf).OfType<PlotTag>(), "Tags");
        for (var i = 0; i < shown.Count; i += columns)
        {
            var row = shown.Skip(i).Take(columns).ToList();

            // Cards in a row share the tallest one's height, so the grid stays even.
            var height = row.Max(o => MeasuredHeight(CardId(o), ImGui.GetFontSize() * 14));
            var x = ImGui.GetCursorPosX();
            for (var j = 0; j < row.Count; j++)
            {
                if (j > 0)
                {
                    ImGui.SameLine(x + ((width + spacing) * j));
                }

                var o = row[j];
                DrawOpportunityCard(o, baseline is { } seen && o.Plot.FirstSeen > seen, sort, now, width, height);
            }

            ImGui.Dummy(new Vector2(0, spacing * 0.25f));
        }
    }

    /// <summary>The narrowest a plot card gets, in font sizes: room for the two columns and the three action buttons.</summary>
    private const float CardMinWidthEms = 24f;

    private static string CardId(Opportunity o) => "##plot-card-" + PlotKey(o.Plot);

    /// <summary>The highest chance the cards' range bars show. Every card in the list shares it, so bars compare honestly.</summary>
    private double cardChanceScale = 0.2;

    /// <summary>The bar scale for a list: the highest forecast rounded up to 10, 20, 30, 50, 75 or 100%.</summary>
    private static double ChanceScaleFor(IEnumerable<Opportunity> shown)
    {
        var top = shown
            .Select(o => o.Outlook is { } ol ? (ol.Count.EntriesOpen ? ol.ProjectedChanceHigh ?? ol.ProjectedChance : null) ?? ol.CurrentChance : null)
            .Where(c => c is not null)
            .Select(c => c!.Value)
            .DefaultIfEmpty(0)
            .Max();
        return new[] { 0.1, 0.2, 0.3, 0.5, 0.75 }.FirstOrDefault(step => top <= step, 1.0);
    }

    /// <summary>
    /// One plot card (Renomaly's concept, 2026-12-11), in four parts: identity (ward and plot, then district, size and
    /// price, one tag), estimated chance with its forecast range on a bar every card shares, competition (entries, scan
    /// age, one line against the usual count) and actions (Details, Simulate, Travel, star). Every card has the same
    /// rows, so they are all the same height.
    /// </summary>
    private void DrawOpportunityCard(Opportunity o, bool isNew, PlotSort sort, DateTimeOffset now, float width, float height)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var focused = BeginFocus(key);
        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        var start = ImGui.GetCursorScreenPos();
        var buttonHovered = false;
        var addressHovered = false;
        var outlook = o.Outlook;
        var shown = outlook is not null && Details.Shows(plot);

        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f))
        {
            AutoCard(CardId(o), shown ? Theme.Surface2 : Theme.Surface, () =>
            {
                using var tight = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 3 * ImGuiHelpers.GlobalScale));
                // 1. Identity: the plot leads, the district sits under it with size and price. One tag on the right.
                Widgets.DistrictTile(plot.District);
                ImGui.SameLine();
                using (ImRaii.Group())
                {
                    using (plugin.Fonts.Stat.Push())
                    {
                        ImGui.TextColored(Theme.Text, $"Ward {plot.Ward} · Plot {plot.Plot}");
                    }

                    ImGui.TextColored(Theme.Muted, $"{HousingInfo.Name(plot.District)} · {plot.Size} · {Gil.Short(plot.Price)}");
                    ImGui.SameLine(0, 7 * ImGuiHelpers.GlobalScale);
                    Widgets.BuyerIcons(plot.AllowsPersonal, plot.AllowsFreeCompany, Theme.Muted);
                }

                // The plot name and the line under it only copy the address (Renomaly, 2026-12-11); they don't open details.
                addressHovered = ImGui.IsItemHovered();
                CopyAddressOnClick(plot.District, plot.Ward, plot.Plot);

                if (TagOf(o) is { } tag)
                {
                    var icon = TagIcon(tag.Kind).ToIconString();
                    float iconWidth;
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        iconWidth = ImGui.CalcTextSize(icon).X;
                    }

                    // Only the icon, so it never runs off the card; the legend above names it (Renomaly approved
                    // estatekeeper/plot-tag-legend-concept.png, 2026-12-17).
                    // Centred in a button-wide box at the right edge, so it lines up with the watch star below
                    // (Renomaly, 2026-12-17).
                    var box = ImGui.GetFrameHeight();
                    Widgets.SameLineRight(box);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((box - iconWidth) / 2));
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.TextColored(TagColour(tag), icon);
                    }

                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip($"{tag.Text}\n{tag.Description}");
                    }
                }

                ImGuiHelpers.ScaledDummy(4f);

                // 2 and 3 side by side: chance on the left, competition on the right, a thin rule between.
                // A table keeps each column to its own width, so right-aligned text stays inside it.
                using (var body = ImRaii.Table($"##card-body-{key}", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchSame))
                {
                    if (body)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        DrawCardChance(o, ImGui.GetContentRegionAvail().X - ImGui.GetStyle().CellPadding.X);
                        ImGui.TableNextColumn();
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (6 * ImGuiHelpers.GlobalScale));
                        using (ImRaii.Group())
                        {
                            DrawCardCompetition(o, sort, ImGui.GetContentRegionAvail().X);
                        }
                    }
                }

                // 4. Actions, under a rule. The star sits at the far right. The buttons are centred between the rule and
                // the card's bottom edge (Renomaly, 2026-12-17): 16 px + item spacing above them matches item spacing +
                // the card's padding below. A card shorter than the tallest in its row moves the rule and buttons down
                // to the bottom, so every card's buttons line up; the measured height stays the natural one.
                var actionsStart = ImGui.GetCursorPosY();
                var actionsHeight = cardActionHeights.TryGetValue(key, out var known) ? known : 0;
                var extra = actionsHeight > 0 ? Math.Max(0, ImGui.GetWindowHeight() - (2 * ImGuiHelpers.GlobalScale) - (actionsStart + actionsHeight)) : 0;
                ImGui.SetCursorPosY(actionsStart + extra);
                ImGuiHelpers.ScaledDummy(3f);
                var line = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.Border), 1f);
                ImGuiHelpers.ScaledDummy(16f);
                buttonHovered = DrawCardActions(o, key, shown, now);
                var actionsEnd = ImGui.GetCursorPosY();
                cardActionHeights[key] = actionsEnd - (actionsStart + extra);
                ImGui.SetCursorPosY(actionsEnd - extra);
            }, height: height, width: width);
        }

        // Only the Details button opens the details; a click elsewhere on the card does nothing (Renomaly, 2026-12-12).
        PlotMenu($"card-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label, clickable: false);

        if (pendingDetails is not null && string.Equals(pendingDetails, key, StringComparison.OrdinalIgnoreCase))
        {
            pendingDetails = null;
            Details.Open(plot);
        }

        EndFocus(focused);
    }

    /// <summary>"Estimated chance", the % (a faint ~ when it's a rough estimate), the range bar and "Likely 9–15%".</summary>
    private void DrawCardChance(Opportunity o, float width)
    {
        var plot = o.Plot;
        var outlook = o.Outlook;
        ImGui.TextColored(Theme.Faint, "Estimated chance");
        if (!plot.IsLottery)
        {
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(Theme.Neutral, "First come");
            }

            ImGui.TextColored(Theme.Faint, "No lottery: first buyer wins");
            ChanceBar(null, null, null, width, cardChanceScale);
            return;
        }

        var projected = outlook is { Count.EntriesOpen: true } ? outlook.ProjectedChance : null;
        var chance = projected ?? outlook?.CurrentChance;
        var rough = outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        using (plugin.Fonts.Hero.Push())
        {
            if (rough && chance is not null)
            {
                Widgets.Tilde(Theme.Faint);
                ImGui.SameLine(0, 0);
            }

            ImGui.TextColored(chance is null || o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction, chance is { } c ? OddsFormat.Percent(c) : "—");
        }

        // What the chance assumes about the player's own entries, on every card: one hypothetical entry until they
        // enter, then their real submitted (and planned) entries.
        DrawEntriesAssumption(outlook);

        var low = projected is not null ? outlook!.ProjectedChanceLow : null;
        var high = projected is not null ? outlook!.ProjectedChanceHigh : null;
        ChanceBar(low, high, chance, width, cardChanceScale);
        var range = low is { } l && high is { } h
            ? $"Likely {OddsFormat.Percent(l).TrimEnd('%')}–{OddsFormat.Percent(h)}"
            : chance is not null ? "At the current count" : "No entry count yet";
        ImGui.TextColored(Theme.Muted, range);
        var end = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cardChanceScale * 100:0}%");
        Widgets.SameLineRight(ImGui.CalcTextSize(end).X);
        ImGui.TextColored(Theme.Faint, end);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"Every card's bar runs from 0% to {end}, so bars compare fairly.");
        }
    }

    /// <summary>"1 hypothetical entry", or "✓ 2 submitted entries" / "1 planned entry" once the player has entered or plans to.</summary>
    private static void DrawEntriesAssumption(PlotOutlook? outlook)
    {
        static string Of(int n, string kind) => n == 1 ? $"1 {kind} entry" : $"{n} {kind} entries";
        if (outlook is null || outlook.Hypothetical)
        {
            ImGui.TextColored(Theme.Faint, "With 1 hypothetical entry");
            return;
        }

        var yours = outlook.Yours;
        if (yours.Submitted > 0)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Good, FontAwesomeIcon.CheckCircle.ToIconString());
            }

            ImGui.SameLine(0, 4 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(Theme.Good, Of(yours.Submitted, "submitted"));
            if (yours.Planned > 0)
            {
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Muted, $" · {yours.Planned} planned");
            }

            return;
        }

        ImGui.TextColored(Theme.Accent, "With " + Of(yours.Planned, "planned"));
    }

    /// <summary>A track from 0 to the list's shared top with the forecast range shaded and a dot at the estimate.</summary>
    private static void ChanceBar(double? low, double? high, double? chance, float width, double top)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var height = 6 * scale;
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0, 2 * scale);
        var draw = ImGui.GetWindowDrawList();
        float X(double p) => pos.X + (float)(Math.Clamp(p / top, 0, 1) * width);

        draw.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(Theme.Surface3), height / 2);
        var step = top <= 0.2 ? 0.05 : top <= 0.5 ? 0.1 : 0.25;
        for (var tick = step; tick < top - 0.001; tick += step)
        {
            var x = X(tick);
            draw.AddLine(new Vector2(x, pos.Y + (1.5f * scale)), new Vector2(x, pos.Y + height - (1.5f * scale)), ImGui.GetColorU32(Theme.WithAlpha(Theme.Faint, 0.5f)), 1f);
        }

        if (low is { } l && high is { } h)
        {
            var from = X(l);
            var to = Math.Max(X(h), from + height);
            draw.AddRectFilled(new Vector2(from, pos.Y), new Vector2(to, pos.Y + height), ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.45f)), height / 2);
        }

        if (chance is { } c)
        {
            var x = Math.Clamp(X(c), pos.X + (height / 2), pos.X + width - (height / 2));
            draw.AddCircleFilled(new Vector2(x, pos.Y + (height / 2)), height * 0.85f, ImGui.GetColorU32(Theme.Accent));
        }

        ImGui.Dummy(new Vector2(width, height + (4 * scale)));
    }

    /// <summary>"Competition": the entries, the scan age on its own line, then one line against the typical count.</summary>
    private void DrawCardCompetition(Opportunity o, PlotSort sort, float width)
    {
        var plot = o.Plot;
        var outlook = o.Outlook;
        ImGui.TextColored(Theme.Faint, "Competition");
        var reported = plot.IsLottery ? outlook?.Count.Reported : null;
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(reported is null ? Theme.Neutral : Theme.Text, reported is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "—");
        }

        ImGui.SameLine();
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight() - (2 * ImGuiHelpers.GlobalScale)));
        ImGui.TextColored(Theme.Muted, reported == 1 ? "entry" : "entries");

        // Scan age on its own line: amber when stale, red after a day.
        if (reported is not null && outlook?.CountAge is { } age)
        {
            var colour = age > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted;
            ClockAge(ShortAge(age), colour);
        }
        else if (plot.IsLottery && o.Status is { InCurrentLottery: false, ObservedAt: { } seen })
        {
            // Inferred status: when PaissaDB last saw the plot, so the player can judge how old the evidence is.
            ClockAge(LastSeenAge(plot) ?? "last " + ShortAge(DateTimeOffset.UtcNow - seen), Theme.Caution);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"PaissaDB last saw this plot {OddsFormat.Ago(DateTimeOffset.UtcNow - seen)}.");
            }
        }
        else
        {
            ImGui.TextColored(Theme.Faint, plot.IsLottery ? "Not scanned yet" : "First come, first served");
        }

        // One line, always there, so every card is the same height.
        var (text, tone) = CompetitionLine(o, sort);
        var clipped = text;
        if (ImGui.CalcTextSize(text).X > width)
        {
            var cut = text;
            while (cut.Length > 1 && ImGui.CalcTextSize(cut + "…").X > width)
            {
                cut = cut[..^1];
            }

            clipped = cut.TrimEnd() + "…";
        }

        ImGui.TextColored(tone, clipped);
        if (ImGui.IsItemHovered() && CompetitionHelp(o) is { } help)
        {
            Widgets.Tooltip((clipped != text ? text + "\n\n" : string.Empty) + help);
        }
    }

    /// <summary>What the typical-competition line compares, with the expected final count it doesn't show.</summary>
    private static string? CompetitionHelp(Opportunity o)
    {
        if (o.Outlook is null && o.Plot.IsLottery && o.Status is { } status)
        {
            return status.Explanation;
        }

        if (o.Outlook is not { OthersAtClose.History: { Confidence: >= 0.3 } history } outlook)
        {
            return null;
        }

        var usual = (int)Math.Round(history.Typical);
        return outlook.Count.EntriesOpen
            ? outlook.OthersAtClose?.Likely is { } likely
                ? $"Compares the expected count when entries close (about {likely}) with this plot's usual final count (about {usual}), not today's count."
                : $"This plot usually ends with about {usual} entries."
            : $"Compares this lottery's final count with this plot's usual final count (about {usual}).";
    }

    /// <summary>The competition line when there isn't enough history to compare with.</summary>
    private const string LimitedHistory = "Limited history";

    /// <summary>How this lottery compares with the plot's usual count, or the relocation summary when sorting by it.</summary>
    private static (string Text, Vector4 Tone) CompetitionLine(Opportunity o, PlotSort sort)
    {
        if (sort == PlotSort.Relocation && o.Relocation is { } move)
        {
            return ($"{move.Describe(o.Plot.Size)} · about {Gil.Short(o.Budget.Cost)}", Theme.Muted);
        }

        var outlook = o.Outlook;
        if (!o.Plot.IsLottery || outlook is null)
        {
            return (o.Reason, ToneColour(o.Tone));
        }

        if (outlook.OthersAtClose?.History is not { Confidence: >= 0.3 } history)
        {
            return (LimitedHistory, Theme.Faint);
        }

        // Final against final: the projected count at the close (or the closed count) against the usual final count.
        // A half-way count is never compared with a finished one.
        var usual = (int)Math.Round(history.Typical);
        double? expected = outlook.Count.EntriesOpen ? outlook.OthersAtClose?.Likely : outlook.Count.Reported;
        if (expected is not { } final || usual <= 0)
        {
            return ($"Usually {usual} entries", Theme.Muted);
        }

        // Short enough for a Browse card's Competition column even with a three-digit count. No "~": it sits high beside the number.
        var ratio = final / usual;
        return ratio < 0.8 ? ($"Quieter than usual ({usual})", Theme.Good)
            : ratio > 1.25 ? ($"Busier than usual ({usual})", Theme.Caution)
            : ($"About usual ({usual})", Theme.Muted);
    }

    /// <summary>Details (accent while open), Simulate, Travel and the watch star. Returns true while one is hovered.</summary>
    private bool DrawCardActions(Opportunity o, string key, bool shown, DateTimeOffset now)
    {
        var plot = o.Plot;
        var outlook = o.Outlook;
        var hovered = false;

        // Buttons run along one line and wrap when a large font leaves too little room, keeping space for the star.
        void Next(FontAwesomeIcon icon, string text)
        {
            ImGui.SameLine();
            var needed = ImGuiComponents.GetIconButtonWithTextWidth(icon, text) + ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight();
            if (ImGui.GetCursorPosX() + needed > ImGui.GetWindowContentRegionMax().X)
            {
                ImGui.NewLine();
            }
        }

        // Every plot has details: plots without an outlook show their status, explanation and last sighting there.
        if (shown)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, Theme.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.AccentHover);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ListAlt, $"Details##card-details-{key}"))
        {
            Details.Toggle(plot);
        }

        if (shown)
        {
            ImGui.PopStyleColor(3);
        }

        hovered |= ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);

        if (outlook is { Count.EntriesOpen: true })
        {
            Next(FontAwesomeIcon.ChartLine, "Simulate");
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ChartLine, $"Simulate##card-sim-{key}"))
            {
                OpenSimulator(plot, outlook, o, OpportunitiesOf(plot.World, now));
            }

            hovered |= ImGui.IsItemHovered();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Try what-ifs: more of your entries, a late rush, or spreading your entries over several plots.");
            }
        }

        // Map toggles (Renomaly, 2026-12-11): accent while the map shows this plot, and a second click closes it.
        Next(FontAwesomeIcon.MapMarkedAlt, "Map");
        var mapShown = PlotMap.IsShowing(plot.District, plot.Plot);
        if (mapShown)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, Theme.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.AccentHover);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.MapMarkedAlt, $"Map##card-map-{key}"))
        {
            PlotMap.Toggle(plot.District, plot.Plot);
        }

        if (mapShown)
        {
            ImGui.PopStyleColor(3);
        }

        hovered |= ImGui.IsItemHovered();
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(mapShown ? "Close the map." : "Open the game's map of the district with a flag on this plot.");
        }

        if (LifestreamTravel.IsAvailable)
        {
            var busy = LifestreamTravel.Travelling;
            Next(busy ? FontAwesomeIcon.Stop : FontAwesomeIcon.MapMarkerAlt, busy ? "Stop" : "Travel");
            if (ImGuiComponents.IconButtonWithText(busy ? FontAwesomeIcon.Stop : FontAwesomeIcon.MapMarkerAlt, (busy ? "Stop" : "Travel") + $"##card-travel-{key}"))
            {
                if (busy)
                {
                    LifestreamTravel.Abort();
                }
                else if (LifestreamTravel.GoTo(plot.World, plot.District, plot.Ward, plot.Plot))
                {
                    Plugin.ChatGui.Print($"Travelling to {plot.Label}, {plot.World}{LifestreamTravel.How}.", "EstateKeeper");
                }
            }

            hovered |= ImGui.IsItemHovered();
        }

        Widgets.SameLineRight(ImGui.GetFrameHeight());
        var watched = plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, watched is null ? Theme.Faint : Theme.Accent);
        if (Widgets.IconButton($"##card-star-{key}", FontAwesomeIcon.Star))
        {
            if (watched is null)
            {
                plugin.Store.Watchlist.Add(plot.World, ToPlacard(plot), now);
            }
            else
            {
                plugin.Store.Watchlist.Remove(watched.Id);
            }

            plugin.Store.Save();
        }

        ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered())
        {
            hovered = true;
            Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
        }

        return hovered;
    }

    /// <summary>Below this width, Split view keeps the table and opens details in their own window.</summary>
    private const float SplitMinWidth = 760f;

    // The plot selected in Split view, by its key.
    private string? selectedPlot;

    /// <summary>
    /// Split view: compact plot rows on the left, and the selected plot's details on the right, so
    /// choosing a plot never pushes the others down the page.
    /// </summary>
    private void DrawPlotSplit(string world, List<Opportunity> shown, DateTimeOffset? baseline, DateTimeOffset now, Action footer)
    {
        var scale = ImGuiHelpers.GlobalScale;

        // A plot navigated to, else the one already chosen, else the first in the list.
        if (pendingDetails is not null && shown.FirstOrDefault(o => string.Equals(PlotKey(o.Plot), pendingDetails, StringComparison.OrdinalIgnoreCase)) is { } wanted)
        {
            pendingDetails = null;
            selectedPlot = PlotKey(wanted.Plot);
            panelSimulating = false;
        }

        var selected = shown.FirstOrDefault(o => PlotKey(o.Plot) == selectedPlot) ?? shown[0];
        if (PlotKey(selected.Plot) != selectedPlot)
        {
            selectedPlot = PlotKey(selected.Plot);
            panelSimulating = false;
        }

        var height = Math.Max(ImGui.GetContentRegionAvail().Y, 360 * scale);
        var listWidth = Math.Clamp(ImGui.GetContentRegionAvail().X * 0.45f, ImGui.GetFontSize() * 26, ImGui.GetContentRegionAvail().X * 0.6f);
        using (var list = ImRaii.Child($"##plots-split-list-{world}", new Vector2(listWidth, height), false))
        {
            if (list)
            {
                foreach (var o in shown)
                {
                    if (DrawSplitRow(o, ReferenceEquals(o, selected), baseline is { } seen && o.Plot.FirstSeen > seen, now))
                    {
                        selectedPlot = PlotKey(o.Plot);
                        panelSimulating = false;
                    }
                }

                ImGuiHelpers.ScaledDummy(2f);
                footer();
            }
        }

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Surface);
        using (var panel = ImRaii.Child($"##plots-split-details-{world}", new Vector2(-1, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            ImGui.PopStyleColor();
            if (panel)
            {
                var current = shown.FirstOrDefault(o => PlotKey(o.Plot) == selectedPlot) ?? selected;
                DrawSidePanel(current, now);
            }
        }
    }

    /// <summary>The selected plot's details, or its entry simulator after Simulate entries.</summary>
    private void DrawSidePanel(Opportunity o, DateTimeOffset now)
    {
        if (o.Outlook is not { } outlook)
        {
            if (plugin.Store.PredictionsReady)
            {
                DrawPlotDetails(o.Plot, null, now, o, scope: "side:");
            }
            else
            {
                ImGui.TextColored(Theme.Faint, PredictionsLoadingText);
            }

            return;
        }

        if (panelSimulating && plugin.Simulator.Shows(o.Plot))
        {
            if (BackLink("##panel-back"))
            {
                panelSimulating = false;
            }

            ImGuiHelpers.ScaledDummy(4f);
            plugin.Simulator.Draw();
            return;
        }

        panelSimulating = false;
        DrawPlotDetails(o.Plot, outlook, now, o, scope: "side:");
    }

    /// <summary>"← Back to plot", in the accent colour. Returns true when clicked.</summary>
    private static bool BackLink(string id)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Accent, FontAwesomeIcon.ArrowLeft.ToIconString());
        }

        var clicked = ImGui.IsItemClicked();
        var hovered = ImGui.IsItemHovered();
        ImGui.SameLine();
        ImGui.TextColored(Theme.Accent, "Back to plot");
        clicked |= ImGui.IsItemClicked();
        if (hovered || ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clicked;
    }

    /// <summary>
    /// One plot in the split layout's list, two lines: where it is (district only when the list mixes districts), tag
    /// and chance; then size, price and entry count with the scan age on the right. The selected one is highlighted. Returns true when clicked.
    /// </summary>
    /// <param name="showDistrict">Overrides whether line 2 starts with the district (default: when the list mixes them).</param>
    /// <param name="copyName">Clicking "Ward · Plot" copies the address instead of counting as a row click.</param>
    private bool DrawSplitRow(Opportunity o, bool selected, bool isNew, DateTimeOffset now, bool? showDistrict = null, bool copyName = false)
    {
        // Renomaly's approved concept (2026-12-11): two lines in three fixed columns, so a glance down the list reads
        // entries and scan age in one column and the chance in the next.
        var plot = o.Plot;
        var key = PlotKey(plot);
        var scale = ImGuiHelpers.GlobalScale;
        var font = ImGui.GetFontSize();
        var pad = new Vector2(10, 7) * scale;
        var line = ImGui.GetTextLineHeight() + (3 * scale);
        var width = ImGui.GetContentRegionAvail().X;
        var size = new Vector2(width, (line * 2) + (pad.Y * 2));
        var start = ImGui.GetCursorScreenPos();
        var focused = BeginFocus(key);

        // The selectable takes the clicks; the row behind it and the text over it are drawn by hand.
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0, 0, 0, 0));
        var clicked = ImGui.Selectable($"##split-row-{key}", selected, ImGuiSelectableFlags.AllowItemOverlap, size);
        ImGui.PopStyleColor(3);
        var hovered = ImGui.IsItemHovered();
        PlotMenu($"split-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        var after = ImGui.GetCursorPos();

        var draw = ImGui.GetWindowDrawList();
        var background = selected ? Theme.Surface2 : hovered ? Theme.Surface2 : Theme.Surface;
        draw.AddRectFilled(start, start + size, ImGui.GetColorU32(background), 6 * scale);
        if (selected)
        {
            draw.AddRectFilled(start, start + new Vector2(3 * scale, size.Y), ImGui.GetColorU32(Theme.Accent), 2 * scale);
        }

        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f);
        var outlook = o.Outlook;

        // Fixed columns, in font sizes: chance on the right, entries and scan age before it, the plot on the left.
        var right = start.X + width - pad.X;
        var chanceRight = right;
        var entriesRight = right - (font * 6.6f);
        var y1 = start.Y + pad.Y;
        var y2 = y1 + line;
        void TextAt(float x, float y, Vector4 colour, string text) => draw.AddText(new Vector2(x, y), ImGui.GetColorU32(colour), text);
        void RightAt(float x, float y, Vector4 colour, string text) => TextAt(x - ImGui.CalcTextSize(text).X, y, colour, text);

        // Left: district icon, "Ward 11 · Plot 26" and the tag; then district (when the list mixes them), size, price.
        var iconSize = 24 * scale;
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad.X, start.Y + ((size.Y - iconSize) / 2)));
        Widgets.DistrictIcon(plot.District);
        var x = start.X + pad.X + iconSize + (8 * scale);
        var leftLimit = entriesRight - (font * 6.2f);
        var name = $"Ward {plot.Ward} · Plot {plot.Plot}";
        TextAt(x, y1, Theme.Text, name);
        var nameHovered = false;
        if (copyName)
        {
            var nameMin = new Vector2(x, y1);
            nameHovered = ImGui.IsMouseHoveringRect(nameMin, nameMin + ImGui.CalcTextSize(name)) && ImGui.IsWindowHovered();
            if (nameHovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Click to copy the address.");
                if (RowClick())
                {
                    CopyAddress(plot.District, plot.Ward, plot.Plot);
                }
            }
        }

        if (TagOf(o) is { } tag)
        {
            var tagX = x + ImGui.CalcTextSize(name).X + (8 * scale);
            var icon = TagIcon(tag.Kind).ToIconString();
            float iconWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                iconWidth = ImGui.CalcTextSize(icon).X;
            }

            // Only when it fits before the entries column; the hover names it otherwise.
            if (tagX + iconWidth + (4 * scale) + ImGui.CalcTextSize(tag.Text).X < leftLimit)
            {
                ImGui.SetCursorScreenPos(new Vector2(tagX, y1));
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(TagColour(tag), icon);
                }

                TextAt(tagX + iconWidth + (4 * scale), y1, TagColour(tag), tag.Text);
            }
        }

        var where = (showDistrict ?? listDistrict is null ? HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal) + " · " : string.Empty)
            + $"{plot.Size} · {Gil.Short(plot.Price)}";
        TextAt(x, y2, Theme.Muted, where);
        Widgets.DrawBuyerIcons(new Vector2(x + ImGui.CalcTextSize(where).X + (7 * ImGuiHelpers.GlobalScale), y2), plot.AllowsPersonal, plot.AllowsFreeCompany, Theme.Muted);

        // Middle: "8 entries" (the number bright), then the scan age with the back-arrow clock.
        if (!plot.IsLottery)
        {
            RightAt(entriesRight, y1, Theme.Muted, "First come");
            RightAt(entriesRight, y2, Theme.Faint, "No lottery");
        }
        else if (outlook?.Count.Reported is { } n)
        {
            var word = n == 1 ? " entry" : " entries";
            var number = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var wordX = entriesRight - ImGui.CalcTextSize(word).X;
            TextAt(wordX, y1, Theme.Muted, word);
            RightAt(wordX, y1, Theme.Text, number);
            if (outlook.CountAge is { } a)
            {
                var age = ShortAge(a);
                var colour = a > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted;
                ImGui.SetCursorScreenPos(new Vector2(entriesRight - ClockAgeWidth(age), y2));
                ClockAge(age, colour);
            }
        }
        else if (plugin.Store.Status(plot, DateTimeOffset.UtcNow) is { InCurrentLottery: false } status)
        {
            // Not in this lottery (unconfirmed, expected or next cycle): the same status words as the card and details,
            // and when PaissaDB last saw it.
            RightAt(entriesRight, y1, status.Status == PlotAvailabilityStatus.AwaitingConfirmation ? Theme.Caution : Theme.Muted, status.Label);
            if (LastSeenAge(plot) is { } lastSeen)
            {
                ImGui.SetCursorScreenPos(new Vector2(entriesRight - ClockAgeWidth(lastSeen), y2));
                ClockAge(lastSeen, Theme.Caution);
            }
        }
        else
        {
            RightAt(entriesRight, y1, Theme.Faint, "No count yet");
            RightAt(entriesRight, y2, Theme.Faint, "Not scanned");
        }

        // Right: the estimated chance (a faint ~ when rough), then its likely range.
        var projected = outlook is { Count.EntriesOpen: true } ? outlook.ProjectedChance : null;
        var chance = !plot.IsLottery ? null : projected ?? outlook?.CurrentChance;
        var chanceText = chance is { } c ? OddsFormat.Percent(c) : "—";
        var rough = chance is not null && outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        var chanceX = chanceRight - ImGui.CalcTextSize(chanceText).X;
        TextAt(chanceX, y1, chance is null || o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction, chanceText);
        if (rough)
        {
            Widgets.DrawTilde(new Vector2(chanceX - Widgets.TildeWidth(), y1), Theme.Faint);
        }

        if (projected is not null && outlook!.ProjectedChanceLow is { } low && outlook.ProjectedChanceHigh is { } high)
        {
            RightAt(chanceRight, y2, Theme.Faint, $"Likely {OddsFormat.Percent(low).TrimEnd('%')}–{OddsFormat.Percent(high)}");
        }

        ImGui.SetCursorPos(after);
        ImGuiHelpers.ScaledDummy(1f);
        EndFocus(focused);
        return clicked && !nameHovered;
    }

    /// <summary>A small "history" clock (with a backwards arrow, so it reads as past, not a countdown) and a scan age, such as "25m" or "scanned 2 hours ago", in one colour.</summary>
    private static void ClockAge(string text, Vector4 colour, bool rightAlign = false)
    {
        if (rightAlign)
        {
            var offset = ImGui.GetContentRegionAvail().X - ClockAgeWidth(text);
            if (offset > 0)
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
            }
        }

        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(colour, FontAwesomeIcon.History.ToIconString());
        }

        ImGui.SameLine(0, 4 * ImGuiHelpers.GlobalScale);
        ImGui.TextColored(colour, text);
    }

    private static float ClockAgeWidth(string text)
    {
        float icon;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            icon = ImGui.CalcTextSize(FontAwesomeIcon.History.ToIconString()).X;
        }

        return icon + (4 * ImGuiHelpers.GlobalScale) + ImGui.CalcTextSize(text).X;
    }

    /// <summary>Text pushed to the right edge of the current column.</summary>
    private static void RightText(string text, Vector4 colour)
    {
        var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        if (offset > 0)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
        }

        ImGui.TextColored(colour, text);
    }

    /// <summary>"25m ago", "9h ago", "3d ago": always says "ago", so it can't be read as time left.</summary>
    /// <summary>
    /// "last 3d ago" for a lottery plot that isn't in the current lottery (unconfirmed, expected or next cycle), from
    /// when PaissaDB last saw it; null otherwise. Every list uses it, so an unconfirmed plot never reads "Not scanned" in one place and
    /// "Unconfirmed" in another.
    /// </summary>
    private string? LastSeenAge(LivePlot plot)
    {
        var now = DateTimeOffset.UtcNow;
        return plot.IsLottery && plugin.Store.Status(plot, now) is { InCurrentLottery: false, ObservedAt: { } seen } ? "last " + ShortAge(now - seen) : null;
    }

    private static string ShortAge(TimeSpan age) =>
        age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes)}m ago"
        : age.TotalDays < 1 ? $"{(int)age.TotalHours}h ago"
        : $"{(int)age.TotalDays}d ago";

    /// <summary>The plot's one tag, in priority order (Renomaly 2026-12-11). Favourites on the watchlist count as dream plots.</summary>
    private PlotTag? TagOf(Opportunity o) =>
        PlotTags.Pick(
            o,
            plugin.Store.Watchlist.Find(o.Plot.World, ToPlacard(o.Plot))?.Want == Core.Watchlist.PlotWant.Favourite,
            MustHavesOf(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot).Missing.FirstOrDefault()?.Name);

    private static readonly Vector4 DreamPink = new(0xF0 / 255f, 0x8F / 255f, 0xB0 / 255f, 1f);

    private static Vector4 TagColour(PlotTag tag) => tag.Kind switch
    {
        PlotTagKind.EntrySubmitted or PlotTagKind.LowCompetition => Theme.Good,
        PlotTagKind.DreamPlot => DreamPink,
        PlotTagKind.MatchesGoal => Theme.Accent,
        PlotTagKind.CantBuy or PlotTagKind.MissingMustHave => Theme.Bad,
        _ => Theme.Caution,
    };

    private static FontAwesomeIcon TagIcon(PlotTagKind kind) => kind switch
    {
        PlotTagKind.EntrySubmitted => FontAwesomeIcon.CheckCircle,
        PlotTagKind.DreamPlot => FontAwesomeIcon.Heart,
        PlotTagKind.MatchesGoal => FontAwesomeIcon.Bullseye,
        PlotTagKind.LowCompetition => FontAwesomeIcon.ArrowTrendDown,
        PlotTagKind.HighDemand => FontAwesomeIcon.ArrowTrendUp,
        PlotTagKind.CantBuy => FontAwesomeIcon.Ban,
        PlotTagKind.MissingMustHave => FontAwesomeIcon.TimesCircle,
        _ => FontAwesomeIcon.ExclamationTriangle,
    };

    /// <summary>The "Why this plot" part of the details card: eligibility, budget and the explanations.</summary>
    private static (string Text, Vector4 Colour) EligibilityText(EligibilityStatus status) => status switch
    {
        EligibilityStatus.Eligible => ("Eligible to enter", Theme.Entry),
        EligibilityStatus.Ineligible => ("Not for your characters", Theme.Danger),
        _ => ("Eligibility unknown", Theme.Results),
    };

    private static (string Text, Vector4 Colour) BudgetText(BudgetFit fit) => fit switch
    {
        { Fits: true } b => ($"Within budget ({Gil.Short(b.Available ?? 0)} available)", Theme.Entry),
        { Fits: false } b => ($"Over budget ({Gil.Short(b.Available ?? 0)} available)", Theme.Bad),
        _ => ("Gil not known yet", Theme.Muted),
    };

    private static string BudgetTip(BudgetFit fit) => fit.Fits is null
        ? "Log in with your characters (and set a housing goal) so EstateKeeper can compare prices with your gil."
        : $"Compared with the gil for {fit.Source}. Lottery deposits you've already placed aren't counted as spendable.";
}
