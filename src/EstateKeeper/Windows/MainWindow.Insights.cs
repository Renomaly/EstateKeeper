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

    /// <summary>The open plots this one is compared with, best estimated chance first, each clickable.</summary>
    private void DrawComparable(Opportunity target, IReadOnlyList<Opportunity> market, Core.Housing.BuyerType? buyer)
    {
        var comparable = PlotInsights.Comparable(target, market, buyer)
            .OrderByDescending(o => o.Outlook?.ProjectedChance ?? 0)
            .ToList();
        if (comparable.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No comparable open plots seen on this world right now.");
            return;
        }

        foreach (var other in comparable.Take(12))
        {
            var plot = other.Plot;
            var row = RowStart();
            ImGui.TextColored(Theme.Text, $"{HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal)} · Ward {plot.Ward} · Plot {plot.Plot}");
            var chance = other.Outlook?.ProjectedOddsText ?? other.Odds;
            Widgets.SameLineRight(ImGui.CalcTextSize(chance).X);
            ImGui.TextColored(Theme.Prediction, chance);
            if (RowClicked(row, $"{Gil.Full(plot.Price)} · {other.Reason}\nClick to show this plot."))
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
            }
        }

        if (comparable.Count > 12)
        {
            ImGui.TextColored(Theme.Faint, $"And {comparable.Count - 12} more in the Plots tab.");
        }

        ImGuiHelpers.ScaledDummy(2f);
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
            ImGui.TextColored(Theme.Prediction, chance);
            if (RowClicked(row, $"{Gil.Full(plot.Price)} · {alternative.Reason}\nClick to show this plot."))
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
            }
        }
    }

    /// <summary>
    /// Projected bidding activity for this lottery: counts reported for this plot (dots, dotted line from when entries
    /// opened), a dashed projection from the latest count to the likely final, and the expected range at the close as a
    /// shaded fan, with a labelled scale and "Now". The usual pattern for similar plots is only drawn, as its own line,
    /// when there's enough history to stand behind it.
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

        var period = projection.Growth.PeriodHours;
        var cycle = plugin.Store.Clock.CycleAt(now);
        var hoursLeftNow = Math.Clamp((cycle.ResultsStartAt - now).TotalHours, 0, period);

        // Everything is other players' entries, like the projection: take out the player's entries the count includes.
        var yoursCounted = o.Count.Reported is { } total && o.OthersNow is { } othersNow ? Math.Max(0, total - othersNow) : 0;
        var seen = plugin.Store.History.Data.Observations
            .Where(x => x.IsUsable && x.Phase == ObservedPhase.Entry && x.CycleStart == cycle.EntryStartsAt && live.IsAt(x.World, x.District, x.Ward, x.Plot))
            .Select(x => new CurvePoint((cycle.ResultsStartAt - x.ObservedAt).TotalHours, Math.Max(0, x.Entries - yoursCounted)))
            .ToList();
        if (o.OthersNow is { } others && o.Count.ReportedAt is { } reportedAt)
        {
            seen.Add(new CurvePoint((cycle.ResultsStartAt - reportedAt).TotalHours, others));
        }

        seen = seen.Where(p => p.HoursLeft >= 0 && p.HoursLeft <= period).OrderByDescending(p => p.HoursLeft).ToList();
        var latest = seen.Count > 0 ? seen[^1] : new CurvePoint(period, 0);

        var limited = projected.History is not { Confidence: >= 0.3 };
        var typical = limited ? null : PlotInsights.TypicalCurve(projection.Growth, PlotTraits.Of(live), o.Popularity, projected.Likely);

        ImGuiHelpers.ScaledDummy(6f);
        ImGui.TextColored(Theme.Text, "Projected bidding activity");
        ImGui.TextColored(Theme.Faint, limited ? "Illustrative forecast · Limited historical data" : "Forecast · based on past lotteries for similar plots");

        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();

        // Scale: round steps, at most about five gridlines.
        var top = Math.Max(1, Math.Max(projected.High, seen.Count == 0 ? 0 : (int)Math.Ceiling(seen.Max(p => p.Entries))));
        var step = NiceStep(top / 4.0);
        var axisTop = (int)(Math.Ceiling(top / step) * step);
        var labels = new List<(double Value, string Text)>();
        for (double v = 0; v <= axisTop + 0.001; v += step)
        {
            labels.Add((v, v.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        var axisWidth = labels.Max(l => ImGui.CalcTextSize(l.Text).X) + (6 * scale);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var plotTop = start.Y + line + (6 * scale); // room for "Now" and the expected label
        var plotHeight = 130 * scale;
        var left = start.X + axisWidth;
        var right = start.X + width - (4 * scale);
        var bottom = plotTop + plotHeight;

        Vector2 Point(double hoursLeft, double entries) => new(
            left + (float)((right - left) * (1 - Math.Clamp(hoursLeft / period, 0, 1))),
            bottom - (float)(plotHeight * Math.Clamp(entries / axisTop, 0, 1)));

        var grid = ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.9f));
        foreach (var (value, text) in labels)
        {
            var y = Point(period, value).Y;
            draw.AddLine(new Vector2(left, y), new Vector2(right, y), grid, 1);
            var textSize = ImGui.CalcTextSize(text);
            draw.AddText(new Vector2(left - textSize.X - (6 * scale), y - (textSize.Y / 2)), ImGui.GetColorU32(Theme.Faint), text);
        }

        var accent = Theme.Accent;
        var observed = Theme.Entry;
        var from = Point(latest.HoursLeft, latest.Entries);
        var closeLow = Point(0, projected.Low);
        var closeHigh = Point(0, projected.High);
        var closeLikely = Point(0, projected.Likely);

        // Expected range: a fan from the latest count out to the range at the close.
        draw.AddTriangleFilled(from, closeHigh, closeLow, ImGui.GetColorU32(Theme.WithAlpha(accent, 0.16f)));
        draw.AddLine(closeHigh, closeLow, ImGui.GetColorU32(accent), 4 * scale);

        // The usual pattern for similar plots, only when there's enough history behind it.
        if (typical is { Count: > 1 })
        {
            for (var i = 1; i < typical.Count; i++)
            {
                draw.AddLine(Point(typical[i - 1].HoursLeft, typical[i - 1].Entries), Point(typical[i].HoursLeft, typical[i].Entries), ImGui.GetColorU32(Theme.WithAlpha(Theme.Muted, 0.6f)), 1.5f * scale);
            }
        }

        // Observed counts: dotted from when entries opened, solid dots for each report.
        var previous = Point(period, 0);
        foreach (var point in seen)
        {
            var here = Point(point.HoursLeft, point.Entries);
            Dashed(draw, previous, here, ImGui.GetColorU32(Theme.WithAlpha(observed, 0.7f)), 2.5f * scale, 2.5f * scale, 4 * scale);
            previous = here;
        }

        // Projection: dashed from the latest count to the likely final.
        Dashed(draw, from, closeLikely, ImGui.GetColorU32(accent), 2.5f * scale, 8 * scale, 5 * scale);

        foreach (var point in seen)
        {
            draw.AddCircleFilled(Point(point.HoursLeft, point.Entries), 4.5f * scale, ImGui.GetColorU32(observed));
        }

        if (seen.Count > 0)
        {
            var reportedLabel = string.Create(CultureInfo.InvariantCulture, $"{latest.Entries:0} reported");
            var labelSize = ImGui.CalcTextSize(reportedLabel);
            var labelX = Math.Clamp(from.X - (labelSize.X / 2), left, right - labelSize.X);
            draw.AddText(new Vector2(labelX, from.Y - labelSize.Y - (6 * scale)), ImGui.GetColorU32(observed), reportedLabel);
        }

        // Now.
        var nowX = Point(hoursLeftNow, 0).X;
        Dashed(draw, new Vector2(nowX, plotTop), new Vector2(nowX, bottom), ImGui.GetColorU32(Theme.Muted), 1, 4 * scale, 3 * scale);
        var nowSize = ImGui.CalcTextSize("Now");
        draw.AddText(new Vector2(Math.Clamp(nowX - (nowSize.X / 2), left, right - nowSize.X), start.Y), ImGui.GetColorU32(Theme.Muted), "Now");

        // Expected range label at the close.
        var expected = OddsFormat.CountRange(projected.Low, projected.High) + " expected";
        var expectedSize = ImGui.CalcTextSize(expected);
        var expectedY = Math.Max(start.Y, closeHigh.Y - expectedSize.Y - (4 * scale));
        if (Math.Abs(nowX - (right - (expectedSize.X / 2))) < (expectedSize.X / 2) + nowSize.X)
        {
            expectedY = Math.Max(expectedY, start.Y + line + (2 * scale)); // keep clear of "Now"
        }

        draw.AddText(new Vector2(right - expectedSize.X, expectedY), ImGui.GetColorU32(accent), expected);

        ImGui.Dummy(new Vector2(width, bottom - start.Y + (4 * scale)));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + axisWidth);
        ImGui.TextColored(Theme.Faint, "Entries open");
        Widgets.SameLineRight(ImGui.CalcTextSize("Entries close").X);
        ImGui.TextColored(Theme.Faint, "Entries close");

        // Legend.
        void Key(Action<Vector2> swatch, string text)
        {
            var spot = ImGui.GetCursorScreenPos();
            swatch(spot + new Vector2(0, line / 2));
            ImGui.Dummy(new Vector2(14 * scale, line));
            ImGui.SameLine(0, 4 * scale);
            ImGui.TextColored(Theme.Faint, text);
            ImGui.SameLine(0, 14 * scale);
        }

        Key(p => draw.AddCircleFilled(p + new Vector2(5 * scale, 0), 4 * scale, ImGui.GetColorU32(observed)), "Reported count");
        Key(p => draw.AddLine(p, p + new Vector2(14 * scale, 0), ImGui.GetColorU32(accent), 2.5f * scale), "Projection");
        Key(p => draw.AddRectFilled(p - new Vector2(0, 5 * scale), p + new Vector2(14 * scale, 5 * scale), ImGui.GetColorU32(Theme.WithAlpha(accent, 0.25f))), "Expected range");
        if (typical is { Count: > 1 })
        {
            Key(p => draw.AddLine(p, p + new Vector2(14 * scale, 0), ImGui.GetColorU32(Theme.WithAlpha(Theme.Muted, 0.6f)), 1.5f * scale), "Usual for similar plots");
        }

        ImGui.NewLine();
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Faint, limited
            ? "Counts are other players' entries. With little history for plots like this, the line between now and the close is a straight-line guess; the shaded range shows how far the final count could land."
            : "Counts are other players' entries. The shaded range shows how far the final count could land.");
        ImGui.PopTextWrapPos();
    }

    /// <summary>A round step for a chart scale (1, 2, 5, 10, 20, 50...), at least 1.</summary>
    private static double NiceStep(double rough)
    {
        if (rough <= 1)
        {
            return 1;
        }

        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var fraction = rough / magnitude;
        return (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10) * magnitude;
    }

    /// <summary>Draws a dashed line from <paramref name="a"/> to <paramref name="b"/>.</summary>
    private static void Dashed(ImDrawListPtr draw, Vector2 a, Vector2 b, uint colour, float thickness, float dash, float gap)
    {
        var length = Vector2.Distance(a, b);
        if (length < 0.5f)
        {
            return;
        }

        var direction = (b - a) / length;
        for (var at = 0f; at < length; at += dash + gap)
        {
            draw.AddLine(a + (direction * at), a + (direction * Math.Min(at + dash, length)), colour, thickness);
        }
    }

    /// <summary>Opens the entry simulator filled in from a plot.</summary>
    private void OpenSimulator(LivePlot live, PlotOutlook o, Opportunity? opportunity, IReadOnlyList<Opportunity> market)
    {
        var similar = opportunity is null
            ? []
            : PlotInsights.BetterAlternatives(opportunity, market, 8)
                .Select(a => a.Outlook?.OthersAtClose?.Likely ?? 0)
                .ToList();
        plugin.Simulator.Open(live, o, opportunity?.Budget.Available, similar);
    }
}
