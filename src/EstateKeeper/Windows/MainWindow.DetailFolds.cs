using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// Folded sections in the plot details (Renomaly chose "Folded sections", 2026-12-12): each lower section is one row with
/// its answer as a summary on the right; click to open. Open sections are remembered for every plot.
/// </summary>
internal sealed partial class MainWindow
{
    // The most plots in the list of similar ones. The Plots page has them all.
    private const int MostSimilar = 12;

    private bool FoldOpen(string id)
    {
        var toggled = plugin.Configuration.DetailsFoldsToggled.Contains(id);
        return id == "notes" ? !toggled : toggled;
    }

    /// <summary>Draws a section row (caret, title, summary on the right). Returns true when the section is open.</summary>
    private bool DetailFold(string id, string title, params IReadOnlyList<(string Text, Vector4 Colour)> summary)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var open = FoldOpen(id);
        var width = ImGui.GetContentRegionAvail().X;
        var height = (Theme.Display == Core.Look.DisplayOption.Immersive ? 34 : 28) * scale;
        var at = ImGui.GetCursorScreenPos();
        Widgets.Rule(at, width);
        bool clicked;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            clicked = ImGui.InvisibleButton($"##fold-{id}", new Vector2(width, height));
        }

#if TEST_COMMANDS
        Qa.TestHook.Press($"plots.fold.{id}", ref clicked, open ? "open" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        Widgets.Outline(at, at + new Vector2(width, height), 6 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var foot = pen.Foot(fonts.Medium, height / scale);
        pen.Arrow(open, foot, hovered ? Theme.Text : Theme.Middle);
        var free = (width / scale) - 16 - pen.Stand(fonts.Medium, 20, foot, Theme.Text, title);

        // The summary, right-aligned; it is the answer, so it stays visible whether the section is open or not. In a small
        // window only the parts of it that fit.
        List<Lettering.Words> parts = [];
        foreach (var (text, colour) in summary)
        {
            if (parts.Count > 0)
            {
                parts.Add(new(fonts.Note, Theme.Muted, ", "));
            }

            parts.Add(new(fonts.Note, colour, text));
        }

        while (parts.Count > 1 && pen.Width([.. parts]) > free)
        {
            parts.RemoveRange(parts.Count - 2, 2);
        }

        pen.Stand((width / scale) - pen.Width([.. parts]), foot, [.. parts]);
        if (clicked)
        {
            var toggled = plugin.Configuration.DetailsFoldsToggled;
            if (!toggled.Remove(id))
            {
                toggled.Add(id);
            }

            plugin.SaveConfiguration();
            open = !open;
        }

        if (open)
        {
            Space(5);
        }

        return open;
    }

    /// <summary>What a player asks for less often, each behind a line that opens, then the ways to the plot's past lotteries and to how this works.</summary>
    private void DrawPlotFolds(PlotSpot spot, LivePlot? live, PlotOutlook? outlook, Opportunity? offer, WatchedPlot? watched, float width, DateTimeOffset now)
    {
        // Once entries have closed there is nothing left to guess.
        var guess = live is not null && offer is not null && outlook is { Count.EntriesOpen: true };
        if (guess)
        {
            DrawPlotGuess(live!, outlook!, offer!, width, now);
        }

        if (watched is not null && DetailFold("notes", "Checklist and photos", AboutNotes(watched)))
        {
            DrawNotesBody(watched, spot.Key, now, ImGuiHelpers.GlobalScale);
            Space(4);
            DrawPhotoStrip(watched, spot.Key);
            Space(9);
        }

        if (guess)
        {
            if (DetailFold("yours", "Your entries in the count", outlook!.Yours.Submitted > 0 ? ($"{outlook.Yours.SubmittedCounted} of {outlook.Yours.Submitted}", Theme.Muted) : ("none yet", Theme.Muted)))
            {
                DrawYourEntries(live!, outlook, now);
                Space(9);
            }

            if (DetailFold("advanced", "How it's worked out"))
            {
                DrawAdvanced(outlook, now);
                Space(9);
            }
        }

        Widgets.Rule(ImGui.GetCursorScreenPos(), width * ImGuiHelpers.GlobalScale);
        Space(12);
        var history = Widgets.LinkText("Lottery history", "This plot's earlier lotteries, with their final counts.");
#if TEST_COMMANDS
        Qa.TestHook.Press("plots.history", ref history);
#endif
        if (history)
        {
            historyPlot = (spot.World, spot.District, spot.Ward, spot.Plot, HousingInfo.Address(spot.District, spot.Ward, spot.Plot));
            openHistory = true;
        }

        ImGui.SameLine(0, 20 * ImGuiHelpers.GlobalScale);
        if (Widgets.LinkText("How predictions work"))
        {
            plugin.OpenPredictionsHelp();
        }
    }

    /// <summary>How sure the chance is, and the plots that may have a better one.</summary>
    private void DrawPlotGuess(LivePlot live, PlotOutlook outlook, Opportunity offer, float width, DateTimeOffset now)
    {
        var market = OpportunitiesOf(live.World, now);
        var buyer = HousingGoals.PrimaryOf(plugin.Store.Data.Budgets)?.Buyer;
        var rank = PlotInsights.Competition(offer, market, buyer);
        if (DetailFold("sure", "How sure", [($"{PlotOutlook.Label(outlook.Confidence.Level).ToLowerInvariant()} confidence", Theme.Muted), .. rank is null ? [] : new[] { (LowerFirst(rank.Text), rank.Percentile <= 33 ? Theme.Good : Theme.Muted) }]))
        {
            DrawHowSure(live, outlook, rank, now);
            Space(9);
        }

        var better = PlotInsights.BetterAlternatives(offer, market, MostSimilar);
        if (DetailFold("similar", "Similar plots", better.Count > 0 ? ($"{better.Count} with a better chance", Theme.Good) : ("none with a better chance", Theme.Muted)))
        {
            var alike = PlotInsights.Comparable(offer, market, buyer).Where(o => !better.Contains(o)).OrderByDescending(o => o.Outlook?.ProjectedChance ?? 0).ToList();
            DrawSimilarPlots(outlook, better, alike, width, now);
            Space(9);
        }
    }

    private static string LowerFirst(string words) => words.Length == 0 ? words : char.ToLowerInvariant(words[0]) + words[1..];

    private IReadOnlyList<(string Text, Vector4 Colour)> AboutNotes(WatchedPlot watched)
    {
        List<string> about = [];
        if (watched.Want != PlotWant.Normal)
        {
            about.Add(WatchedPlot.NameOf(watched.Want).ToLowerInvariant());
        }

        if (Checklist.Count > 0)
        {
            about.Add($"{Checklist.Count(c => watched.MarkOf(c.Id) == ViewingMark.Yes)} of {Checklist.Count} ticked");
        }

        if (watched.Photos.Count > 0)
        {
            about.Add(watched.Photos.Count == 1 ? "1 photo" : $"{watched.Photos.Count} photos");
        }

        return [.. about.Select(a => (a, Theme.Muted))];
    }

    /// <summary>How far to trust the chance: how sure EstateKeeper is, how this plot compares, and what that rests on.</summary>
    private void DrawHowSure(LivePlot live, PlotOutlook outlook, CompetitionRank? rank, DateTimeOffset now)
    {
        CompareValue("Confidence", (PlotOutlook.Label(outlook.Confidence.Level), Theme.Text), string.Join("\n", outlook.Confidence.Reasons));
        if (rank is not null)
        {
            CompareValue("Next to similar plots", (rank.Text, rank.Percentile <= 33 ? Theme.Good : Theme.Text),
                $"The entries to expect, compared with {rank.Compared} similar plots on {live.World}: the same size, and open to the same buyers.");
        }

        CompareValue("Pace of entries", (PlotOutlook.Label(outlook.Trend), outlook.Trend switch
        {
            BiddingTrend.Accelerating or BiddingTrend.LateSurgeExpected => Theme.Caution,
            BiddingTrend.SlowerThanExpected => Theme.Good,
            _ => Theme.Text,
        }), TrendMeaning(outlook.Trend));
        CompareValue("Popularity", (PlotOutlook.Label(outlook.Popularity), Theme.Text),
            "How busy this plot was in past lotteries, compared with plots of the same size and buyers.");
        foreach (var row in PredictionReliability.For(outlook, plugin.Store.Projection(now)?.Performance))
        {
            CompareValue(row.Label, (row.Value, row.Tone switch
            {
                ReliabilityTone.Good => Theme.Good,
                ReliabilityTone.Caution => Theme.Caution,
                _ => Theme.Text,
            }), row.Tip);
        }

        CompareValue("Based on", (outlook.BasisCount ?? "This lottery's entries", Theme.Text), string.Join("\n", [outlook.Basis, .. outlook.Notes]));
        Space(2);
        Widgets.WrappedText(Theme.Muted, outlook.Insight);
    }

    /// <summary>The plots of the same size for the same buyers, those with a clearly better chance first. A click opens one.</summary>
    private void DrawSimilarPlots(PlotOutlook outlook, IReadOnlyList<Opportunity> better, List<Opportunity> alike, float width, DateTimeOffset now)
    {
        if (better.Count > 0)
        {
            Widgets.GroupName("With a better chance");
            DrawPlots(better);
        }

        if (alike.Count > 0)
        {
            Widgets.GroupName(better.Count > 0 ? "Others like it" : "Plots like it");
            DrawPlots(alike.Take(Math.Max(3, MostSimilar - better.Count)));
        }

        if (better.Count + alike.Count == 0)
        {
            Widgets.WrappedText(Theme.Muted, "No other plot of this size is for sale to the same buyers right now.");
        }
        else if (outlook.Supply is { Known: true, UsualComparable: { } usual })
        {
            Widgets.Note($"{Figure(outlook.Supply.Comparable)} for sale in this lottery, usually {usual:0.#}");
        }

        void DrawPlots(IEnumerable<Opportunity> plots)
        {
            using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            foreach (var plot in plots)
            {
                DrawSimilarPlot(plot, width, now);
            }

            Space(5);
        }
    }

    private void DrawSimilarPlot(Opportunity other, float width, DateTimeOffset now)
    {
        const float tall = 32;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var plot = PlotSpot.Of(other.Plot);
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var clicked = ImGui.InvisibleButton($"##similar-{plot.Key}", new Vector2(width, tall) * scale);
        if (ImGui.IsItemHovered())
        {
            draw.AddRectFilled(pen.At(-6, 0), pen.At(width + 6, tall), ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface2, 0.6f)), 9 * scale);
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(pen.At(-6, 0), pen.At(width + 6, tall), 9 * scale);
        Widgets.Disc(plot.District, pen.At(0, (tall - 22) / 2), 22 * scale);
        var read = ReadHunt(HuntPlot.Of(other.Plot), 0, false, now);
        var end = DrawHuntChance(pen, fonts.Strong, width, 0, tall, read, HuntAlign.Right) - 12;
        var x = pen.Write(fonts.Medium, 31, 0, tall, Theme.Text, AddressOf(plot, shortForm: true));
        var about = $"{Gil.Short(other.Plot.Price)}, {read.Count}";
        if (x + 10 + pen.Width(fonts.Note, about) <= end)
        {
            pen.Write(fonts.Note, x + 10, 0, tall, Theme.Muted, about);
        }

        if (!clicked)
        {
            return;
        }

        // In the main window the plot opens in place of this one, and so it does in a window of its own.
        if (inPlotWindow)
        {
            Details.Open(plot.World, plot.District, plot.Ward, plot.Plot);
        }
        else
        {
            Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
        }
    }

    /// <summary>The player's own entries on the plot, and whether the count that's shown already has them.</summary>
    private void DrawYourEntries(LivePlot live, PlotOutlook o, DateTimeOffset now)
    {
        var store = plugin.Store;
        var scale = ImGuiHelpers.GlobalScale;
        var assumption = store.AssumptionFor(live.World, live.District, live.Ward, live.Plot, now);
        var recorded = store.Entries.InCycle(now).Count(e => live.IsAt(e.World, e.District, e.Ward, e.Plot));
        var changed = false;
        Widgets.WrappedText(Theme.Muted, "Your own entries never count against you. EstateKeeper takes them out of the count to work out the chance.");

        var submitted = assumption?.Submitted ?? recorded;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Entries you made here");
        if (assumption?.Submitted is not null)
        {
            ImGui.SameLine(0, 10 * scale);
            ImGui.AlignTextToFramePadding();
            if (Widgets.LinkText($"Use the {recorded} recorded"))
            {
                store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Submitted = null;
                changed = true;
            }
        }

        Widgets.SameLineRight(Widgets.StepperWidth(submitted));
        if (Widgets.Stepper("submitted", ref submitted, 0, 60, inForm: true))
        {
            store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Submitted = submitted;
            changed = true;
        }

        var counted = assumption?.Counted ?? CountedChoice.Auto;
        string Name(CountedChoice c) => c switch
        {
            CountedChoice.Yes => "All of them",
            CountedChoice.No => "None yet",
            _ => $"Work it out, {o.Yours.SubmittedCounted} of {o.Yours.Submitted}",
        };
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Already in the count");
        Widgets.HoverTip("An entry is in the count when the count was read after you recorded the entry.");
        Widgets.SameLineRight(Widgets.PlainComboWidth(Name(counted)));
        using (var combo = Widgets.PlainCombo("##counted", Name(counted)))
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

        if (changed)
        {
            store.Data.OddsAssumptions.RemoveAll(a => a.IsDefault);
            HuntChanged();
        }
    }

    /// <summary>The model's own workings, for whoever wants to check them.</summary>
    private void DrawAdvanced(PlotOutlook o, DateTimeOffset now)
    {
        var model = plugin.Store.Projection(now);
        void Line(string text) => Widgets.WrappedText(Theme.Muted, text);
        if (o.OthersAtClose is { } p)
        {
            Line($"Most likely final count from other players: {p.Likely} (range {OddsFormat.CountRange(p.Low, p.High)}).");
            if (p.History is { } h)
            {
                Line($"Plots like this usually end with about {Math.Round(h.Typical)} ({OddsFormat.CountRange((int)Math.Round(h.Low), (int)Math.Round(h.High))}){(h.Basis.Length > 0 ? $", from {h.Basis}" : string.Empty)}.");
            }

            if (p.CountKnown)
            {
                Line($"How much this lottery's count decided it: {Math.Round(p.CurrentWeight * 100)}%. History did the rest.");
            }

            if (o.ProjectedChance is { } overall)
            {
                Line($"Overall chance at the close: {OddsFormat.Percent(overall)}, averaged over every likely final count.");
            }

            Line(model?.Performance?.For(p.HoursLeft) is { Reliable: true } measured
                ? $"Range width checked against {measured.Lotteries} finished lotteries at this stage of the lottery."
                : "Not enough finished lotteries yet to check range widths at this stage, so ranges use the model's own spread.");
        }

        foreach (var condition in o.Conditions)
        {
            Line(condition);
        }

        Line(o.OthersAtClose?.Supply is { Applied: true } supply
            ? $"Housing supply: {supply.Reason} (x{supply.Factor:0.00} on what history expects)."
            : model?.UsesSupply == true
                ? $"Housing supply: no adjustment. {o.OthersAtClose?.Supply?.Reason}"
                : "Housing supply: not used yet. It's only switched on once finished lotteries show it makes projections better.");
        Line($"Confidence: {string.Join(" ", o.Confidence.Reasons)}");
        Line(PredictionReliability.Footnote);
        Widgets.Note($"Model {EntryProjection.ModelVersion}");
    }

    private static string TrendMeaning(BiddingTrend trend) => trend switch
    {
        BiddingTrend.Accelerating => "Entries are coming in faster than this plot's history expects at this point in the lottery.",
        BiddingTrend.SlowerThanExpected => "Entries are coming in slower than this plot's history expects at this point in the lottery.",
        BiddingTrend.LateSurgeExpected => "Plots like this have usually drawn a large share of their entries in the last day or two.",
        BiddingTrend.Steady => "Entries are coming in about as fast as history expects.",
        _ => "Needs two recent counts a couple of hours apart in this lottery to judge.",
    };
}
