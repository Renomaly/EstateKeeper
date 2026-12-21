using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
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
            Widgets.Hint("Compare works on your Watchlist. Star up to three plots in Browse, then compare them here side by side.");
            return;
        }

        // The chosen plots, in order, skipping any no longer watched. Until the player picks, the first three watched.
        var chosen = (config.ComparePlots ?? watched.Take(CompareSlots).Select(p => p.Id).ToList())
            .Select(id => watched.FirstOrDefault(p => p.Id == id))
            .OfType<WatchedPlot>()
            .Distinct()
            .Take(CompareSlots)
            .ToList();

        ImGui.TextColored(Theme.Faint, $"Up to {CompareSlots} plots from your Watchlist · chances assume one entry until you enter ·");
        ImGui.SameLine(0, 4 * ImGuiHelpers.GlobalScale);
        Widgets.Tilde(Theme.Faint);
        ImGui.SameLine(0, 2 * ImGuiHelpers.GlobalScale);
        ImGui.TextColored(Theme.Faint, "rough estimate");
        ImGuiHelpers.ScaledDummy(2f);

        var rows = chosen.Select(p => CompareColumn.Of(this, p, now)).ToList();
        var best = CompareBest.Of(rows, Checklist);
        var addSlot = chosen.Count < CompareSlots && watched.Count > chosen.Count;
        var slots = rows.Count + (addSlot ? 1 : 0);

        // Cards in one row when they fit (at least 17 font sizes each), otherwise as many per row as fit.
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var available = ImGui.GetContentRegionAvail().X;
        var perRow = Math.Clamp((int)((available + spacing) / ((ImGui.GetFontSize() * 17) + spacing)), 1, CompareSlots);
        var width = (available - (spacing * (perRow - 1))) / perRow;
        List<WatchedPlot>? changed = null;

        for (var i = 0; i < slots; i += perRow)
        {
            var count = Math.Min(perRow, slots - i);
            var height = Enumerable.Range(i, count).Max(s => MeasuredHeight(CompareCardId(s), ImGui.GetFontSize() * 24));
            var x = ImGui.GetCursorPosX();
            for (var j = 0; j < count; j++)
            {
                if (j > 0)
                {
                    ImGui.SameLine(x + ((width + spacing) * j));
                }

                var slot = i + j;
                if (slot < rows.Count)
                {
                    DrawCompareCard(slot, rows[slot], best, chosen, watched, width, height, ref changed);
                }
                else
                {
                    AutoCard(CompareCardId(slot), Theme.Surface, () =>
                    {
                        ImGui.TextColored(Theme.Faint, "Add a plot from your Watchlist");
                        ImGuiHelpers.ScaledDummy(4f);
                        ComparePicker(slot, null, chosen, watched, ref changed, wide: true);
                    }, height: height, width: width);
                }
            }

            ImGui.Dummy(new Vector2(0, spacing * 0.25f));
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Faint, "Best marks the highest chance, the fewest entries, the lowest price and the best checklist. Click Ward · Plot to copy the address.");

        if (changed is not null)
        {
            config.ComparePlots = changed.Select(p => p.Id).ToList();
            plugin.SaveConfiguration();
        }
    }

    private static string CompareCardId(int slot) => $"##compare-card-{slot}";

    /// <summary>
    /// One plot's Compare card (Renomaly's concept, 2026-12-11): identity, then the same sections in every card:
    /// estimated chance, competition, fit for you and how sure the estimate is, then Details, Map and Travel.
    /// </summary>
    private void DrawCompareCard(int slot, CompareColumn row, CompareBest best, List<WatchedPlot> chosen, IReadOnlyList<WatchedPlot> watched, float width, float height, ref List<WatchedPlot>? changed)
    {
        var plot = row.Plot;
        var live = row.Live;
        var outlook = row.Outlook;
        var picked = changed;
        AutoCard(CompareCardId(slot), live is not null && Details.Shows(live) ? Theme.Surface2 : Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            using var tight = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 3 * scale));

            // The first photo on top, so views sit side by side (Renomaly's approved concept, 2026-12-12).
            if (plot.Photos.Count > 0)
            {
                var photoWidth = ImGui.GetContentRegionAvail().X;
                if (PhotoThumb($"##comparephoto-{slot}", plugin.Photos.PathOf(plot.Photos[0]), new Vector2(photoWidth, photoWidth * 0.5625f), plot.Photos.Count > 1 ? $"1 of {plot.Photos.Count}" : null))
                {
                    OpenPhoto(plot, 0);
                }

                ImGuiHelpers.ScaledDummy(2f);
            }

            // Identity: Ward · Plot copies the address; the ▾ at the top right swaps or removes the plot. The ▾ is
            // placed first at a fixed spot, so a long line or the Best badge can't push it off the card.
            var top = ImGui.GetCursorPos();
            ImGui.SetCursorPos(new Vector2(ImGui.GetWindowContentRegionMax().X - ImGui.GetFrameHeight(), top.Y));
            ComparePicker(slot, plot, chosen, watched, ref picked, wide: false);
            ImGui.SetCursorPos(top);
            ImGui.PushClipRect(ImGui.GetWindowPos() + ImGui.GetWindowContentRegionMin(), ImGui.GetWindowPos() + new Vector2(ImGui.GetWindowContentRegionMax().X - ImGui.GetFrameHeight() - (4 * scale), ImGui.GetWindowContentRegionMax().Y), true);
            Widgets.DistrictTile(plot.District);
            ImGui.SameLine();
            using (ImRaii.Group())
            {
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, $"Ward {plot.Ward} · Plot {plot.Plot}");
                }

                var world = plugin.Configuration.WatchedWorlds.Count > 1 ? $" · {plot.World}" : string.Empty;
                ImGui.TextColored(Theme.Muted, $"{HousingInfo.Name(plot.District)} · {row.Size}{(row.Price > 0 ? $" · {Gil.Short(row.Price)}" : string.Empty)}{world}");
                if (live is not null)
                {
                    ImGui.SameLine(0, 7 * scale);
                    Widgets.BuyerIcons(live.AllowsPersonal, live.AllowsFreeCompany, Theme.Muted);
                }
            }

            CopyAddressOnClick(plot.District, plot.Ward, plot.Plot);
            if (best.Price == slot)
            {
                ImGui.SameLine();
                ImGui.SetCursorPosY(ImGui.GetItemRectMax().Y - ImGui.GetWindowPos().Y - ImGui.GetTextLineHeight() - (1 * scale));
                BestPill();
            }

            ImGui.PopClipRect();

            // One tag line, kept even when empty so the sections line up across cards.
            if (row.Opportunity is { } o && TagOf(o) is { } tag)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(TagColour(tag), TagIcon(tag.Kind).ToIconString());
                }

                ImGui.SameLine(0, 5 * scale);
                ImGui.TextColored(TagColour(tag), tag.Text);
            }
            else
            {
                ImGui.TextUnformatted(" ");
            }

            // Estimated chance.
            CompareSection("Estimated chance");
            if (live is null)
            {
                using (plugin.Fonts.Hero.Push())
                {
                    ImGui.TextColored(Theme.Neutral, "—");
                }

                ImGui.TextColored(Theme.Faint, "Not for sale right now");
            }
            else if (!live.IsLottery)
            {
                using (plugin.Fonts.Hero.Push())
                {
                    ImGui.TextColored(Theme.Neutral, "First come");
                }

                ImGui.TextColored(Theme.Faint, "No lottery: first buyer wins");
            }
            else
            {
                var projected = outlook is { Count.EntriesOpen: true } ? outlook.ProjectedChance : null;
                var chance = projected ?? outlook?.CurrentChance;
                var rough = outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
                using (plugin.Fonts.Hero.Push())
                {
                    if (rough && chance is not null)
                    {
                        Widgets.Tilde(Theme.Faint);
                        ImGui.SameLine(0, 0);
                    }

                    ImGui.TextColored(chance is null ? Theme.Neutral : Theme.Prediction, chance is { } c ? OddsFormat.Percent(c) : "—");
                }

                if (best.Chance == slot)
                {
                    ImGui.SameLine();
                    ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight()) / 2));
                    BestPill();
                }

                var low = projected is not null ? outlook!.ProjectedChanceLow : null;
                var high = projected is not null ? outlook!.ProjectedChanceHigh : null;
                ImGui.TextColored(Theme.Faint, low is { } l && high is { } h
                    ? $"Likely {OddsFormat.Percent(l).TrimEnd('%')}–{OddsFormat.Percent(h)}"
                    : chance is not null ? "At the final count" : "No entry count yet");
            }

            // Competition.
            CompareSection("Competition");
            var reported = live is { IsLottery: true } ? outlook?.Count.Reported : null;
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(reported is null ? Theme.Neutral : Theme.Text, reported is { } n ? n.ToString(CultureInfo.InvariantCulture) : "—");
            }

            var numberHeight = ImGui.GetItemRectSize().Y;
            ImGui.SameLine();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, numberHeight - ImGui.GetTextLineHeight() - (2 * scale)));
            ImGui.TextColored(Theme.Muted, reported == 1 ? "entry" : "entries");
            if (best.Entries == slot)
            {
                ImGui.SameLine();
                BestPill();
            }

            if (reported is not null && outlook?.CountAge is { } age)
            {
                var colour = age > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted;
                ClockAge(ShortAge(age), colour);
            }
            else if (live is not null && LastSeenAge(live) is { } lastSeen)
            {
                ImGui.TextColored(Theme.Caution, plugin.Store.Status(live, DateTimeOffset.UtcNow).Label);
                ClockAge(lastSeen, Theme.Caution);
            }
            else
            {
                ImGui.TextColored(Theme.Faint, live is null ? "Not for sale" : live.IsLottery ? "Not scanned yet" : "First come, first served");
            }

            CompareValue("Expected at close", outlook is { Count.EntriesOpen: true, ExpectedTotal: not null } ? (outlook.ProjectedText, Theme.Text) : ("—", Theme.Faint));

            // Fit for you.
            CompareSection("Fit for you");
            CompareValue("Open to", (Buyers(row), Theme.Text));
            CompareValue("Can you enter", row.Opportunity is { } e ? EligibilityShort(e.Eligibility.Status) : ("—", Theme.Faint), row.Opportunity?.Eligibility.Reason);
            CompareValue("Budget", row.Opportunity is { } b ? BudgetShort(b.Budget) : ("—", Theme.Faint), row.Opportunity is { } bt ? BudgetTip(bt.Budget) : null);
            CompareValue("Your rating", (WatchedPlot.NameOf(plot.Want), Theme.Text));

            // Your checklist: the same criteria in the same order on every card, so rows line up across plots.
            DrawCompareChecklist(plot, best.Checklist == slot, slot);

            // How sure.
            CompareSection("How sure");
            CompareValue("Confidence", outlook is { Count.EntriesOpen: true } ? (PlotOutlook.Label(outlook.Confidence.Level), Theme.Muted) : ("—", Theme.Faint));
            CompareValue("Popularity", outlook is not null ? (PlotOutlook.Label(outlook.Popularity), Theme.Muted) : ("—", Theme.Faint));

            ImGuiHelpers.ScaledDummy(6f);
            DrawCompareActions(row);
        }, height: height, width: width);
        changed = picked;
        if (live is not null)
        {
            PlotMenu($"compare-{plot.Id}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label);
        }
    }

    /// <summary>A section label in small caps with a thin rule above it.</summary>
    private static void CompareSection(string label)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGuiHelpers.ScaledDummy(5f);
        var line = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.Border), 1f);
        ImGui.Dummy(new Vector2(0, 5 * scale));
        ImGui.TextColored(Theme.Faint, label.ToUpperInvariant());
    }

    /// <summary>A label on the left and its value right-aligned, with an optional hover explanation.</summary>
    private static void CompareValue(string label, (string Text, Vector4 Colour) value, string? tip = null)
    {
        ImGui.TextColored(Theme.Muted, label);
        const string tick = "✓ ";
        if (value.Text.StartsWith(tick, StringComparison.Ordinal))
        {
            // The game font has no tick, so it comes from the icon font.
            var text = value.Text[tick.Length..];
            var icon = FontAwesomeIcon.Check.ToIconString();
            float iconWidth;
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                iconWidth = ImGui.CalcTextSize(icon).X;
            }

            var gap = 4 * ImGuiHelpers.GlobalScale;
            Widgets.SameLineRight(iconWidth + gap + ImGui.CalcTextSize(text).X);
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(value.Colour, icon);
            }

            ImGui.SameLine(0, gap);
            ImGui.TextColored(value.Colour, text);
        }
        else
        {
            ImGui.SameLine();
            RightText(value.Text, value.Colour);
        }

        if (tip is { Length: > 0 } && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }
    }

    /// <summary>A small solid green "Best" badge.</summary>
    private static void BestPill()
    {
        const string text = "Best";
        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(7, 1) * scale;
        var size = ImGui.CalcTextSize(text) + (pad * 2);
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(Theme.Good), size.Y / 2);
        draw.AddText(pos + pad, ImGui.GetColorU32(Theme.OnAccent), text);
        ImGui.Dummy(size);
    }

    /// <summary>The ▾ (or "Add a plot") button with the list of watched plots to swap in, and Remove.</summary>
    private void ComparePicker(int slot, WatchedPlot? current, List<WatchedPlot> chosen, IReadOnlyList<WatchedPlot> watched, ref List<WatchedPlot>? changed, bool wide)
    {
        var popup = $"##compare-pick-{slot}";
        var open = wide
            ? ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, $"Add a plot##compare-add-{slot}")
            : Widgets.IconButton($"##compare-swap-{slot}", FontAwesomeIcon.ChevronDown);
        if (!wide && ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Swap or remove this plot");
        }

        if (open)
        {
            ImGui.OpenPopup(popup);
        }

        using var menu = ImRaii.Popup(popup);
        if (!menu)
        {
            return;
        }

        var manyWorlds = plugin.Configuration.WatchedWorlds.Count > 1;
        foreach (var plot in watched)
        {
            var taken = chosen.Contains(plot) && plot != current;
            if (ImGui.Selectable($"{plot.Label}{(manyWorlds ? $" ({plot.World})" : string.Empty)}##compare-{slot}-{plot.Id}", plot == current, taken ? ImGuiSelectableFlags.Disabled : ImGuiSelectableFlags.None))
            {
                changed = [.. chosen];
                if (current is null)
                {
                    changed.Add(plot);
                }
                else
                {
                    changed[slot] = plot;
                }
            }
        }

        if (current is not null)
        {
            ImGui.Separator();
            if (ImGui.Selectable($"Remove from comparison##compare-remove-{slot}"))
            {
                changed = [.. chosen];
                changed.RemoveAt(slot);
            }
        }
    }

    /// <summary>Details (accent while open), Map (accent while shown) and Travel when Lifestream is loaded.</summary>
    private void DrawCompareActions(CompareColumn row)
    {
        var plot = row.Plot;
        var key = plot.Id.ToString();
        void Accent(bool on, Action draw)
        {
            if (on)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, Theme.Accent);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.AccentHover);
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
            }

            draw();
            if (on)
            {
                ImGui.PopStyleColor(3);
            }
        }

        var live = row.Live;
        using (ImRaii.Disabled(live is null))
        {
            Accent(live is not null && Details.Shows(live), () =>
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ListAlt, $"Details##compare-details-{key}") && live is not null)
                {
                    Details.Toggle(live);
                }
            });
        }

        ImGui.SameLine();
        var mapShown = PlotMap.IsShowing(plot.District, plot.Plot);
        Accent(mapShown, () =>
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.MapMarkedAlt, $"Map##compare-map-{key}"))
            {
                PlotMap.Toggle(plot.District, plot.Plot);
            }
        });

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(mapShown ? "Close the map." : "Open the game's map of the district with a flag on this plot.");
        }

        if (LifestreamTravel.IsAvailable)
        {
            var busy = LifestreamTravel.Travelling;
            ImGui.SameLine();
            if (ImGui.GetCursorPosX() + ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.MapMarkerAlt, "Travel") > ImGui.GetWindowContentRegionMax().X)
            {
                ImGui.NewLine();
            }

            if (ImGuiComponents.IconButtonWithText(busy ? FontAwesomeIcon.Stop : FontAwesomeIcon.MapMarkerAlt, (busy ? "Stop" : "Travel") + $"##compare-travel-{key}"))
            {
                if (busy)
                {
                    LifestreamTravel.Abort();
                }
                else if (LifestreamTravel.GoTo(plot.World, plot.District, plot.Ward, plot.Plot))
                {
                    Plugin.ChatGui.Print($"Travelling to {HousingInfo.Name(plot.District)}, Ward {plot.Ward}, Plot {plot.Plot}, {plot.World}{LifestreamTravel.How}.", "EstateKeeper");
                }
            }
        }
    }

    private static (string Text, Vector4 Colour) EligibilityShort(EligibilityStatus status) => status switch
    {
        EligibilityStatus.Eligible => ("✓ Eligible", Theme.Good),
        EligibilityStatus.Ineligible => ("Not eligible", Theme.Bad),
        _ => ("Unknown", Theme.Caution),
    };

    private static (string Text, Vector4 Colour) BudgetShort(BudgetFit fit) => fit switch
    {
        { Fits: true } => ("✓ Within budget", Theme.Good),
        { Fits: false } => ("Over budget", Theme.Bad),
        _ => ("Gil not known yet", Theme.Muted),
    };

    /// <summary>Which card is best on chance, entries and price. Only marked with two or more plots and a clear winner.</summary>
    private sealed record CompareBest(int? Chance, int? Entries, int? Price, int? Checklist = null)
    {
        public static CompareBest Of(List<CompareColumn> rows, List<ViewingCriterion> checklist)
        {
            if (rows.Count < 2)
            {
                return new CompareBest(null, null, null);
            }

            static int? Pick(List<CompareColumn> rows, Func<CompareColumn, double?> value, bool highest)
            {
                var scored = rows.Select((r, i) => (Index: i, Value: value(r))).Where(x => x.Value is not null).ToList();
                if (scored.Count < 2)
                {
                    return null;
                }

                var top = highest ? scored.Max(x => x.Value!.Value) : scored.Min(x => x.Value!.Value);
                var winners = scored.Where(x => Math.Abs(x.Value!.Value - top) < 1e-9).ToList();
                return winners.Count == 1 ? winners[0].Index : null;
            }

            return new CompareBest(
                Pick(rows, r => r.Live is { IsLottery: true } && r.Outlook is { } o ? (o.Count.EntriesOpen ? o.ProjectedChance : null) ?? o.CurrentChance : null, highest: true),
                Pick(rows, r => r.Live is { IsLottery: true } && r.Outlook?.Count.Reported is { } n ? n : null, highest: false),
                Pick(rows, r => r.Price > 0 ? r.Price : null, highest: false),
                // Checklist: every must-have ticked and the most ticks, among plots that were checked.
                Pick(rows, r => r.Plot.HasMarks && !ViewingChecklist.MustHaves(r.Plot, checklist).IsMissing
                    && (ViewingChecklist.MustHaves(r.Plot, checklist) is var m && (m.Total == 0 || m.AllMet))
                    ? r.Plot.Yes.Count(id => checklist.Any(c => c.Id == id)) : null, highest: true));
        }
    }

    private static string Buyers(CompareColumn row)
    {
        var fc = row.Live?.AllowsFreeCompany ?? row.Plot.AllowsFreeCompany;
        var personal = row.Live?.AllowsPersonal ?? row.Plot.AllowsPersonal;
        return (fc, personal) switch
        {
            (true, true) => "FC and private",
            (true, false) => "FC only",
            (false, true) => "Private only",
            _ => "—",
        };
    }

    /// <summary>One plot's column: its watch entry and, while it's for sale, its live data, outlook and fit.</summary>
    private sealed record CompareColumn(WatchedPlot Plot, LivePlot? Live, PlotOutlook? Outlook, Opportunity? Opportunity)
    {
        public long Price => Live?.Price ?? Plot.LastPrice;

        public PlotSize Size => Live?.Size ?? Plot.Size;

        public static CompareColumn Of(MainWindow window, WatchedPlot plot, DateTimeOffset now)
        {
            var live = window.plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
            var opportunity = live is null ? null : window.OpportunityOf(live, now);
            return new CompareColumn(plot, live, opportunity?.Outlook ?? (live is null ? null : window.OutlookOf(live, now)), opportunity);
        }
    }
}
