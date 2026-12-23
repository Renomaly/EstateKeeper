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
            ImGui.OpenPopup("Lottery history##plot-history");
            openHistory = false;
        }

        if (historyPlot is not { } target)
        {
            return;
        }

        var open = true;
        using var question = Question.Ask("Lottery history##plot-history", "Lottery history", 400, ref open);
        if (!question)
        {
            if (!open)
            {
                historyPlot = null;
            }

            return;
        }

        const float Row = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var periods = PlotHistory.For(target.World, target.District, target.Ward, target.Plot, plugin.Store.History.Data, plugin.Store.SharedOutcomes);
        var finals = periods.Where(p => p.Final && p.Entries is not null).Select(p => p.Entries!.Value).ToList();
        Question.Tell($"{target.Label}, {target.World}");
        Question.Explain(finals.Count == 0
            ? "No finished lotteries recorded for this plot yet."
            : $"{finals.Count} finished {(finals.Count == 1 ? "lottery" : "lotteries")}, usually {Entries(Median(finals))}, from {finals.Min()} to {finals.Max()}");
        if (plugin.Store.Projection(now)?.HistoryOf(new PlotTraits(target.World, target.District, target.Ward, target.Plot, null, true, false)) is { History: { } record } && (record.Unsuccessful > 0 || record.Unclaimed > 0))
        {
            Question.Explain($"{record.Unsuccessful} with no entries, {record.Unclaimed} likely unclaimed by the winner");
        }

        ImGuiHelpers.ScaledDummy(4f);
        if (periods.Count == 0)
        {
            Question.Explain("EstateKeeper keeps the final count of every lottery it sees for this plot. Check back after a results period.");
        }
        else
        {
            using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            using var list = ImRaii.Child("##history-list", new Vector2(ImGui.GetContentRegionAvail().X, Math.Min(periods.Count, 8) * Row * scale));
            if (list)
            {
                foreach (var period in periods)
                {
                    var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                    var right = (ImGui.GetContentRegionAvail().X / scale) - (periods.Count > 8 ? 6 : 0);
                    Widgets.Rule(pen.At(0, 0), right * scale);
                    pen.Write(plugin.Fonts.Body, 0, (Row - 21) / 2, 21, Theme.Text, $"{TimeZoneInfo.ConvertTime(period.CycleStart, TimeZoneInfo.Local):d MMM yyyy}");
                    var (words, font, colour) = period.Entries is not { } n ? ("Count not seen", plugin.Fonts.Note, Theme.Muted)
                        : period.Final ? (Entries(n), plugin.Fonts.Strong, Theme.Text)
                        : ($"At least {n}, final count not seen", plugin.Fonts.Note, Theme.Muted);
                    pen.Right(font, right, (Row - 21) / 2, 21, colour, words);
                    ImGui.Dummy(new Vector2(right, Row) * scale);
                }
            }
        }

        if (Question.Answers(("Close", Answer.Plain)) is not null)
        {
            historyPlot = null;
            ImGui.CloseCurrentPopup();
        }

        static string Entries(int n) => n == 1 ? "1 entry" : $"{n:N0} entries";
    }

    private static int Median(List<int> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }
}
