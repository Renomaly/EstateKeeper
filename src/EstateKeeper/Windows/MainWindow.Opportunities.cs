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
            ImGui.SetTooltip((showPlotFilter ? "Hide" : "Change") + " filters and sorting.\n\n" + Opportunities.SortHelp(filter.Sort));
        }

        if (clicked)
        {
            showPlotFilter = !showPlotFilter;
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
        var any = false;
        foreach (var world in worlds)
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

            DrawRefreshButton(now);

            ImGui.TextColored(Theme.Faint, $"{shown.Count} of {data.Plots.Count} open plots · last change {AlertMessages.Ago(now - data.FetchedAt)}"
                + (LifestreamTravel.IsAvailable ? " · right-click to travel" : " · right-click to copy the address"));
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
                ImGui.SetTooltip($"{goal.Size} · {HousingGoals.Describe(goal)} · up to {Gil.Short(goal.GoalGil)}");
            }
        }
    }

    private static Vector4 ToneColour(OpportunityTone tone) => tone switch
    {
        OpportunityTone.Good => Theme.Entry,
        OpportunityTone.Caution => Theme.Results,
        _ => Theme.Muted,
    };

    /// <summary>
    /// The Refresh button beside the heading. Plots already update live while the game runs; this reconnects when
    /// disconnected, or reloads the plot lists at most every 15 minutes.
    /// </summary>
    private void DrawRefreshButton(DateTimeOffset now)
    {
        var live = plugin.Live;
        var wait = live.RefreshWait(now);
        var busy = live.IsFetching;
        var label = busy ? "Refreshing…" : wait is { } w ? $"Refresh in {Math.Max(1, (int)Math.Ceiling(w.TotalMinutes))}m" : "Refresh";
        var width = ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2) + ImGui.GetFrameHeight();
        ImGui.SameLine();
        Widgets.SameLineRight(width);
        using (ImRaii.Disabled(busy || (wait is not null && live.IsConnected)))
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Muted, FontAwesomeIcon.SyncAlt.ToIconString());
            }

            ImGui.SameLine();
            if (ImGui.SmallButton($"{label}##refresh-plots"))
            {
                live.RefreshPlots(now);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(live.IsConnected
                ? "Plots update live from PaissaDB while the game is running, whether or not this window is open.\nRefresh downloads the full plot list again (at most every 15 minutes)."
                : "Not connected to PaissaDB. Refresh reconnects.");
        }
    }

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
                ImGui.SetTooltip(BadgeHelp(o));
            }
        }
        else if (isNew)
        {
            ImGui.SameLine();
            Widgets.Pill("New", Theme.Accent);
        }

        ImGui.TextColored(Theme.Muted, $"Ward {plot.Ward} · Plot {plot.Plot} · {plot.Size} · {Gil.Short(plot.Price)}");
        ImGui.TextColored(ToneColour(o.Tone), o.Reason);
        if (sort == PlotSort.Relocation && o.Relocation is { } move)
        {
            ImGui.TextColored(Theme.Faint, $"{move.Describe(plot.Size)} · costs about {Gil.Short(o.Budget.Cost)} after the refund");
        }

        ImGui.EndGroup();
        var leftHovered = ImGui.IsItemHovered();
        var leftClicked = ImGui.IsItemClicked();
        PlotMenu($"opp-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);

        // Odds on the right in the prediction colour, with an amber warning when the count is stale or confidence is
        // low, then the watch star.
        var star = ImGui.GetFrameHeight();
        var shaky = o.Outlook is { } ol && (ol.Freshness == CountFreshness.Stale || ol.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData);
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
            oddsWidth = ImGui.CalcTextSize(o.Odds).X + warnWidth;
        }

        var labelWidth = ImGui.CalcTextSize(o.OddsLabel).X;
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
                    ImGui.SetTooltip(o.Outlook!.Freshness == CountFreshness.Stale ? "The entry count is out of date, so this chance is likely a best case." : "Low prediction confidence: treat this chance as a rough guide.");
                }

                ImGui.SameLine();
            }

            ImGui.TextColored(o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Prediction, o.Odds);
        }

        ImGui.SetCursorPosX(x + block - labelWidth);
        ImGui.TextColored(Theme.Faint, o.OddsLabel);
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
            ImGui.SetTooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
        }

        if (leftHovered || oddsHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip(RowTooltip(o));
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
        var lines = new List<string>();
        if (o.Outlook is { } outlook && o.Open)
        {
            lines.Add($"Last reported total entries: {outlook.ReportedText} ({outlook.UpdatedText.ToLowerInvariant()})");
            lines.Add($"Expected competing entries: {outlook.CompetingText}");
            lines.Add(outlook.EntriesBasis + ".");
            lines.Add($"Prediction confidence: {PlotOutlook.Label(outlook.Confidence.Level)}");
        }

        if (o.Explanations.Count > 0)
        {
            if (lines.Count > 0)
            {
                lines.Add(string.Empty);
            }

            lines.AddRange(o.Explanations.Select(e => "• " + e));
        }

        if (o.Outlook is not null)
        {
            lines.Add(string.Empty);
            lines.Add("Click for details.");
        }

        return string.Join("\n", lines);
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
