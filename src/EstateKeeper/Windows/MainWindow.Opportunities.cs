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
            foreach (var o in shown)
            {
                any = true;
                DrawOpportunityRow(o, baseline is { } seen && o.Plot.FirstSeen > seen, filter.Sort, now);
            }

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
    private void DrawOpportunityRow(Opportunity o, bool isNew, PlotSort sort, DateTimeOffset now)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        var focused = BeginFocus(key);
        var rowStart = ImGui.GetCursorScreenPos();
        var rowX = ImGui.GetCursorPosX();
        var width = ImGui.GetContentRegionAvail().X;

        using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f);
        Widgets.DistrictTile(plot.District);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, HousingInfo.Name(plot.District));
        if (o.Badge is { } badge)
        {
            ImGui.SameLine();
            Widgets.Pill(badge.Text, badge.Tone == OpportunityTone.Neutral ? Theme.Accent : ToneColour(badge.Tone));
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(BadgeHelp(o));
            }
        }
        else if (isNew)
        {
            ImGui.SameLine();
            Widgets.Pill("New", Theme.Accent);
        }

        ImGui.TextColored(Theme.Muted, $"Ward {plot.Ward} · Plot {plot.Plot} · {plot.Size} · {Gil.Short(plot.Price)}");

        // The entry count at a glance with when it was scanned; amber when it may be out of date.
        var stale = o.Outlook?.Freshness == CountFreshness.Stale;
        if (plot.IsLottery && o.Outlook is { } count)
        {
            var countColour = stale ? Theme.Results : Theme.Text;
            if (count.Count.Reported is { } n)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(stale ? Theme.Results : Theme.Faint, FontAwesomeIcon.Clock.ToIconString());
                }

                ImGui.SameLine();
                ImGui.TextColored(countColour, $"{n} {(n == 1 ? "entry" : "entries")}{(count.Count.EntriesOpen ? string.Empty : " (final)")}");
                if (count.CountAge is { } age)
                {
                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(stale ? Theme.Results : Theme.Faint, $" · scanned {OddsFormat.Ago(age)}");
                }
            }
            else
            {
                ImGui.TextColored(Theme.Faint, "Entry count unavailable");
            }
        }

        // The reason line, unless it only repeats what the count line already says.
        if (o.Reason is not ("Entry count may be out of date" or "Entry count unavailable"))
        {
            ImGui.TextColored(ToneColour(o.Tone), o.Reason);
        }
        if (sort == PlotSort.Relocation && o.Relocation is { } move)
        {
            ImGui.TextColored(Theme.Faint, $"{move.Describe(plot.Size)} · costs about {Gil.Short(o.Budget.Cost)} after the refund");
        }

        ImGui.EndGroup();
        var leftHovered = ImGui.IsItemHovered();
        var leftClicked = ImGui.IsItemClicked();
        PlotMenu($"opp-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);

        // The chance on the right: the likely value large in the prediction colour, its range small beneath (or what
        // the number is, when it isn't the estimate the list is ranked by). An amber warning only for low confidence:
        // a stale count already shows in amber on the count line.
        var star = ImGui.GetFrameHeight();
        var shaky = o.Outlook is { } ol && ol.Count.EntriesOpen && ol.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        var estimate = o.OddsLabel == "Estimated winning chance" && o.Outlook?.ProjectedChance is not null;
        var big = estimate ? OddsFormat.Percent(o.Outlook!.ProjectedChance!.Value) : o.Odds;
        var small = estimate ? o.Odds : o.OddsLabel;
        float warnWidth = 0;
        if (shaky)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                warnWidth = ImGui.CalcTextSize(FontAwesomeIcon.ExclamationTriangle.ToIconString()).X + ImGui.GetStyle().ItemSpacing.X;
            }
        }

        float oddsWidth;
        using (plugin.Fonts.Stat.Push())
        {
            oddsWidth = ImGui.CalcTextSize(big).X + warnWidth;
        }

        var labelWidth = ImGui.CalcTextSize(small).X;
        var block = Math.Max(oddsWidth, labelWidth);
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), rowX + width - block - star - (ImGui.GetStyle().ItemSpacing.X * 2)));
        ImGui.BeginGroup();
        var x = ImGui.GetCursorPosX();
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.SetCursorPosX(x + block - oddsWidth);
            if (shaky)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(Theme.Caution, FontAwesomeIcon.ExclamationTriangle.ToIconString());
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Low prediction confidence: treat this chance as a rough guide.");
                }

                ImGui.SameLine();
            }

            ImGui.TextColored(o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction, big);
        }

        ImGui.SetCursorPosX(x + block - labelWidth);
        ImGui.TextColored(Theme.Faint, small);
        if (estimate && ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Likely range of your chance at the close.");
        }

        ImGui.EndGroup();
        var oddsHovered = ImGui.IsItemHovered();
        var oddsClicked = ImGui.IsItemClicked();

        ImGui.SameLine();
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
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
        }

        if (leftHovered || oddsHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(RowTooltip(o));
        }

        if ((leftClicked || oddsClicked) && o.Outlook is not null)
        {
            Details.Toggle(plot);
        }
        else if (pendingDetails is not null && string.Equals(pendingDetails, key, StringComparison.OrdinalIgnoreCase) && o.Outlook is not null)
        {
            pendingDetails = null;
            Details.Open(plot);
        }

        // A thin divider between rows, like the mock-up.
        var end = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(new Vector2(rowStart.X, end.Y + 2), new Vector2(rowStart.X + width, end.Y + 2), ImGui.GetColorU32(Theme.Border));
        ImGuiHelpers.ScaledDummy(4f);


        EndFocus(focused);
    }

    private static string BadgeHelp(Opportunity o) => o.Badge?.Text switch
    {
        "Favourable opportunity" => "Good projected odds, or clearly less competition than comparable plots, backed by a recent count and a moderate or high confidence prediction.",
        "Possible opportunity" => "Looks favourable, but the evidence is limited (low confidence, an old count, or little history). Treat it as a lead, not a sure thing.",
        "Unusually high competition" => "This lottery is drawing, or is projected to draw, many more entries than this plot usually does.",
        "Can't buy" => o.Eligibility.Reason,
        _ => string.Empty,
    };

    private static string RowTooltip(Opportunity o)
    {
        // Only what the row doesn't already show: no entry count or scan time, no chance, no reason line repeated in
        // longer words, and no "low confidence" when the warning icon already says it.
        var lines = new List<string>();
        var lowConfidence = o.Outlook is { } ol && ol.Count.EntriesOpen && ol.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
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

        return string.Join("\n", lines);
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
