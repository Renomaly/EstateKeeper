using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// Extra prediction features in a plot's details: how much the player wants it, similar plots with a better chance,
/// how bidding usually builds up, and the entry simulator.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>For a watched plot, how much the player wants it. The entry planner weighs this against its chance.</summary>
    private void DrawWantRow(LivePlot live)
    {
        if (plugin.Store.Watchlist.Find(live.World, ToPlacard(live)) is not { } watched)
        {
            return;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "How much you want it");
        var width = 130 * ImGuiHelpers.GlobalScale;
        Widgets.SameLineRight(width);
        DrawWantCombo(watched, width);
    }

    private void DrawWantCombo(WatchedPlot watched, float width)
    {
        ImGui.SetNextItemWidth(width);
        using (var combo = ImRaii.Combo($"##want-{watched.Id}", WatchedPlot.NameOf(watched.Want)))
        {
            if (combo)
            {
                foreach (var want in new[] { PlotWant.Favourite, PlotWant.Normal, PlotWant.Backup })
                {
                    if (ImGui.Selectable(WatchedPlot.NameOf(want), want == watched.Want))
                    {
                        watched.Want = want;
                        plugin.Store.Save();
                    }
                }
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("The entry planner weighs this against the chance: favourites count double, backups half.");
        }
    }

    /// <summary>Similar plots on the same world with a clearly better estimated final chance, each clickable.</summary>
    private void DrawAlternatives(Opportunity target, IReadOnlyList<Opportunity> market)
    {
        var better = PlotInsights.BetterAlternatives(target, market);
        if (better.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Text, "Similar plots with a better chance");
        foreach (var alternative in better)
        {
            var plot = alternative.Plot;
            var row = RowStart();
            ImGui.TextColored(Theme.Text, $"{HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal)} · Ward {plot.Ward} · Plot {plot.Plot}");
            var chance = alternative.Outlook?.ProjectedOddsText ?? alternative.Odds;
            Widgets.SameLineRight(ImGui.CalcTextSize(chance).X);
            ImGui.TextColored(Theme.Entry, chance);
            if (RowClicked(row, $"{Gil.Full(plot.Price)} · {alternative.Reason}\nClick to show this plot."))
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
            }
        }
    }

    /// <summary>
    /// How bidding usually builds up for plots like this through the entry period, ending near the expected final
    /// count, with the counts reported for this plot this lottery as dots and "now" marked.
    /// </summary>
    private void DrawBiddingCurve(LivePlot live, PlotOutlook o, DateTimeOffset now)
    {
        if (o.OthersAtClose is not { } projected)
        {
            return;
        }

        if (plugin.Store.Projection(now) is not { } projection)
        {
            return;
        }

        var traits = PlotTraits.Of(live);
        var curve = PlotInsights.TypicalCurve(projection.Growth, traits, o.Popularity, projected.Likely);
        var period = projection.Growth.PeriodHours;
        var cycle = plugin.Store.Clock.CycleAt(now);
        var seen = plugin.Store.History.Data.Observations
            .Where(x => x.IsUsable && x.Phase == ObservedPhase.Entry && x.CycleStart == cycle.EntryStartsAt && live.IsAt(x.World, x.District, x.Ward, x.Plot))
            .Select(x => new CurvePoint((cycle.ResultsStartAt - x.ObservedAt).TotalHours, x.Entries))
            .ToList();
        if (o.Count.Reported is { } reported && o.Count.ReportedAt is { } at)
        {
            seen.Add(new CurvePoint((cycle.ResultsStartAt - at).TotalHours, reported));
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Text, "How bidding usually builds up");
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 96 * scale);
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var top = Math.Max(projected.High, seen.Count == 0 ? 0 : seen.Max(p => p.Entries));
        top = Math.Max(top, 1);
        Vector2 Point(double hoursLeft, double entries) => origin + new Vector2(
            (float)(size.X * (1 - Math.Clamp(hoursLeft / period, 0, 1))),
            (float)(size.Y * (1 - Math.Clamp(entries / top, 0, 1))));

        draw.AddRectFilled(origin, origin + size, ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.35f)), 4 * scale);

        // The expected range at the close, as a band on the right edge.
        var bandTop = Point(0, projected.High);
        var bandBottom = Point(0, projected.Low);
        draw.AddRectFilled(new Vector2(bandTop.X - (4 * scale), bandTop.Y), new Vector2(bandBottom.X, bandBottom.Y), ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.35f)));

        for (var i = 1; i < curve.Count; i++)
        {
            draw.AddLine(Point(curve[i - 1].HoursLeft, curve[i - 1].Entries), Point(curve[i].HoursLeft, curve[i].Entries), ImGui.GetColorU32(Theme.Accent), 2 * scale);
        }

        var hoursLeft = Math.Max(0, (cycle.ResultsStartAt - now).TotalHours);
        var nowTop = Point(hoursLeft, top);
        draw.AddLine(nowTop, new Vector2(nowTop.X, origin.Y + size.Y), ImGui.GetColorU32(Theme.Faint), 1);

        foreach (var point in seen.Where(p => p.HoursLeft >= 0 && p.HoursLeft <= period))
        {
            draw.AddCircleFilled(Point(point.HoursLeft, point.Entries), 3 * scale, ImGui.GetColorU32(Theme.Entry));
        }

        ImGui.Dummy(size);
        ImGui.TextColored(Theme.Faint, "Entries open");
        var close = string.Create(CultureInfo.InvariantCulture, $"Close · {OddsFormat.CountRange(projected.Low, projected.High)} expected");
        Widgets.SameLineRight(ImGui.CalcTextSize(close).X);
        ImGui.TextColored(Theme.Faint, close);
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Faint, "Line: how entries usually build up for plots like this. Dots: counts reported for this plot this lottery. The thin line is now.");
        ImGui.PopTextWrapPos();
    }

    /// <summary>Opens the entry simulator filled in from a plot.</summary>
    private void OpenSimulator(LivePlot live, PlotOutlook o, Opportunity? opportunity, IReadOnlyList<Opportunity> market)
    {
        var reported = o.OthersNow ?? o.Count.Reported ?? 0;
        var expectedExtra = o.OthersAtClose is { } p ? Math.Max(0, p.Likely - reported) : 0;
        var similar = opportunity is null
            ? []
            : PlotInsights.BetterAlternatives(opportunity, market, 8)
                .Select(a => a.Outlook?.OthersAtClose?.Likely ?? 0)
                .ToList();
        plugin.Simulator.Open(
            $"{live.Label}, {live.World} · {live.Size}",
            reported,
            Math.Max(1, o.Yours.Total),
            expectedExtra,
            similar);
    }
}
