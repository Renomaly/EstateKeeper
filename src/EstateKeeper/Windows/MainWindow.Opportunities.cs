using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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
    private readonly Dictionary<string, (DateTimeOffset At, DateTimeOffset Fetched, IReadOnlyList<Opportunity> List)> opportunityCache = new(StringComparer.OrdinalIgnoreCase);
    private bool showPlotFilter;
    private bool plotsWorldTabSynced;

    // The Plots tab's page: 0 Browse plots, 1 Watchlist, 2 Compare. Navigation sets the pending page for one frame.
    private int plotsSection;

    /// <summary>The Browse plots layout last picked. Older settings that chose Cards keep them; everyone else starts on the compact table.</summary>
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

        if (opportunityCache.TryGetValue(world, out var cached) && cached.Fetched == data.FetchedAt && now - cached.At < TimeSpan.FromSeconds(20))
        {
            return cached.List;
        }

        var list = plugin.Store.Opportunities(world, now, plugin.Store.Profile(), live => OutlookOf(live, now));
        opportunityCache[world] = (now, data.FetchedAt, list);
        return list;
    }

    /// <summary>Gets the opportunity for one live plot, if its world has been loaded.</summary>
    private Opportunity? OpportunityOf(LivePlot live, DateTimeOffset now) =>
        OpportunitiesOf(live.World, now).FirstOrDefault(o => ReferenceEquals(o.Plot, live) || o.Plot.IsAt(live.World, live.District, live.Ward, live.Plot));

    private void DrawOpportunities(DateTimeOffset now)
    {
        var filter = plugin.Store.Data.PlotFilter;
        var worlds = plugin.Configuration.WatchedWorlds;

        // The filter summary line, like "FC · Medium · Best projected odds". Click it to change the filter.
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(showPlotFilter ? Theme.Accent : Theme.Muted, FontAwesomeIcon.Filter.ToIconString());
        }

        var clicked = ImGui.IsItemClicked();
        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, Opportunities.FilterSummary(filter));
        clicked |= ImGui.IsItemClicked();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip((showPlotFilter ? "Hide" : "Change") + " filters and sorting.\n\n" + Opportunities.SortHelp(filter.Sort));
        }

        if (clicked)
        {
            showPlotFilter = !showPlotFilter;
        }

        // Table, List or Split, on the right of the filter line. The last pick is remembered.
        var modes = new (PlotsView View, string Label, string Tip)[]
        {
            (PlotsView.Table, "Table", "Compact table: the most plots at a glance."),
            (PlotsView.Comfortable, "List", "Comfortable list: plot cards, two per row."),
            (PlotsView.Split, "Split", "Split view: the plot list with the selected plot's details beside it. Needs a wider window; narrower ones show the table."),
        };
        var toggleWidth = modes.Sum(m => ImGui.CalcTextSize(m.Label).X + (ImGui.GetStyle().FramePadding.X * 2)) + (ImGui.GetStyle().ItemSpacing.X * (modes.Length - 1));
        Widgets.SameLineRight(toggleWidth);
        var view = CurrentPlotsView;
        for (var m = 0; m < modes.Length; m++)
        {
            if (m > 0)
            {
                ImGui.SameLine();
            }

            if (Chip($"{modes[m].Label}##plots-view-{m}", view == modes[m].View) && view != modes[m].View)
            {
                plugin.Configuration.PlotsView = modes[m].View;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(modes[m].Tip);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        if (DrawQuickFilters(filter))
        {
            plugin.Store.Save();
        }

        if (showPlotFilter)
        {
            ImGuiHelpers.ScaledDummy(2f);
            DrawGoalShortcuts(filter);
            if (DrawPlotFilter(filter))
            {
                plugin.Store.Save();
            }
        }

        ImGuiHelpers.ScaledDummy(4f);
        DrawEntriesClosedNotice(now);

        // One watched world at a time: a tab per world when there are several.
        var shownWorlds = worlds;
        if (worlds.Count > 1)
        {
            var selected = worlds.FirstOrDefault(w => w.Equals(plugin.Configuration.PlotsWorld, StringComparison.OrdinalIgnoreCase)) ?? worlds[0];
            using (var bar = ImRaii.TabBar("##plots-worlds"))
            {
                if (bar)
                {
                    var chosen = selected;
                    foreach (var world in worlds)
                    {
                        var count = plugin.Store.LiveWorld(world) is not null ? OpportunitiesOf(world, now).Count(o => filter.Matches(o.Plot)) : 0;
                        // The saved world is selected once when the tab first draws; after that ImGui keeps the choice.
                        var flags = !plotsWorldTabSynced && world.Equals(selected, StringComparison.OrdinalIgnoreCase) ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                        if (ImGui.BeginTabItem($"{world} ({count})##plots-world-{world}", flags))
                        {
                            chosen = world;
                            ImGui.EndTabItem();
                        }
                    }

                    var syncing = !plotsWorldTabSynced;
                    plotsWorldTabSynced = true;
                    if (!syncing && !chosen.Equals(selected, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = chosen;
                        plugin.Configuration.PlotsWorld = chosen;
                        plugin.SaveConfiguration();
                    }
                }
            }

            shownWorlds = [selected];
        }

        var any = false;
        foreach (var world in shownWorlds)
        {
            var data = plugin.Store.LiveWorld(world);
            if (data is null)
            {
                Widgets.Hint($"{world}: waiting for PaissaDB…");
                continue;
            }

            viewedBaseline.TryGetValue(world, out var baseline);
            var all = OpportunitiesOf(world, now);
            var matching = all.Where(o => filter.Matches(o.Plot)).ToList();
            var cantBuy = matching.Count(o => o.Eligibility.Status == EligibilityStatus.Ineligible);
            var overBudget = filter.Sort == PlotSort.BestOddsInBudget ? matching.Count(o => o.Budget.Fits == false && o.Eligibility.Status != EligibilityStatus.Ineligible) : 0;
            var shown = Opportunities.Order(
                    matching.Where(o => (showUnbuyable || o.Eligibility.Status != EligibilityStatus.Ineligible) && (filter.Sort != PlotSort.BestOddsInBudget || o.Budget.Fits != false)),
                    filter.Sort)
                .ToList();

            // The Title font (Trump Gothic) has no middle dot, so headings use plain words.
            using (plugin.Fonts.Title.Push())
            {
                ImGui.TextColored(Theme.Text, $"Housing opportunities on {world}");
            }

            DrawConnectionStatus();

            ImGui.TextColored(Theme.Faint, $"{shown.Count} of {data.Plots.Count} open plots · ranked by {Opportunities.SortName(filter.Sort).ToLowerInvariant()} · last change {AlertMessages.Ago(now - data.FetchedAt)}");
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(Opportunities.SortHelp(filter.Sort) + "\n\nClick a plot for details. "
                    + (LifestreamTravel.IsAvailable ? "Right-click to travel there." : "Right-click to copy its address."));
            }

            if (filter.Sort == PlotSort.Relocation && !shown.Any(o => o.Relocation is not null))
            {
                Widgets.Hint("No relocation targets. Set a housing goal to replace one of your houses (Planner > Goals & budgets), or add a relocation plan.");
            }

            ImGuiHelpers.ScaledDummy(2f);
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

            if (shown.Count > 0)
            {
                any = true;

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
                    DrawOpportunityCards(world, shown, baseline, filter.Sort, now);
                }
                else if (mode == PlotsView.Split && ImGui.GetContentRegionAvail().X >= SplitMinWidth * ImGuiHelpers.GlobalScale)
                {
                    // Split view with room to spare: the list on the left, the selected plot's details beside it.
                    // A narrow window falls back to the table.
                    DrawPlotSplit(world, shown, baseline, now, Footer);
                    continue;
                }
                else
                {
                    DrawOpportunityTable(world, shown, baseline, filter.Sort, now);
                }
            }

            Footer();

            ImGuiHelpers.ScaledDummy(6f);
        }

        if (!any && worlds.Count > 0)
        {
            Widgets.Hint("No open plots match your filter right now.");
        }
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
                : $"{live.Status}. Settings > Live data can reconnect.");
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

    /// <summary>"Show plots for" buttons: housing goals already say what the player is after.</summary>
    private void DrawGoalShortcuts(PlotFilter filter)
    {
        var goals = plugin.Store.Data.Budgets.Where(g => g.IsHouse && g.IsActive).ToList();
        if (goals.Count == 0)
        {
            return;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Show plots for:");
        foreach (var goal in goals)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"{goal.Name}##goal-filter-{goal.Id}"))
            {
                HousingGoals.Apply(goal, filter);
                plugin.Store.Save();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"{goal.Size} · {HousingGoals.Describe(goal)} · up to {Gil.Short(goal.GoalGil)}");
            }
        }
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
        var scale = ImGuiHelpers.GlobalScale;
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.SizingFixedFit;
        using var table = ImRaii.Table($"##plots-table-{world}", 7, flags);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Size", ImGuiTableColumnFlags.WidthFixed, 44 * scale);
        ImGui.TableSetupColumn("Price", ImGuiTableColumnFlags.WidthFixed, 56 * scale);
        ImGui.TableSetupColumn("Entries", ImGuiTableColumnFlags.WidthFixed, 56 * scale);
        ImGui.TableSetupColumn("Chance", ImGuiTableColumnFlags.WidthFixed, 72 * scale);
        ImGui.TableSetupColumn("Scanned", ImGuiTableColumnFlags.WidthFixed, 84 * scale);
        ImGui.TableSetupColumn("##star", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());

        // Header: small muted labels, numbers right-aligned like their columns.
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Faint, "Plot");
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Faint, "Size");
        string[] numeric = ["Price", "Entries", "Chance", "Scanned"];
        foreach (var label in numeric)
        {
            ImGui.TableNextColumn();
            RightText(label, Theme.Faint);
            if (label == "Chance" && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(PlotOutlook.AssumptionIsObvious
                    ? "Your estimated chance of winning when entries close."
                    : "Your estimated chance of winning when entries close, if you enter once.");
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
        var rowHeight = ImGui.GetFrameHeight();
        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowHeight);
        ImGui.TableNextColumn();

        // Scroll to a plot that was navigated to, and keep it selected while it's highlighted.
        var focused = BeginFocus(key) is not null;
        using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f);

        // The whole row is one clickable selectable; the star on the right still takes its own clicks.
        var selected = focused || (o.Outlook is not null && Details.Shows(plot));
        var clicked = ImGui.Selectable($"##plot-row-{key}", selected, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, rowHeight));
        var hovered = ImGui.IsItemHovered();
        PlotMenu($"opp-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        ImGui.SameLine(0, 0);
        ImGui.AlignTextToFramePadding();
        if (listDistrict is null)
        {
            Widgets.DistrictIcon(plot.District);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, HousingInfo.Name(plot.District));
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, $"W{plot.Ward} P{plot.Plot}");
        }
        else
        {
            ImGui.TextColored(Theme.Text, $"Ward {plot.Ward} · Plot {plot.Plot}");
        }
        if (o.Badge is { } badge)
        {
            ImGui.SameLine();
            ImGui.TextColored(badge.Tone == OpportunityTone.Neutral ? Theme.Accent : ToneColour(badge.Tone), BadgeShort(badge.Text));
        }
        else if (isNew)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Accent, "New");
        }

        // Size.
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, plot.Size switch { PlotSize.Small => "S", PlotSize.Medium => "M", _ => "L" });

        // Price.
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        RightText(Gil.Short(plot.Price), Theme.Text);

        // Entries: the count, or a dash when nobody has scanned it.
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        var outlook = o.Outlook;
        RightText(plot.IsLottery && outlook?.Count.Reported is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "—", Theme.Text);

        // Chance: the likely estimate in the prediction colour, a small warning first when confidence is low.
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        var shaky = outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        var chance = !plot.IsLottery ? "FCFS"
            : outlook?.ProjectedChance is { } c && outlook.Count.EntriesOpen ? OddsFormat.Percent(c)
            : outlook?.CurrentChance is { } current ? OddsFormat.Percent(current)
            : "—";
        var chanceColour = !plot.IsLottery || o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction;
        if (shaky)
        {
            // Low confidence isn't a problem, just a rough estimate: a quiet "~" before the chance.
            var tilde = "~";
            var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(tilde + chance).X;
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, offset));
            ImGui.TextColored(Theme.Faint, tilde);
            ImGui.SameLine(0, 0);
            ImGui.TextColored(chanceColour, chance);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Rough estimate: there's little data on this plot so far.");
            }
        }
        else
        {
            RightText(chance, chanceColour);
        }

        // Scanned: a short age, amber when it may be out of date, red after a day.
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        if (plot.IsLottery && outlook?.CountAge is { } age && outlook.Count.Reported is not null)
        {
            var colour = age > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Faint;
            ClockAge(ShortAge(age), colour, rightAlign: true);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Entry count scanned {OddsFormat.Ago(age)}." + (outlook.Freshness == CountFreshness.Stale ? " It may be out of date." : string.Empty));
            }
        }
        else
        {
            RightText("—", Theme.Faint);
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

        if (hovered && !starHovered && !ImGui.IsAnyItemActive())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (RowTooltip(o, sort) is { Length: > 0 } tip)
            {
                Widgets.Tooltip(tip);
            }
        }

        if (clicked && o.Outlook is not null)
        {
            Details.Toggle(plot);
        }
        else if (pendingDetails is not null && string.Equals(pendingDetails, key, StringComparison.OrdinalIgnoreCase) && o.Outlook is not null)
        {
            pendingDetails = null;
            Details.Open(plot);
        }
    }

    /// <summary>The plot list as cards, two to a row, each a little more than a table row: where, what, chance, count, reason.</summary>
    private void DrawOpportunityCards(string world, List<Opportunity> shown, DateTimeOffset? baseline, PlotSort sort, DateTimeOffset now)
    {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var half = (ImGui.GetContentRegionAvail().X - spacing) / 2;
        for (var i = 0; i < shown.Count; i += 2)
        {
            var pair = shown.Skip(i).Take(2).ToList();

            // Both cards in a row share the taller one's height, so the grid stays even.
            var height = pair.Max(o => MeasuredHeight(CardId(o), 110 * ImGuiHelpers.GlobalScale));
            var x = ImGui.GetCursorPosX();
            for (var j = 0; j < pair.Count; j++)
            {
                if (j > 0)
                {
                    ImGui.SameLine(x + half + spacing);
                }

                var o = pair[j];
                DrawOpportunityCard(o, baseline is { } seen && o.Plot.FirstSeen > seen, sort, now, half, height);
            }

            ImGuiHelpers.ScaledDummy(2f);
        }
    }

    private static string CardId(Opportunity o) => "##plot-card-" + PlotKey(o.Plot);

    private void DrawOpportunityCard(Opportunity o, bool isNew, PlotSort sort, DateTimeOffset now, float width, float height)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var focused = BeginFocus(key);
        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        var start = ImGui.GetCursorScreenPos();
        var starHovered = false;
        var outlook = o.Outlook;
        var shown = o.Outlook is not null && Details.Shows(plot);

        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f))
        {
            AutoCard(CardId(o), shown ? Theme.Surface2 : Theme.Surface, () =>
            {
                // Header: district tile, name and tag, "Ward 5 · Plot 12 · Small · 3.5M", star on the right.
                Widgets.DistrictTile(plot.District);
                ImGui.SameLine();
                ImGui.BeginGroup();
                ImGui.TextColored(Theme.Text, HousingInfo.Name(plot.District));
                if (o.Badge is { } badge)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(badge.Tone == OpportunityTone.Neutral ? Theme.Accent : ToneColour(badge.Tone), BadgeShort(badge.Text));
                }
                else if (isNew)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.Accent, "New");
                }

                ImGui.TextColored(Theme.Muted, $"Ward {plot.Ward} · Plot {plot.Plot} · {plot.Size} · {Gil.Short(plot.Price)}");
                ImGui.EndGroup();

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
                starHovered = ImGui.IsItemHovered();
                if (starHovered)
                {
                    Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
                }

                ImGuiHelpers.ScaledDummy(2f);

                // The chance large on the left, the entry count and its scan age on the right.
                var chance = !plot.IsLottery ? "First come, first served"
                    : outlook?.ProjectedChance is { } c && outlook.Count.EntriesOpen ? OddsFormat.Percent(c)
                    : outlook?.CurrentChance is { } current ? OddsFormat.Percent(current)
                    : "—";
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(!plot.IsLottery || o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction, chance);
                }

                if (outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData)
                {
                    ImGui.SameLine();
                    ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight() - (2 * ImGuiHelpers.GlobalScale)));
                    ImGui.TextColored(Theme.Faint, "rough estimate");
                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip("There's little data on this plot so far, so treat this chance as a rough guide.");
                    }
                }

                if (plot.IsLottery)
                {
                    var stale = outlook?.Freshness == CountFreshness.Stale;
                    var colour = stale ? Theme.Caution : Theme.Muted;
                    var count = outlook?.Count.Reported is { } n ? $"{n} {(n == 1 ? "entry" : "entries")} · " : "No entry count yet";
                    var age = outlook?.CountAge is { } a && outlook.Count.Reported is not null ? $"scanned {OddsFormat.Ago(a)}" : null;
                    ImGui.SameLine();
                    var offset = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(count).X - (age is null ? 0 : ClockAgeWidth(age));
                    if (offset > 0)
                    {
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
                    }

                    ImGui.TextColored(colour, age is null ? count.TrimEnd(' ', '·') : count);
                    if (age is not null)
                    {
                        ImGui.SameLine(0, 0);
                        ClockAge(age, colour);
                    }
                }

                // The reason, unless it only repeats the count line.
                if (o.Reason is not ("Entry count may be out of date" or "Entry count unavailable"))
                {
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(ToneColour(o.Tone), o.Reason);
                    ImGui.PopTextWrapPos();
                }

                if (sort == PlotSort.Relocation && o.Relocation is { } move)
                {
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(Theme.Faint, $"{move.Describe(plot.Size)} · costs about {Gil.Short(o.Budget.Cost)} after the refund");
                    ImGui.PopTextWrapPos();
                }
            }, height: height, width: width);
        }

        // The whole card opens the details, except the star.
        var hovered = ImGui.IsMouseHoveringRect(start, start + new Vector2(width, height)) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        PlotMenu($"card-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        if (hovered && !starHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (RowTooltip(o, sort, reasonShown: true) is { Length: > 0 } tip)
            {
                Widgets.Tooltip(tip);
            }

            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && o.Outlook is not null)
            {
                Details.Toggle(plot);
            }
        }

        if (pendingDetails is not null && string.Equals(pendingDetails, key, StringComparison.OrdinalIgnoreCase) && o.Outlook is not null)
        {
            pendingDetails = null;
            Details.Open(plot);
        }

        EndFocus(focused);
    }

    /// <summary>Below this width, List view keeps the table and opens details in their own window.</summary>
    private const float SplitMinWidth = 680f;

    // The plot selected in List view's split layout, by its key.
    private string? selectedPlot;

    /// <summary>
    /// List view's split layout: compact plot rows on the left, and the selected plot's details on the right, so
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
        var listWidth = Math.Clamp(ImGui.GetContentRegionAvail().X * 0.38f, 230 * scale, 320 * scale);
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
            ImGui.TextColored(Theme.Faint, PredictionsLoadingText);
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
    private bool DrawSplitRow(Opportunity o, bool selected, bool isNew, DateTimeOffset now)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(8, 6) * scale;
        var line = ImGui.GetTextLineHeightWithSpacing();
        var width = ImGui.GetContentRegionAvail().X;
        var size = new Vector2(width, (line * 2) + (pad.Y * 2) - ImGui.GetStyle().ItemSpacing.Y);
        var start = ImGui.GetCursorScreenPos();
        var focused = BeginFocus(key);

        // The selectable takes the clicks; the card behind it and the text over it are drawn by hand.
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0, 0, 0, 0));
        var clicked = ImGui.Selectable($"##split-row-{key}", selected, ImGuiSelectableFlags.None, size);
        ImGui.PopStyleColor(3);
        var hovered = ImGui.IsItemHovered();
        PlotMenu($"split-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        var after = ImGui.GetCursorPos();

        var draw = ImGui.GetWindowDrawList();
        var background = selected ? Theme.Surface3 : hovered ? Theme.Surface2 : Theme.Surface;
        draw.AddRectFilled(start, start + size, ImGui.GetColorU32(background), 6 * scale);
        if (selected)
        {
            draw.AddRect(start, start + size, ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.6f)), 6 * scale);
        }

        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f);
        var outlook = o.Outlook;

        // Line 1: where (icon and district only when the list mixes districts), the tag if it fits; chance on the right.
        var chance = !plot.IsLottery ? "FCFS"
            : outlook?.ProjectedChance is { } c && outlook.Count.EntriesOpen ? OddsFormat.Percent(c)
            : outlook?.CurrentChance is { } current ? OddsFormat.Percent(current)
            : "—";
        var right = start.X + width - pad.X;
        var chanceWidth = ImGui.CalcTextSize(chance).X;
        ImGui.SetCursorScreenPos(start + pad);
        if (listDistrict is null)
        {
            Widgets.DistrictIcon(plot.District);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal));
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, $"W{plot.Ward} · P{plot.Plot}");
        }
        else
        {
            ImGui.TextColored(Theme.Text, $"Ward {plot.Ward} · Plot {plot.Plot}");
        }

        var tag = o.Badge is { } badge ? (BadgeShort(badge.Text), badge.Tone == OpportunityTone.Neutral ? Theme.Accent : ToneColour(badge.Tone))
            : isNew ? ("New", Theme.Accent)
            : ((string, Vector4)?)null;
        if (tag is { } t)
        {
            ImGui.SameLine();
            if (ImGui.GetCursorScreenPos().X + ImGui.CalcTextSize(t.Item1).X + (8 * scale) < right - chanceWidth)
            {
                ImGui.TextColored(t.Item2, t.Item1);
            }
            else
            {
                ImGui.NewLine();
            }
        }

        draw.AddText(new Vector2(right - chanceWidth, start.Y + pad.Y), ImGui.GetColorU32(!plot.IsLottery || o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction), chance);

        // Line 2: size, price and the entry count; the count's scan age on the right.
        var size3 = plot.Size switch { PlotSize.Small => "S", PlotSize.Medium => "M", _ => "L" };
        var y2 = start.Y + pad.Y + line;
        var x = start.X + pad.X;
        var basics = $"{size3} · {Gil.Short(plot.Price)}" + (plot.IsLottery ? " · " : string.Empty);
        draw.AddText(new Vector2(x, y2), ImGui.GetColorU32(Theme.Muted), basics);
        if (plot.IsLottery)
        {
            x += ImGui.CalcTextSize(basics).X;
            var entries = outlook?.Count.Reported is { } n ? $"{n.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(n == 1 ? "entry" : "entries")}" : "no count yet";
            draw.AddText(new Vector2(x, y2), ImGui.GetColorU32(outlook?.Count.Reported is null ? Theme.Faint : Theme.Text), entries);
        }

        var (age, ageColour) = plot.IsLottery && outlook?.CountAge is { } a && outlook.Count.Reported is not null
            ? (ShortAge(a), a > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Faint)
            : ("—", Theme.Faint);
        ImGui.SetCursorScreenPos(new Vector2(right - (age == "—" ? ImGui.CalcTextSize(age).X : ClockAgeWidth(age)), y2));
        if (age == "—")
        {
            ImGui.TextColored(ageColour, age);
        }
        else
        {
            ClockAge(age, ageColour);
        }

        ImGui.SetCursorPos(after);
        ImGuiHelpers.ScaledDummy(1f);
        EndFocus(focused);
        return clicked;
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
    private static string ShortAge(TimeSpan age) =>
        age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes)}m ago"
        : age.TotalDays < 1 ? $"{(int)age.TotalHours}h ago"
        : $"{(int)age.TotalDays}d ago";

    /// <summary>A badge in a word or two, to fit beside the plot's name; the tooltip says the rest.</summary>
    private static string BadgeShort(string badge) => badge switch
    {
        "Favourable opportunity" => "Favourable",
        "Possible opportunity" => "Possible",
        "Unusually high competition" => "High competition",
        _ => badge,
    };

    private static string BadgeHelp(Opportunity o) => o.Badge?.Text switch
    {
        "Favourable opportunity" => "Good projected odds, or clearly less competition than comparable plots, backed by a recent count and a moderate or high confidence prediction.",
        "Possible opportunity" => "Looks favourable, but the evidence is limited (low confidence, an old count, or little history). Treat it as a lead, not a sure thing.",
        "Unusually high competition" => "This lottery is drawing, or is projected to draw, many more entries than this plot usually does.",
        "Can't buy" => o.Eligibility.Reason,
        _ => string.Empty,
    };

    private static string RowTooltip(Opportunity o, PlotSort sort, bool reasonShown = false)
    {
        // Only what the row doesn't already show: no entry count or scan time, no chance, and no "low confidence" when
        // the "~" already says it. The table has no room for the reason line, so it leads here.
        var lines = new List<string>();
        var lowConfidence = o.Outlook is { } ol && ol.Count.EntriesOpen && ol.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        if (o.Badge is { } badge && BadgeHelp(o) is { Length: > 0 } help)
        {
            lines.Add($"{badge.Text}: {help}");
        }

        if (!reasonShown && o.Reason is not ("Entry count may be out of date" or "Entry count unavailable"))
        {
            lines.Add(o.Reason);
        }

        if (!reasonShown && sort == PlotSort.Relocation && o.Relocation is { } move)
        {
            lines.Add($"{move.Describe(o.Plot.Size)}, costing about {Gil.Short(o.Budget.Cost)} after the refund.");
        }

        if (lines.Count > 0)
        {
            lines.Add(string.Empty);
        }

        if (o.Outlook is { } outlook && o.Open)
        {
            if (outlook.OthersAtClose is not null)
            {
                lines.Add($"Expected competing entries: {outlook.CompetingText}");
            }

            if (outlook.EntriesBasis.Length > 0)
            {
                lines.Add(outlook.EntriesBasis + ".");
            }
            if (!lowConfidence)
            {
                lines.Add($"Prediction confidence: {PlotOutlook.Label(outlook.Confidence.Level)}");
            }
        }

        var repeats = RowRepeats(o, lowConfidence);
        var extra = o.Explanations.Where(e => !repeats.Any(r => e.StartsWith(r, StringComparison.Ordinal))).ToList();
        if (extra.Count > 0)
        {
            if (lines.Count > 0)
            {
                lines.Add(string.Empty);
            }

            lines.AddRange(extra.Select(e => "• " + e));
        }

        if (o.Outlook is not null)
        {
            lines.Add(string.Empty);
            lines.Add("Click for details.");
        }

        var text = string.Join("\n", lines).Trim('\n');
        while (text.Contains("\n\n\n", StringComparison.Ordinal))
        {
            text = text.Replace("\n\n\n", "\n\n", StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>The starts of explanations that only repeat what the row shows (its reason line, count line or warning).</summary>
    private static List<string> RowRepeats(Opportunity o, bool lowConfidence)
    {
        var repeats = new List<string> { "The last entry count is out of date", "There's no current entry count" };
        if (lowConfidence)
        {
            repeats.Add("Limited recent observations");
        }

        repeats.AddRange(o.Reason switch
        {
            "Lower competition than comparable plots" => new[] { "Projected competition is lower" },
            "Higher competition than comparable plots" => new[] { "Projected competition is higher" },
            "Slower bidding than usual" => new[] { "Current competition is unusually low" },
            "Accelerating bidding activity" or "Late surge in bidding expected" => new[] { "Entries are arriving faster" },
            "Below-average historical demand" => new[] { "This plot historically attracts fewer" },
            "Historically sought-after location" => new[] { "This plot has historically attracted more" },
            "Few comparable plots open this lottery" => new[] { "Few comparable properties are open" },
            _ => Array.Empty<string>(),
        });
        return repeats;
    }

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
