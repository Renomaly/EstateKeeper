using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// The Compare page of the Plots tab: up to three watched plots side by side, one column each, so a shortlist can be
/// weighed on price, entries, chance and fit without opening each plot in turn.
/// </summary>
internal sealed partial class MainWindow
{
    private const int CompareSlots = 3;

    private void DrawCompare(DateTimeOffset now)
    {
        var config = plugin.Configuration;
        var watched = plugin.Store.Watchlist.All;
        if (watched.Count == 0)
        {
            Widgets.Hint("Compare works on your Watchlist. Star up to three plots in Browse plots, then compare them here side by side.");
            return;
        }

        // The chosen plots, in order, skipping any no longer watched. Until the player picks, the first three watched.
        var chosen = (config.ComparePlots ?? watched.Take(CompareSlots).Select(p => p.Id).ToList())
            .Select(id => watched.FirstOrDefault(p => p.Id == id))
            .OfType<WatchedPlot>()
            .Distinct()
            .Take(CompareSlots)
            .ToList();

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Faint, $"Up to {CompareSlots} plots from your Watchlist, side by side.");
        ImGuiHelpers.ScaledDummy(2f);

        var columns = chosen.Count + (chosen.Count < CompareSlots && watched.Count > chosen.Count ? 1 : 0);
        if (columns == 0)
        {
            columns = 1;
        }

        List<WatchedPlot>? changed = null;
        var rows = chosen.Select(p => CompareColumn.Of(this, p, now)).ToList();

        // The best estimated chance among the plots that are open, to pick it out.
        var best = rows.Where(r => r.Outlook?.ProjectedChance is not null).Select(r => r.Outlook!.ProjectedChance!.Value).DefaultIfEmpty(-1).Max();

        using (var table = ImRaii.Table("##compare", columns + 1, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX))
        {
            if (!table)
            {
                return;
            }

            ImGui.TableSetupColumn("##compare-labels", ImGuiTableColumnFlags.WidthFixed, 150 * ImGuiHelpers.GlobalScale);
            for (var i = 0; i < columns; i++)
            {
                ImGui.TableSetupColumn($"##compare-{i}", ImGuiTableColumnFlags.WidthStretch);
            }

            // Header row: each plot's name with a picker to swap or remove it, then "Add a plot" in a spare column.
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            for (var i = 0; i < columns; i++)
            {
                ImGui.TableNextColumn();
                var current = i < chosen.Count ? chosen[i] : null;
                if (current is not null)
                {
                    Widgets.DistrictIcon(current.District);
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.Text, HousingInfo.Name(current.District));
                    ImGui.TextColored(Theme.Muted, $"Ward {current.Ward} · Plot {current.Plot}" + (config.WatchedWorlds.Count > 1 ? $" · {current.World}" : string.Empty));
                }

                ImGui.SetNextItemWidth(-1);
                using var combo = ImRaii.Combo($"##compare-pick-{i}", current is null ? "Add a plot" : "Change", ImGuiComboFlags.HeightLarge);
                if (!combo)
                {
                    continue;
                }

                foreach (var plot in watched)
                {
                    var taken = chosen.Contains(plot) && plot != current;
                    if (ImGui.Selectable($"{plot.Label}{(config.WatchedWorlds.Count > 1 ? $" ({plot.World})" : string.Empty)}##compare-{i}-{plot.Id}", plot == current, taken ? ImGuiSelectableFlags.Disabled : ImGuiSelectableFlags.None))
                    {
                        changed = [.. chosen];
                        if (current is null)
                        {
                            changed.Add(plot);
                        }
                        else
                        {
                            changed[i] = plot;
                        }
                    }
                }

                if (current is not null)
                {
                    ImGui.Separator();
                    if (ImGui.Selectable($"Remove from comparison##compare-remove-{i}"))
                    {
                        changed = [.. chosen];
                        changed.RemoveAt(i);
                    }
                }
            }

            void Row(string label, Func<CompareColumn, (string Text, Vector4 Colour)> value, Func<CompareColumn, string?>? tip = null, bool clock = false)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Muted, label);
                foreach (var row in rows)
                {
                    ImGui.TableNextColumn();
                    var (text, colour) = value(row);
                    if (clock && text != "—")
                    {
                        ClockAge(text, colour);
                    }
                    else
                    {
                        ImGui.PushTextWrapPos(0);
                        ImGui.TextColored(colour, text);
                        ImGui.PopTextWrapPos();
                    }
                    if (tip?.Invoke(row) is { Length: > 0 } t && ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(t);
                    }
                }

                // The spare "Add a plot" column stays empty.
                for (var i = rows.Count; i < columns; i++)
                {
                    ImGui.TableNextColumn();
                }
            }

            var none = ("—", Theme.Faint);
            Row("Size", r => (r.Plot.Size.ToString(), Theme.Text));
            Row("Price", r => (r.Price > 0 ? $"{Gil.Short(r.Price)} gil" : "—", Theme.Text));
            Row("Open to", r => (Buyers(r), Theme.Text));
            Row("Status", r => r.Live is null ? ("Not for sale right now", Theme.Faint)
                : !r.Live.IsLottery ? ("First come, first served", Theme.Text)
                : r.Outlook?.Count.EntriesOpen == true ? ("Accepting entries", Theme.Entry)
                : ("Results period", Theme.Results));
            Row("Entries", r => r.Outlook?.Count.Reported is { } n
                ? ($"{n.ToString(CultureInfo.InvariantCulture)} {(n == 1 ? "entry" : "entries")}", Theme.Text)
                : none);
            Row("Scanned", r => r.Outlook?.CountAge is { } age
                ? (OddsFormat.Ago(age), r.Outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Text)
                : none, clock: true);
            Row("Expected entries", r => r.Outlook is { Count.EntriesOpen: true, ExpectedTotal: not null } o ? (o.ProjectedText, Theme.Text) : none);
            Row("Estimated chance", r => r.Outlook switch
            {
                { Count.EntriesOpen: true, ProjectedChance: { } c } o => (o.ProjectedOddsText, c >= best && rows.Count > 1 ? Theme.Good : Theme.Prediction),
                { Count.EntriesOpen: false, CurrentChance: not null } o => (o.CurrentOddsText, Theme.Text),
                _ => none,
            });
            Row("Confidence", r => r.Outlook is { Count.EntriesOpen: true } o ? (PlotOutlook.Label(o.Confidence.Level), Theme.Text) : none);
            Row("Popularity", r => r.Outlook is { } o ? (PlotOutlook.Label(o.Popularity), Theme.Text) : none);
            Row("Can you enter", r => r.Opportunity is { } o ? EligibilityText(o.Eligibility.Status) : none, r => r.Opportunity?.Eligibility.Reason);
            Row("Budget", r => r.Opportunity is { } o ? BudgetText(o.Budget) : none, r => r.Opportunity is { } o ? BudgetTip(o.Budget) : null);
            Row("How much you want it", r => (WatchedPlot.NameOf(r.Plot.Want), Theme.Text));

            // Details for each open plot, the same card as everywhere else.
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            foreach (var row in rows)
            {
                ImGui.TableNextColumn();
                if (row.Live is not null && ImGui.SmallButton((Details.Shows(row.Live) ? "Close details" : "Details") + $"##compare-details-{row.Plot.Id}"))
                {
                    Details.Toggle(row.Live);
                }
            }

            for (var i = rows.Count; i < columns; i++)
            {
                ImGui.TableNextColumn();
            }
        }

        if (changed is not null)
        {
            config.ComparePlots = changed.Select(p => p.Id).ToList();
            plugin.SaveConfiguration();
        }
    }

    private static string Buyers(CompareColumn row)
    {
        var fc = row.Live?.AllowsFreeCompany ?? row.Plot.AllowsFreeCompany;
        var personal = row.Live?.AllowsPersonal ?? row.Plot.AllowsPersonal;
        return (fc, personal) switch
        {
            (true, true) => "Free companies and private buyers",
            (true, false) => "Free companies only",
            (false, true) => "Private buyers only",
            _ => "—",
        };
    }

    /// <summary>One plot's column: its watch entry and, while it's for sale, its live data, outlook and fit.</summary>
    private sealed record CompareColumn(WatchedPlot Plot, LivePlot? Live, PlotOutlook? Outlook, Opportunity? Opportunity)
    {
        public long Price => Live?.Price ?? Plot.LastPrice;

        public static CompareColumn Of(MainWindow window, WatchedPlot plot, DateTimeOffset now)
        {
            var live = window.plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
            var opportunity = live is null ? null : window.OpportunityOf(live, now);
            return new CompareColumn(plot, live, opportunity?.Outlook ?? (live is null ? null : window.OutlookOf(live, now)), opportunity);
        }
    }
}
