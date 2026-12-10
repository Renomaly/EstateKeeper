using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Windows;

/// <summary>
/// The shared prediction display: one compact line per plot (count, age, odds now, projected range and odds at the
/// close) that opens a property details panel. The plot browser, watchlist and Lottery tab all draw it from the same
/// <see cref="PlotOutlook"/>, so the numbers always agree.
/// </summary>
internal sealed partial class MainWindow
{
    private readonly HashSet<string> expandedPlots = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> openDisclosures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DateTimeOffset At, EntryProjection Model, string Signature, PlotOutlook? Outlook)> outlookCache = new(StringComparer.OrdinalIgnoreCase);

    private static string PlotKey(LivePlot plot) => $"{plot.World}|{plot.District}|{plot.Ward}|{plot.Plot}";

    /// <summary>Gets the outlook for a live plot, reusing it for a few seconds while nothing it depends on changes.</summary>
    private PlotOutlook? OutlookOf(LivePlot live, DateTimeOffset now)
    {
        var model = plugin.Store.Projection(now);
        var key = PlotKey(live);
        var assumption = plugin.Store.AssumptionFor(live.World, live.District, live.Ward, live.Plot, now);
        var mine = plugin.Store.Entries.InCycle(now).Count(e => live.IsAt(e.World, e.District, e.Ward, e.Plot));
        var signature = string.Create(CultureInfo.InvariantCulture, $"{live.Entries}|{live.LastUpdated.UtcTicks}|{live.Phase}|{mine}|{assumption?.Submitted}|{assumption?.Planned}|{assumption?.Counted}");
        if (outlookCache.TryGetValue(key, out var cached) && ReferenceEquals(cached.Model, model) && cached.Signature == signature && now - cached.At < TimeSpan.FromSeconds(20))
        {
            return cached.Outlook;
        }

        if (outlookCache.Count > 3000)
        {
            outlookCache.Clear();
        }

        var outlook = plugin.Store.Outlook(live, now);
        outlookCache[key] = (now, model, signature, outlook);
        return outlook;
    }

    /// <summary>
    /// Draws a plot's compact status line. For lottery plots it is clickable and opens the details panel below it.
    /// Returns true when the details are open.
    /// </summary>
    private bool DrawPlotStatus(LivePlot live, PlotOutlook? outlook)
    {
        if (outlook is null)
        {
            ImGui.TextColored(Theme.Faint, LiveSummary(live, includesYou: false));
            return false;
        }

        var key = PlotKey(live);
        var open = expandedPlots.Contains(key);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Faint, (open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight).ToIconString());
        }

        var clicked = ImGui.IsItemClicked();
        ImGui.SameLine();
        var stale = outlook.Freshness == CountFreshness.Stale;
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(stale ? Theme.Results : Theme.Faint, outlook.CompactLine);
        ImGui.PopTextWrapPos();
        clicked |= ImGui.IsItemClicked();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip(SummaryTooltip(outlook) + (open ? "\n\nClick to hide details." : "\n\nClick for details."));
        }

        if (clicked && !expandedPlots.Remove(key))
        {
            expandedPlots.Add(key);
            open = true;
        }
        else if (clicked)
        {
            open = false;
        }

        return open;
    }

    private static string SummaryTooltip(PlotOutlook o)
    {
        var lines = new List<string>
        {
            $"Last reported entries: {o.ReportedText} ({o.UpdatedText.ToLowerInvariant()})",
        };
        if (!o.Count.EntriesOpen)
        {
            lines.Add("Entries have closed: this is the final count.");
            return string.Join("\n", lines);
        }

        lines.Add($"Projected final entries: {o.ProjectedText}");
        lines.Add($"Current odds: {o.CurrentOddsText}{(o.Hypothetical ? " if you enter now" : string.Empty)}");
        lines.Add($"Projected odds at close: {o.ProjectedOddsText}");
        lines.Add($"Prediction confidence: {PlotOutlook.Label(o.Confidence.Level)}");
        return string.Join("\n", lines);
    }

    /// <summary>Draws the property details panel for a plot whose status line is open.</summary>
    private void DrawPlotDetails(LivePlot live, PlotOutlook o, DateTimeOffset now)
    {
        var indent = ImGui.GetFrameHeight();
        ImGui.Indent(indent);
        var start = ImGui.GetCursorScreenPos();
        ImGui.BeginGroup();
        ImGuiHelpers.ScaledDummy(2f);
        var narrow = ImGui.GetContentRegionAvail().X < 380 * ImGuiHelpers.GlobalScale;
        var labelWidth = 175 * ImGuiHelpers.GlobalScale;

        void Row(string label, string value, Vector4 colour, string? tip = null)
        {
            ImGui.TextColored(Theme.Muted, label);
            if (tip is not null && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(tip);
            }

            if (narrow)
            {
                ImGui.Indent(indent);
            }
            else
            {
                ImGui.SameLine(labelWidth);
            }

            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(colour, value);
            ImGui.PopTextWrapPos();
            if (tip is not null && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(tip);
            }

            if (narrow)
            {
                ImGui.Unindent(indent);
            }
        }

        var stale = o.Freshness == CountFreshness.Stale;
        if (!o.Count.EntriesOpen)
        {
            Row("Final entries", o.ReportedText, Theme.Text, "Entries have closed. This is the count PaissaDB last had for this plot.");
            if (o.CurrentChance is { } draw)
            {
                Row("Your chance in the draw", OddsFormat.Percent(draw), Theme.Results, $"With your {o.Yours.Submitted} {(o.Yours.Submitted == 1 ? "entry" : "entries")} among the final count.");
            }

            Row("Last reported", o.UpdatedText, Theme.Faint);
        }
        else
        {
            Row("Last reported entries", o.ReportedText, stale ? Theme.Results : Theme.Text,
                "The count PaissaDB last had for this plot. It only changes when someone using PaissaHouse looks at the placard, so the real count can be higher.");
            var yoursNote = o.Yours.Total > 0 ? $" (includes your {o.Yours.Total})" : string.Empty;
            Row("Projected final entries", o.ProjectedText + yoursNote, Theme.Text,
                "Where the count will probably end up when entries close. About half of lotteries finish inside this range; it is wider when less is known." + (o.Hypothetical ? "\nYour own entry would be one more." : string.Empty));
            Row("Current odds", o.CurrentChance is null ? "—" : o.CurrentOddsText + (o.Hypothetical ? " if you enter now" : $" with your {o.OddsEntries} {(o.OddsEntries == 1 ? "entry" : "entries")}"), Theme.Results,
                "Your chance if entries closed right now, with the last reported count.");
            Row("Projected odds", o.ProjectedChanceLow is null ? "—" : $"{o.ProjectedOddsText} at close", Theme.Results,
                (o.ProjectedChance is { } overall ? $"Overall chance at the close: {OddsFormat.Percent(overall)}, averaged over every likely final count.\n" : string.Empty)
                + "Projected odds are estimates, not a guarantee.");
            Row("Historical popularity", PlotOutlook.Label(o.Popularity), Theme.Text,
                "How busy this plot has been in past lotteries compared with plots of the same size and buyers. This is its history, not the current lottery.");
            Row("Bidding trend", PlotOutlook.Label(o.Trend), Theme.Text, TrendMeaning(o.Trend));
            Row("Prediction confidence", PlotOutlook.Label(o.Confidence.Level), ConfidenceColour(o.Confidence.Level), string.Join("\n", o.Confidence.Reasons));
            Row("Prediction basis", o.BasisCount ?? "No past lotteries yet", Theme.Text, o.Basis);
            Row("Last reported", o.UpdatedText + (stale ? " · may be out of date" : string.Empty), stale ? Theme.Results : Theme.Faint);

            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Faint, o.Basis);
            foreach (var note in o.Notes)
            {
                ImGui.TextColored(Theme.Faint, note);
            }

            ImGui.PopTextWrapPos();

            var key = PlotKey(live);
            if (Disclosure($"yours-{key}", o.Yours.Total > 0 ? $"Your entries ({o.Yours.Total})" : "Your entries"))
            {
                DrawYourEntries(live, o, now);
            }

            if (Disclosure($"more-{key}", "More detail"))
            {
                DrawAdvanced(o);
            }

            ImGui.TextColored(Theme.Faint, "Projections are estimates, not guarantees.");
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.EndGroup();
        var end = ImGui.GetItemRectMax();
        var x = start.X - (indent * 0.5f);
        ImGui.GetWindowDrawList().AddLine(new Vector2(x, start.Y), new Vector2(x, end.Y), ImGui.GetColorU32(Theme.Border), 2 * ImGuiHelpers.GlobalScale);
        ImGui.Unindent(indent);
    }

    /// <summary>The player's own entries on the plot: submitted, planned, and whether the count already has them.</summary>
    private void DrawYourEntries(LivePlot live, PlotOutlook o, DateTimeOffset now)
    {
        var store = plugin.Store;
        var id = PlotKey(live);
        var assumption = store.AssumptionFor(live.World, live.District, live.Ward, live.Plot, now);
        var recorded = store.Entries.InCycle(now).Count(e => live.IsAt(e.World, e.District, e.Ward, e.Plot));
        var width = 90 * ImGuiHelpers.GlobalScale;
        var changed = false;

        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Faint, "Count every entry you make on this plot: each of your characters and your Free Company. Entries already in the reported count are never counted twice.");
        ImGui.PopTextWrapPos();

        var submitted = assumption?.Submitted ?? recorded;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Submitted");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputInt($"##submitted-{id}", ref submitted, 1))
        {
            store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Submitted = Math.Clamp(submitted, 0, 40);
            changed = true;
        }

        ImGui.SameLine();
        if (assumption?.Submitted is not null)
        {
            if (ImGui.SmallButton($"Use Lottery tab ({recorded})##use-ledger-{id}"))
            {
                store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Submitted = null;
                changed = true;
            }
        }
        else
        {
            ImGui.TextColored(Theme.Faint, "from your Lottery tab");
        }

        var planned = assumption?.Planned ?? 0;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Planned");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputInt($"##planned-{id}", ref planned, 1))
        {
            store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Planned = Math.Clamp(planned, 0, 40);
            changed = true;
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, "more entries you still mean to make");

        var counted = assumption?.Counted ?? CountedChoice.Auto;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Already in the count?");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(170 * ImGuiHelpers.GlobalScale);
        string Name(CountedChoice c) => c switch
        {
            CountedChoice.Yes => "Yes, all of them",
            CountedChoice.No => "No, not yet",
            _ => $"Work it out ({o.Yours.SubmittedCounted} of {o.Yours.Submitted})",
        };
        using (var combo = ImRaii.Combo($"##counted-{id}", Name(counted)))
        {
            if (combo)
            {
                foreach (var choice in Enum.GetValues<CountedChoice>())
                {
                    if (ImGui.Selectable(Name(choice), choice == counted))
                    {
                        store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Counted = choice;
                        changed = true;
                    }
                }
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("\"Work it out\" counts an entry as included when the count was reported after you recorded the entry.");
        }

        if (changed)
        {
            store.Data.OddsAssumptions.RemoveAll(a => a.IsDefault);
            store.Save();
        }
    }

    private void DrawAdvanced(PlotOutlook o)
    {
        ImGui.PushTextWrapPos(0);
        if (o.OthersAtClose is { } p)
        {
            ImGui.TextColored(Theme.Muted, $"Most likely final count from other players: {p.Likely} (range {OddsFormat.CountRange(p.Low, p.High)}).");
            if (p.History is { } h)
            {
                ImGui.TextColored(Theme.Muted, $"Plots like this usually end with about {Math.Round(h.Typical)} ({OddsFormat.CountRange((int)Math.Round(h.Low), (int)Math.Round(h.High))}){(h.Basis.Length > 0 ? $", from {h.Basis}" : string.Empty)}.");
            }

            if (p.CountKnown)
            {
                ImGui.TextColored(Theme.Muted, $"How much this lottery's count decided it: {Math.Round(p.CurrentWeight * 100)}%; history did the rest.");
            }

            if (o.ProjectedChance is { } overall)
            {
                ImGui.TextColored(Theme.Muted, $"Overall chance at the close: {OddsFormat.Percent(overall)} (averaged over every likely final count).");
            }

            var measured = plugin.Store.Projection(DateTimeOffset.UtcNow).Performance?.For(p.HoursLeft);
            ImGui.TextColored(Theme.Muted, measured is { Reliable: true }
                ? $"Range width checked against {measured.Lotteries} finished lotteries at this stage of the lottery."
                : "Not enough finished lotteries yet to check range widths at this stage; ranges use the model's own spread.");
        }

        ImGui.TextColored(Theme.Muted, "Confidence:");
        foreach (var reason in o.Confidence.Reasons)
        {
            ImGui.TextColored(Theme.Faint, "• " + reason);
        }

        ImGui.TextColored(Theme.Faint, $"Model {EntryProjection.ModelVersion}. Settings > Predictions explains how this works.");
        ImGui.PopTextWrapPos();
    }

    /// <summary>A small clickable "▸ label" that remembers whether it is open.</summary>
    private bool Disclosure(string id, string label)
    {
        var open = openDisclosures.Contains(id);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Accent, (open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight).ToIconString());
        }

        var clicked = ImGui.IsItemClicked();
        ImGui.SameLine();
        ImGui.TextColored(Theme.Accent, label);
        clicked |= ImGui.IsItemClicked();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (clicked && !openDisclosures.Remove(id))
        {
            openDisclosures.Add(id);
            open = true;
        }
        else if (clicked)
        {
            open = false;
        }

        return open;
    }

    private static Vector4 ConfidenceColour(ConfidenceLevel level) => level switch
    {
        ConfidenceLevel.High => Theme.Entry,
        ConfidenceLevel.Moderate => Theme.Accent,
        ConfidenceLevel.Low => Theme.Results,
        _ => Theme.Faint,
    };

    private static string TrendMeaning(BiddingTrend trend) => trend switch
    {
        BiddingTrend.Accelerating => "Entries are coming in faster than this plot's history expects at this point in the lottery.",
        BiddingTrend.SlowerThanExpected => "Entries are coming in slower than this plot's history expects at this point in the lottery.",
        BiddingTrend.LateSurgeExpected => "Plots like this have usually drawn a large share of their entries in the last day or two.",
        BiddingTrend.Steady => "Entries are coming in about as fast as history expects.",
        _ => "Needs two recent counts a couple of hours apart this period to judge.",
    };
}
