using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Collector;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Windows;

/// <summary>
/// How a plot's entries grow (Renomaly approved the Daylight mock-ups, 2026-12-23): solid from none on the first day to the
/// last count, then dashed to what to expect at the close, with the likely range behind it. Up to three earlier lotteries of
/// the same plot stand behind it as faint lines. Counts come from the player's own history and the ones shipped with
/// EstateKeeper.
/// </summary>
internal sealed partial class MainWindow
{
    // The curves are worked out from every stored count, so they're kept until the history or the minute changes. The main
    // window and a plot's own window can show two plots at the same time.
    private readonly Dictionary<string, (int Version, DateTimeOffset At, EntryCurve? Current, IReadOnlyList<EntryCurve> Past)> entryCurves = [];

    private (EntryCurve? Current, IReadOnlyList<EntryCurve> Past) CurvesOf(LivePlot live, DateTimeOffset now)
    {
        var store = plugin.Store;
        var key = PlotKey(live);
        if (!entryCurves.TryGetValue(key, out var kept) || kept.Version != store.History.Version || now - kept.At > TimeSpan.FromMinutes(1))
        {
            if (entryCurves.Count > 8)
            {
                entryCurves.Clear();
            }

            var (current, past) = PlotCurves.For(live.World, live.District, live.Ward, live.Plot, store.History.Data.Observations ?? [], store.BundledCounts, store.Clock, now);
            entryCurves[key] = kept = (store.History.Version, now, current, past);
        }

        return (kept.Current, kept.Past);
    }

    /// <summary>Draws the graph, unless nothing at all is known about the plot's entries.</summary>
    /// <param name="live">The plot.</param>
    /// <param name="outlook">What is expected of it.</param>
    /// <param name="width">How wide it is, at 100% UI scale.</param>
    /// <param name="tall">How tall it is.</param>
    /// <param name="now">The time.</param>
    private void DrawEntryGraph(LivePlot live, PlotOutlook outlook, float width, float tall, DateTimeOffset now)
    {
        const float top = 12;
        const float foot = 22;
        var scale = ImGuiHelpers.GlobalScale;
        var font = plugin.Fonts.Note;
        var cycle = plugin.Store.Clock.CycleAt(now);
        var length = cycle.ResultsStartAt - cycle.EntryStartsAt;
        var (current, past) = CurvesOf(live, now);
        var open = outlook.Count.EntriesOpen;
        var read = ReadingsOf(current, outlook, now - cycle.EntryStartsAt, length);
        var likely = open ? outlook.Projected?.Likely : null;
        var range = likely is null ? null : outlook.ExpectedTotal;
        if (read.Count == 1 && range is null && past.Count == 0)
        {
            return;
        }

        // It reaches a little higher than anything on it.
        var scales = EntryScale.For(1.09 * Math.Max(
            Math.Max(read[^1].Entries, range?.High ?? 0),
            past.Select(c => Math.Max(c.Final ?? 0, c.Points.Count > 0 ? c.Points[^1].Entries : 0)).DefaultIfEmpty().Max()));
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var last = read[^1];
        var guess = range is { } r ? Math.Clamp(likely ?? 0, r.Low, r.High) : 0;
        var words = range is not null ? $"{Figure(guess)} at close" : !open && read.Count > 1 ? $"{Figure(last.Entries)} in the end" : string.Empty;
        var between = range is { } b && b.Low != b.High ? $"likely {OddsFormat.CountRange(b.Low, b.High)}" : string.Empty;
        var left = Math.Max(26, scales.Lines.Max(l => pen.Width(font, Figure(l))) + 10);
        var right = width - Math.Max(words.Length > 0 ? 92 : 8, Math.Max(pen.Width(font, words), pen.Width(font, between)) + 14);
        float X(double at) => left + ((right - left) * (float)at);
        float Y(double entries) => top + ((tall - top - foot) * (1 - (float)(entries / scales.Top)));

        foreach (var line in scales.Lines)
        {
            var y = Y(line);
            Widgets.Rule(pen.At(left, y), (right - left) * scale);
            pen.Right(font, left - 8.5f, y - 9.5f, 18.9f, Theme.Muted, Figure(line));
        }

        foreach (var day in EntryScale.Days(cycle.EntryStartsAt, cycle.ResultsStartAt, TimeZoneInfo.Local))
        {
            var wide = pen.Width(font, day.Name);
            if (wide + 6 <= X(day.To) - X(day.From))
            {
                pen.Write(font, X(day.Middle) - (wide / 2), tall - 18.9f, 18.9f, Theme.Muted, day.Name);
            }
        }

        var draw = ImGui.GetWindowDrawList();
        void Line(IEnumerable<(double At, int Entries)> points, Vector4 ink, float thick)
        {
            foreach (var (at, entries) in points)
            {
                draw.PathLineTo(pen.At(X(at), Y(entries)));
            }

            draw.PathStroke(ImGui.GetColorU32(ink), ImDrawFlags.None, thick * scale);
        }

        // A dot has a ring of the page's colour, so that it stands clear of the lines that meet in it.
        void Dot(double at, double entries, float size, Vector4 ink)
        {
            draw.AddCircleFilled(pen.At(X(at), Y(entries)), (size + 1) * scale, ImGui.GetColorU32(Theme.Background));
            draw.AddCircleFilled(pen.At(X(at), Y(entries)), (size - 1) * scale, ImGui.GetColorU32(ink));
        }

        foreach (var lottery in past)
        {
            Line([(0, 0), .. lottery.Points.Select(p => (Math.Clamp(p.At / length, 0, 1), p.Entries)), .. lottery.Final is { } final ? [(1, final)] : Array.Empty<(double, int)>()], Theme.WithAlpha(Theme.Pale, 0.3f), 1.5f);
        }

        if (range is { } likelyRange)
        {
            var (from, to) = (pen.At(X(last.At), Y(last.Entries)), pen.At(X(1), Y(guess)));
            draw.AddTriangleFilled(from, pen.At(X(1), Y(likelyRange.High)), pen.At(X(1), Y(likelyRange.Low)), ImGui.GetColorU32(Theme.WithAlpha(Theme.Prediction, 0.22f)));
            DashedLine(draw, from, to, ImGui.GetColorU32(Theme.Prediction), scale);
        }

        if (read.Count > 1)
        {
            Line(read, Theme.Text, 2);
            Dot(last.At, last.Entries, 5, Theme.Text);
        }

        if (range is not null)
        {
            Dot(1, guess, 4.5f, Theme.Prediction);
            if (read.Count > 1)
            {
                // The count's own number stands over its dot, and further to the left where the guess would run through it.
                var text = outlook.Freshness == CountFreshness.Recent ? $"{Figure(last.Entries)} now" : Figure(last.Entries);
                var wide = pen.Width(font, text);
                var (run, rise) = (X(1) - X(last.At), Y(last.Entries) - Y(guess));
                var end = Math.Min(X(last.At) + Math.Min(wide / 2, rise > 0 ? 9 * run / rise : wide), right - 6);
                pen.Write(font, Math.Max(left + 2, end - wide), Y(last.Entries) - 27, 18.9f, Theme.Text, text);
            }
        }

        if (words.Length > 0)
        {
            var y = Y(range is null ? last.Entries : guess);
            pen.Write(font, right + 12, y - 14, 18.9f, Theme.Text, words);
            pen.Write(font, right + 12, y + 3, 18.9f, Theme.Muted, between);
        }

        Space(tall, width);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(AboutEntries(read, past, range, cycle.EntryStartsAt, length));
        }
    }

    // Every count of this lottery, from none when entries opened. The words over the graph have the newest one.
    private static List<(double At, int Entries)> ReadingsOf(EntryCurve? curve, PlotOutlook outlook, TimeSpan gone, TimeSpan length)
    {
        List<(double At, int Entries)> read = [(0, 0)];
        var reported = outlook.Count.Reported;
        foreach (var (at, entries) in curve?.Points ?? [])
        {
            if (entries <= (reported ?? int.MaxValue))
            {
                read.Add((Math.Clamp(at / length, 0, 1), entries));
            }
        }

        if (reported is { } newest)
        {
            var at = outlook.Count.EntriesOpen ? Math.Clamp((gone - (outlook.CountAge ?? TimeSpan.Zero)) / length, 0, 1) : 1;
            if (at > read[^1].At || newest > read[^1].Entries)
            {
                read.Add((Math.Max(at, read[^1].At), newest));
            }
        }

        return read;
    }

    private static string AboutEntries(List<(double At, int Entries)> read, IReadOnlyList<EntryCurve> past, (int Low, int High)? range, DateTimeOffset start, TimeSpan length)
    {
        static string Entries(int count) => $"{Figure(count)} {(count == 1 ? "entry" : "entries")}";
        List<string> about = [];
        about.AddRange(read.Skip(1).TakeLast(6).Select(r => $"{(start + (r.At * length)).ToLocalTime().ToString("ddd h:mm tt", CultureInfo.InvariantCulture)}: {Entries(r.Entries)}"));
        if (range is { } likely)
        {
            about.Add($"Expected at the close: {(likely.Low == likely.High ? Entries(likely.Low) : $"{Figure(likely.Low)} to {Entries(likely.High)}")}");
        }

        if (past.Count > 0)
        {
            about.Add(string.Empty);
            about.Add(past.Count == 1 ? "The faint line is its last lottery:" : "The faint lines are its earlier lotteries:");
        }

        foreach (var lottery in past)
        {
            var claimed = lottery.ClaimedAfter is { } after ? $", claimed {Since(after - length)} after the results" : string.Empty;
            var final = lottery.Final ?? lottery.Points.LastOrDefault().Entries;
            about.Add($"{lottery.CycleStart.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture)}: {(lottery.Final is null ? "at least " : string.Empty)}{Entries(final)}{claimed}");
        }

        return string.Join("\n", about);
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

        var step = 5 * scale;
        var direction = (to - from) / length;
        for (var d = 0f; d < length; d += step * 2)
        {
            draw.AddLine(from + (direction * d), from + (direction * Math.Min(d + step, length)), colour, 2 * scale);
        }
    }
}
