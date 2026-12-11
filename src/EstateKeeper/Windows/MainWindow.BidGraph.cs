using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Collector;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The bid graph on the plot details card: this lottery's entry count over the 5-day entry period, the expected range
/// at the close, and up to three earlier lotteries on the same plot drawn faintly behind it. Counts come from the
/// player's own history and the counts shipped with EstateKeeper.
/// </summary>
internal sealed partial class MainWindow
{
    // The curves are worked out from every stored count, so they are kept until the plot, the history or the minute changes.
    private (string Key, int Version, DateTimeOffset At, EntryCurve? Current, IReadOnlyList<EntryCurve> Past)? graphCache;

    private void DrawBidGraph(LivePlot live, PlotOutlook o, DateTimeOffset now)
    {
        var store = plugin.Store;
        var plotKey = PlotKey(live);
        if (graphCache is not { } cached || cached.Key != plotKey || cached.Version != store.History.Version || now - cached.At > TimeSpan.FromMinutes(1))
        {
            var curves = PlotCurves.For(live.World, live.District, live.Ward, live.Plot, store.History.Data.Observations ?? [], store.BundledCounts, store.Clock, now);
            cached = (plotKey, store.History.Version, now, curves.Current, curves.Past);
            graphCache = cached;
        }

        var (current, past) = (cached.Current, cached.Past);
        if (current is null && past.Count == 0)
        {
            return;
        }

        var cycle = store.Clock.CycleAt(now);
        var entryLength = (float)store.Clock.Rules.EntryLength.TotalHours;
        var elapsed = (float)Math.Clamp((now - cycle.EntryStartsAt).TotalHours, 0, entryLength);
        var mine = o.Yours.Submitted;
        var band = o.Count.EntriesOpen && o.OthersAtClose is { } close ? (Low: close.Low + mine, High: close.High + mine) : ((int Low, int High)?)null;

        // The scale fits everything drawn, with a little headroom, and at least 10 so a quiet plot doesn't look busy.
        var values = new List<int> { 10 };
        if (current is not null)
        {
            values.AddRange(current.Points.Select(p => p.Entries));
        }

        foreach (var c in past)
        {
            values.AddRange(c.Points.Select(p => p.Entries));
            if (c.Final is { } f)
            {
                values.Add(f);
            }
        }

        if (band is { } b)
        {
            values.Add(b.High);
        }

        var top = values.Max();
        top = (int)Math.Ceiling(top * 1.1 / 5.0) * 5;

        ImGui.TextColored(Theme.Muted, "Entries over the entry period");
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("This lottery's entry count as it was scanned, with the expected range at the close. Faint lines are this plot's last few lotteries.");
        }

        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X;
        var height = 110 * scale;
        var labelWidth = ImGui.CalcTextSize(top.ToString(CultureInfo.InvariantCulture)).X + (6 * scale);
        var origin = ImGui.GetCursorScreenPos();
        var plotMin = origin + new Vector2(labelWidth, 4 * scale);
        var plotMax = origin + new Vector2(width - (4 * scale), height - ImGui.GetTextLineHeight() - (4 * scale));
        var draw = ImGui.GetWindowDrawList();
        Vector2 At(double hours, double entries) => new(
            plotMin.X + ((plotMax.X - plotMin.X) * (float)Math.Clamp(hours / entryLength, 0, 1)),
            plotMax.Y - ((plotMax.Y - plotMin.Y) * (float)Math.Clamp(entries / top, 0, 1)));

        // Grid: 0, half and top on the left; one line per day along the bottom.
        var grid = ImGui.GetColorU32(Theme.Border);
        var labels = ImGui.GetColorU32(Theme.Faint);
        foreach (var value in new[] { 0, top / 2, top })
        {
            var y = At(0, value).Y;
            draw.AddLine(new Vector2(plotMin.X, y), new Vector2(plotMax.X, y), grid);
            var text = value.ToString(CultureInfo.InvariantCulture);
            draw.AddText(new Vector2(plotMin.X - ImGui.CalcTextSize(text).X - (4 * scale), y - (ImGui.GetTextLineHeight() / 2)), labels, text);
        }

        for (var day = 1; day <= (int)(entryLength / 24); day++)
        {
            var x = At(day * 24, 0).X;
            draw.AddLine(new Vector2(x, plotMin.Y), new Vector2(x, plotMax.Y), grid);
            var text = $"Day {day}";
            draw.AddText(new Vector2(x - ImGui.CalcTextSize(text).X, plotMax.Y + (2 * scale)), labels, text);
        }

        void Line(EntryCurve curve, Vector4 colour, float thickness, bool dots)
        {
            var points = curve.Points.Select(p => At(p.At.TotalHours, p.Entries)).ToList();
            if (curve.Final is { } final)
            {
                points.Add(At(entryLength, final));
            }

            var u32 = ImGui.GetColorU32(colour);
            for (var i = 1; i < points.Count; i++)
            {
                draw.AddLine(points[i - 1], points[i], u32, thickness);
            }

            if (dots)
            {
                foreach (var p in points)
                {
                    draw.AddCircleFilled(p, 2.5f * scale, u32);
                }
            }
        }

        foreach (var curve in past)
        {
            Line(curve, Theme.WithAlpha(Theme.Muted, 0.35f), 1.5f * scale, dots: false);
        }

        if (current is not null && o.Count.EntriesOpen)
        {
            // "Now" marker, then the expected range at the close as a bar on the right edge.
            var nowX = At(elapsed, 0).X;
            draw.AddLine(new Vector2(nowX, plotMin.Y), new Vector2(nowX, plotMax.Y), ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.35f)), 1f);
            if (band is { } range)
            {
                var low = At(entryLength, range.Low);
                var high = At(entryLength, range.High);
                draw.AddRectFilled(new Vector2(low.X - (5 * scale), high.Y), new Vector2(low.X, low.Y), ImGui.GetColorU32(Theme.WithAlpha(Theme.Prediction, 0.45f)), 2 * scale);
                if (current.Points.Count > 0)
                {
                    var last = current.Points[^1];
                    var from = At(last.At.TotalHours, last.Entries);
                    var middle = At(entryLength, (range.Low + range.High) / 2.0);
                    DashedLine(draw, from, middle, ImGui.GetColorU32(Theme.WithAlpha(Theme.Prediction, 0.6f)), scale);
                }
            }
        }

        if (current is not null)
        {
            Line(current, Theme.Entry, 2f * scale, dots: true);
        }

        ImGui.Dummy(new Vector2(width, height));
        if (ImGui.IsItemHovered())
        {
            var tip = new List<string>();
            if (current?.Points.Count > 0)
            {
                var last = current.Points[^1];
                tip.Add($"This lottery: {last.Entries} entries by day {(last.At.TotalHours / 24) + 1:0}");
            }

            if (band is { } r)
            {
                tip.Add($"Expected at the close: {r.Low}–{r.High}");
            }

            foreach (var c in past)
            {
                var claimed = c.ClaimedAfter is { } after ? $", claimed {Since(after - store.Clock.Rules.EntryLength)} after results opened" : string.Empty;
                tip.Add($"{c.CycleStart.ToLocalTime():d MMM}: {(c.Final ?? c.Points.LastOrDefault().Entries).ToString(CultureInfo.InvariantCulture)}{(c.Final is null ? "+" : string.Empty)} entries{claimed}");
            }

            Widgets.Tooltip(string.Join("\n", tip));
        }
    }

    private static string Since(TimeSpan span) =>
        span.TotalHours < 1 ? $"{Math.Max(1, (int)span.TotalMinutes)} min"
        : span.TotalHours < 48 ? $"{(int)span.TotalHours} h"
        : $"{(int)span.TotalDays} days";

    private static void DashedLine(ImDrawListPtr draw, Vector2 from, Vector2 to, uint colour, float scale)
    {
        var length = Vector2.Distance(from, to);
        if (length < 1)
        {
            return;
        }

        var step = 6 * scale;
        var direction = (to - from) / length;
        for (var d = 0f; d < length; d += step * 2)
        {
            draw.AddLine(from + (direction * d), from + (direction * Math.Min(d + step, length)), colour, 1.5f * scale);
        }
    }
}
