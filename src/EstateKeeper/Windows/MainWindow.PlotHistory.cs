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

        ImGui.SetNextWindowSize(new Vector2(380, 360) * ImGuiHelpers.GlobalScale, ImGuiCond.Appearing);
        var open = true;
        using var popup = ImRaii.PopupModal("Lottery history##plot-history", ref open);
        if (!popup)
        {
            if (!open)
            {
                historyPlot = null;
            }

            return;
        }

        ImGui.TextColored(Theme.Text, $"{target.Label}, {target.World}");
        var periods = PlotHistory.For(target.World, target.District, target.Ward, target.Plot, plugin.Store.History.Data, plugin.Store.SharedOutcomes);
        var finals = periods.Where(p => p.Final && p.Entries is not null).Select(p => p.Entries!.Value).ToList();
        ImGui.TextColored(Theme.Muted, finals.Count == 0
            ? "No finished lotteries recorded for this plot yet."
            : $"{finals.Count} finished {(finals.Count == 1 ? "lottery" : "lotteries")} · usually {Median(finals)} entries · from {finals.Min()} to {finals.Max()}");
        if (plugin.Store.Projection(now).HistoryOf(new PlotTraits(target.World, target.District, target.Ward, target.Plot, null, true, false)) is { History: { } record } && (record.Unsuccessful > 0 || record.Unclaimed > 0))
        {
            ImGui.TextColored(Theme.Faint, $"{record.Unsuccessful} with no entries · {record.Unclaimed} likely unclaimed by the winner");
        }

        ImGui.Separator();
        using (var list = ImRaii.Child("##history-list", new Vector2(-1, -ImGui.GetFrameHeightWithSpacing())))
        {
            if (list)
            {
                if (periods.Count == 0)
                {
                    Widgets.Hint("EstateKeeper keeps the final count of every lottery it sees for this plot. Check back after a results period.");
                }

                foreach (var period in periods)
                {
                    var local = TimeZoneInfo.ConvertTime(period.CycleStart, TimeZoneInfo.Local);
                    ImGui.TextColored(Theme.Text, $"{local:d MMM yyyy}");
                    ImGui.SameLine(110 * ImGuiHelpers.GlobalScale);
                    var text = period.Entries is not { } n ? "count not seen"
                        : period.Final ? $"{n} {(n == 1 ? "entry" : "entries")}"
                        : $"at least {n} (final count not seen)";
                    ImGui.TextColored(period.Final ? Theme.Text : Theme.Muted, text);
                    if (period.Shared)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Theme.Faint, "· shared history");
                    }
                }
            }
        }

        if (ImGui.Button("Close##plot-history"))
        {
            historyPlot = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private static int Median(List<int> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }
}
