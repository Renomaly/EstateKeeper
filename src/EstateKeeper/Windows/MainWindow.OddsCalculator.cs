using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The odds calculator on House hunt's Plan (Renomaly approved lottery-strategy-concept.png, 2026-12-18): the chance with any
/// number of entries, all on one plot or spread out. A plot can fill in the others' entries.
/// </summary>
internal sealed partial class MainWindow
{
    private int calcOthers = 14;
    private int calcYours = 4;
    private PlotSpot? calcPlot;

    // The others' entries last filled in from the plot, so that the player can still change them.
    private int calcFilled = -1;

    /// <summary>The calculator, from a place on the page down. Returns where it ends.</summary>
    private float DrawOddsCalculator(Lettering pen, Budget? goal, float x, float y, float width, DateTimeOffset now, LotteryState state)
    {
        const string AnyPlot = "Any, with your own numbers";
        var entering = state.Phase == LotteryPhase.Entry;
        var plot = calcPlot is { } at ? plugin.Store.FindLive(at.World, at.District, at.Ward, at.Plot) : null;
        var form = new FormRows(pen, "plan.calculator", x, y, Math.Min(width, 620)) { Names = 112 };
        form.Name("Plot");
        using (var list = form.List("plot", form.Fit(plot is null ? AnyPlot : CalculatorPlot(plot), string.Empty)))
        {
            if (list)
            {
                if (ImGui.Selectable(AnyPlot, plot is null))
                {
                    calcPlot = null;
                }

                ChooseCalculatorPlot(plot, entering, now);
            }
        }

        form.Next();
        if (plot is not null && OthersOn(plot, !entering, now) is { } others && EntryTable.Knows(new StrategyPlot(plot, others)) && (int)Math.Round(others) is var fill && fill != calcFilled)
        {
            (calcFilled, calcOthers) = (fill, Math.Clamp(fill, 0, 300));
        }

        form.Name("Other entries");
        form.Slider("others", ref calcOthers, 0, Math.Max(200, calcOthers));
        form.Next();
        form.Name("Your entries");
        form.Slider("yours", ref calcYours, 1, 30);
        form.Next(4);

        var result = LotteryStrategy.Calculate(calcOthers, calcYours);
        form.Rule();
        form.Y += 6;
        form.Result(calcYours == 1 ? "One entry" : plot is null ? "All on one plot" : "All on this plot", LotteryStrategy.Percent(result.OneWin), $"{LotteryStrategy.Percent(1 - result.OneWin)} that {(calcYours == 1 ? "it doesn't win" : "none of them wins, and never two at once")}");
        if (calcYours > 1)
        {
            form.Result($"One each on {Figure(calcYours)} plots like it", LotteryStrategy.Percent(result.SpreadWin), $"{LotteryStrategy.Percent(1 - result.SpreadWin)} that none of them wins, {LotteryStrategy.Percent(result.SpreadTwoOrMore)} that two or more do");
        }

        form.Y += 6;
        List<string> notes = [];
        if (plot is not null)
        {
            notes.Add($"{(calcYours == 1 ? "The deposit is" : $"{Figure(calcYours)} deposits are")} {Gil.Short(calcYours * plot.Price)}.");
            if (goal is { IsHouse: true } && !HousingGoals.Wants(goal, plot))
            {
                notes.Add($"This plot doesn't fit {goal.Name}, so the ways above leave it out.");
            }
        }

        if (calcYours > 1)
        {
            notes.Add("With as many others everywhere, spreading out wins a little more often. A plot with fewer of them usually beats both.");
        }

        if (notes.Count > 0)
        {
            form.Text(string.Join(' ', notes), null, Theme.Muted);
        }

        return form.Y;
    }

    // The watched plots first, then the others with the fewest entries.
    private void ChooseCalculatorPlot(LivePlot? chosen, bool entering, DateTimeOffset now)
    {
        var all = plugin.Store.Data.LiveWorlds.SelectMany(w => w.Plots)
            .Where(p => p.IsLottery && (!entering || (p.Entries is not null && plugin.Store.Status(p, now) is { Status: PlotAvailabilityStatus.TakingEntries, CountIsCurrent: true })))
            .ToLookup(p => plugin.Store.Watchlist.Find(p.World, ToPlacard(p)) is not null);
        foreach (var (name, plots) in new[] { ("Watched", all[true]), ("Other plots", all[false].OrderBy(p => p.Entries ?? int.MaxValue).ThenBy(p => p.Price).Take(80)) })
        {
            var first = true;
            foreach (var plot in plots)
            {
                if (first)
                {
                    Widgets.GroupName(name);
                    first = false;
                }

                if (ImGui.Selectable($"{CalculatorPlot(plot)}##{PlotKey(plot)}", plot == chosen))
                {
                    (calcPlot, calcFilled) = (PlotSpot.Of(plot), -1);
                }
            }
        }
    }

    private static string CalculatorPlot(LivePlot plot) =>
        $"{HousingInfo.ShortAddress(plot.District, plot.Ward, plot.Plot)}, {plot.World}, {plot.Size}, {Gil.Short(plot.Price)}{(plot.Entries is { } n ? $", {EntriesText(n)}" : string.Empty)}";
}
