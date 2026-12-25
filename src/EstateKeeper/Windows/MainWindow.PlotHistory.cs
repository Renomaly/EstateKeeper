using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>A plot's past lotteries with dates, from the player's own history and the history shipped with EstateKeeper.</summary>
internal sealed partial class MainWindow
{
    private (string World, ResidentialDistrict District, int Ward, int Plot, string Label)? historyPlot;
    private bool openHistory;

    private void DrawPlotHistory(DateTimeOffset now)
    {
        if (openHistory)
        {
            Question.Open("Lottery history##plot-history");
            openHistory = false;
        }

        if (historyPlot is not { } target)
        {
            return;
        }

        var open = true;
        using var question = Question.Ask("Lottery history##plot-history", "Lottery history", 500, ref open);
        if (!question)
        {
            if (!open)
            {
                historyPlot = null;
            }

            return;
        }

        var past = PastOf(target.World, target.District, target.Ward, target.Plot, now);
        var date = past.Since is { } since ? $"{TimeZoneInfo.ConvertTime(since, TimeZoneInfo.Local):d MMMM yyyy}" : null;
        Question.Tell($"{target.Label}, {target.World}");
        ImGuiHelpers.ScaledDummy(2f);
        Widgets.GroupName("This plot");
        Question.Explain(past.Here.Count > 0 ? Usual(past.Here)
            : date is null ? "None on record yet." : $"None on record since {date}, when the history starts.");
        if (plugin.Store.Projection(now)?.HistoryOf(new PlotTraits(target.World, target.District, target.Ward, target.Plot, null, true, false)) is { History: { } record } && (record.Unsuccessful > 0 || record.Unclaimed > 0))
        {
            Question.Explain($"{record.Unsuccessful} with no entries, {record.Unclaimed} likely unclaimed by the winner");
        }

        Periods("here", past.Here, _ => null);
        var centre = plugin.Worlds.DataCenterOf(target.World);
        var far = past.Here.Count + past.Wards.Count == 0 && past.Worlds.Count > 0;
        ImGuiHelpers.ScaledDummy(6f);
        Widgets.GroupName(far ? $"The same plot on other {centre} worlds" : "The same plot in other wards");
        Question.Explain(far ? Usual(past.Worlds) : past.Wards.Count > 0 ? Usual(past.Wards) : "None on record there either.");
        Periods("elsewhere", far ? past.Worlds : past.Wards, p => far ? $"{p.World}, Ward {p.Ward}, Plot {p.Plot}" : $"Ward {p.Ward}, Plot {p.Plot}");
        if (far || past.Wards.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Question.Explain($"Every ward has the same plots, and plots 31 to 60 repeat plots 1 to 30. So plot {PlotHistory.OtherHalf(target.Plot)} counts here too.");
        }

        if (Question.Answers(("Close", Answer.Plain)) is not null)
        {
            historyPlot = null;
            Question.Close();
        }
    }

    // The plot whose lotteries were looked up last, with how far the player's own history was.
    private (string World, ResidentialDistrict District, int Ward, int Plot, int Version, PlotPast Past)? pastLooked;

    private PlotPast PastOf(string world, ResidentialDistrict district, int ward, int plot, DateTimeOffset now)
    {
        var store = plugin.Store;
        if (pastLooked is { } last && (last.World, last.District, last.Ward, last.Plot, last.Version) == (world, district, ward, plot, store.History.Version))
        {
            return last.Past;
        }

        var centre = plugin.Worlds.DataCenterOf(world);
        var past = PlotHistory.For(world, district, ward, plot, store.History.Data, store.SharedOutcomes, store.BundledCounts.Observations, w => centre.Length > 0 && plugin.Worlds.DataCenterOf(w) == centre, now);
        pastLooked = (world, district, ward, plot, store.History.Version, past);
        return past;
    }

    // "3 lotteries, usually 12 entries, from 4 to 15": the last two from final counts alone.
    private static string Usual(IReadOnlyList<PlotPeriod> periods)
    {
        var finals = periods.Where(p => p is { Final: true, Entries: not null }).Select(p => p.Entries!.Value).ToList();
        var lotteries = periods.Count == 1 ? "1 lottery" : $"{periods.Count} lotteries";
        return finals.Count switch
        {
            0 => $"{lotteries}, final count not seen",
            1 => $"{lotteries}, {EntriesOf(finals[0])}",
            _ => $"{lotteries}, usually {EntriesOf(Median(finals))}, from {finals.Min():N0} to {finals.Max():N0}",
        };
    }

    // Finished lotteries, one on each row: when, where, for whom, and how many entries.
    private void Periods(string id, IReadOnlyList<PlotPeriod> periods, Func<PlotPeriod, string?> where)
    {
        const float Row = 30;
        const float Place = 104;
        const int Most = 5;
        if (periods.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        var scale = ImGuiHelpers.GlobalScale;
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        using var list = ImRaii.Child($"##history-{id}", new Vector2(ImGui.GetContentRegionAvail().X, (periods.Count > Most ? Most + 0.5f : periods.Count) * Row * scale));
        if (!list)
        {
            return;
        }

        foreach (var period in periods)
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            var right = (ImGui.GetContentRegionAvail().X / scale) - (periods.Count > Most ? 6 : 0);
            Widgets.Rule(pen.At(0, 0), right * scale);
            var top = (Row - 21) / 2;
            pen.Write(plugin.Fonts.Body, 0, top, 21, Theme.Text, $"{TimeZoneInfo.ConvertTime(period.CycleStart, TimeZoneInfo.Local):d MMM yyyy}");
            if (where(period) is { } place)
            {
                pen.Write(plugin.Fonts.Note, Place, top, 21, Theme.Muted, place);
                Buyers.Draw(pen, Place + pen.Width(plugin.Fonts.Note, place) + 10, Row / 2, period.Personal == true, period.FreeCompany == true, Theme.Muted);
            }

            var (words, font, colour) = period switch
            {
                { Final: true, Entries: { } n } => (EntriesOf(n), plugin.Fonts.Strong, Theme.Text),
                { Entries: > 0 and { } n } => ($"At least {n:N0}", plugin.Fonts.Note, Theme.Muted),
                _ => ("Count not seen", plugin.Fonts.Note, Theme.Muted),
            };
            pen.Right(font, right, top, 21, colour, words);
            ImGui.Dummy(new Vector2(right, Row) * scale);
        }
    }

    private static string EntriesOf(int n) => n == 1 ? "1 entry" : $"{n:N0} entries";

    private static int Median(List<int> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }
}
