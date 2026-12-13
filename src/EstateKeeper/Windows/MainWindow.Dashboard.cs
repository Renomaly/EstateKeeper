using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Windows;

/// <summary>
/// Overview tab: a dashboard of everything that matters right now. Sections are ordered for the player's
/// situation (owners see their houses first, house hunters see entries and plots first), and can be hidden or reordered.
/// </summary>
internal sealed partial class MainWindow
{
    private void DrawOverview(DateTimeOffset now, LotteryState state)
    {
        DrawPlacardOffer(now, state);

        var situation = Situation(now);
        var config = plugin.Configuration;
        var sections = DashboardLayout.Resolve(situation, config.DashboardOrder, DashboardChoices());

        // Customize sits in the first card's title (Renomaly approved overview-tight-concept.png, 2026-12-13). When the
        // first card has no title to hold it, it falls back to its own small row.
        customizeSituation = situation;
        customizePending = sections.Count > 0 && sections[0] is DashboardSection.Attention or DashboardSection.Goals or DashboardSection.Opportunity;
        if (!customizePending)
        {
            DrawCustomizeLink(rightAligned: true);
        }

        // Two columns on wide windows: what to do now on the left (attention, entries), goals and the best opportunity
        // on the right. Everything else follows below, full width, in the player's order. Narrow windows keep one column.
        var wide = ImGui.GetContentRegionAvail().X >= 760 * ImGuiHelpers.GlobalScale;
        var left = wide ? sections.Where(s => s is DashboardSection.Attention or DashboardSection.Entries).ToList() : new List<DashboardSection>();
        var right = wide ? sections.Where(s => s is DashboardSection.Goals or DashboardSection.Opportunity).ToList() : new List<DashboardSection>();
        if (left.Count > 0 && right.Count > 0)
        {
            using (var columns = ImRaii.Table("##dash-columns", 2, ImGuiTableFlags.SizingStretchProp))
            {
                if (columns)
                {
                    ImGui.TableSetupColumn("##now", ImGuiTableColumnFlags.WidthStretch, 1.35f);
                    ImGui.TableSetupColumn("##goals", ImGuiTableColumnFlags.WidthStretch, 1f);
                    ImGui.TableNextColumn();
                    DrawColumn(left, now, state);
                    ImGui.TableNextColumn();
                    DrawColumn(right, now, state);
                }
            }

            ImGuiHelpers.ScaledDummy(6f);
            sections = sections.Where(s => !left.Contains(s) && !right.Contains(s)).ToList();
        }

        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (DashboardLayout.HalfWidth.Contains(section) && i + 1 < sections.Count && DashboardLayout.HalfWidth.Contains(sections[i + 1]))
            {
                DrawHalfPair(section, sections[i + 1], now, state);
                i++;
            }
            else if (DashboardLayout.HalfWidth.Contains(section))
            {
                var card = HalfCard(section, now, state);
                AutoCard($"##dash-{section}", Theme.Surface, card.Body, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * card.Rows));
            }
            else
            {
                DrawFullSection(section, now, state);
            }

            ImGuiHelpers.ScaledDummy(6f);
        }

        if (customizePending)
        {
            customizePending = false;
            DrawCustomizeLink(rightAligned: true);
        }
    }

    private bool customizePending;
    private DashboardSituation? customizeSituation;

    private void DrawColumn(List<DashboardSection> sections, DateTimeOffset now, LotteryState state)
    {
        for (var i = 0; i < sections.Count; i++)
        {
            if (i > 0)
            {
                ImGuiHelpers.ScaledDummy(6f);
            }

            DrawFullSection(sections[i], now, state);
        }
    }

    /// <summary>The quiet "Customize" link that opens the Overview's section picker.</summary>
    private void DrawCustomizeLink(bool rightAligned)
    {
        var customize = "Customize";
        if (rightAligned)
        {
            var width = ImGui.CalcTextSize(customize).X + (ImGui.GetStyle().FramePadding.X * 2);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width));
        }

        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        if (ImGui.SmallButton($"{customize}##dash-customize"))
        {
            ImGui.OpenPopup("##dashboard-customize");
        }

        ImGui.PopStyleColor(2);
        if (customizeSituation is { } situation)
        {
            DrawDashboardCustomize(situation);
        }
    }

    /// <summary>
    /// Gets the player's own show/hide choices, or null for the defaults. A list hidden with an older version is
    /// kept as choices, so sections hidden on purpose stay hidden.
    /// </summary>
    private Dictionary<DashboardSection, bool>? DashboardChoices()
    {
        var config = plugin.Configuration;
        if (config.HiddenDashboard is { Count: > 0 } hidden && config.DashboardChoices is null)
        {
            config.DashboardChoices = DashboardLayout.ChoicesFromHidden(hidden);
            config.HiddenDashboard = null;
            plugin.SaveConfiguration();
        }

        return config.DashboardChoices;
    }

    private DashboardSituation Situation(DateTimeOffset now) => new(
        plugin.Store.Estates.All.Any(e => e.CanBeDemolished),
        plugin.Store.Data.Budgets.Any(g => g.IsHouse && g.IsActive),
        plugin.Store.Entries.InCycle(now).Count > 0);

    private void DrawDashboardCustomize(DashboardSituation situation)
    {
        using var popup = ImRaii.Popup("##dashboard-customize");
        if (!popup)
        {
            return;
        }

        var config = plugin.Configuration;
        var choices = DashboardChoices();
        var auto = config.DashboardOrder is null;
        ImGui.TextColored(Theme.Text, "Overview sections");
        if (ImGui.Checkbox("Arrange for my situation", ref auto))
        {
            config.DashboardOrder = auto ? null : DashboardLayout.Full(situation, null);
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Puts your houses first if you own one and aren't house hunting, and entries, plots and odds first if you are.");
        }

        ImGui.Separator();
        var order = DashboardLayout.Full(situation, config.DashboardOrder);
        foreach (var section in order)
        {
            var shown = DashboardLayout.IsShown(situation, section, choices);
            if (ImGui.Checkbox($"{SectionName(section)}##show-{section}", ref shown))
            {
                choices = config.DashboardChoices ??= [];
                choices[section] = shown;
                plugin.SaveConfiguration();
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(DashboardLayout.ShownByDefault(situation, section) ? "Shown by default" : "Hidden by default. Tick to add it to your Overview.");
            }

            ImGui.SameLine(170 * ImGuiHelpers.GlobalScale);
            if (ImGui.ArrowButton($"##up-{section}", ImGuiDir.Up))
            {
                config.DashboardOrder = DashboardLayout.Move(order, section, -1);
                plugin.SaveConfiguration();
            }

            ImGui.SameLine();
            if (ImGui.ArrowButton($"##down-{section}", ImGuiDir.Down))
            {
                config.DashboardOrder = DashboardLayout.Move(order, section, 1);
                plugin.SaveConfiguration();
            }
        }

        ImGui.Separator();
        if (ImGui.SmallButton("Reset"))
        {
            config.DashboardOrder = null;
            config.DashboardChoices = null;
            plugin.SaveConfiguration();
        }
    }

    private static string SectionName(DashboardSection section) => section switch
    {
        DashboardSection.Attention => "Needs your attention",
        DashboardSection.Opportunity => "Best opportunity for you",
        DashboardSection.Entries => "Active lottery entries",
        DashboardSection.Estates => "Your estates",
        DashboardSection.Plots => "Best plots for you",
        DashboardSection.Watchlist => "Watchlist",
        DashboardSection.Goals => "Housing goals",
        _ => "Characters",
    };

    private void DrawFullSection(DashboardSection section, DateTimeOffset now, LotteryState state)
    {
        switch (section)
        {
            case DashboardSection.Attention: DrawAttention(now); break;
            case DashboardSection.Goals: DrawGoals(); break;
            case DashboardSection.Opportunity: DrawBestOpportunity(now, state); break;
            case DashboardSection.Entries: DrawActiveEntries(now, state); break;
            default: DrawCharacterFooter(now); break;
        }
    }

    private void DrawHalfPair(DashboardSection left, DashboardSection right, DateTimeOffset now, LotteryState state)
    {
        var a = HalfCard(left, now, state);
        var b = HalfCard(right, now, state);
        // Side by side, both cards take the taller one's measured height, so neither scrolls or clips.
        var estimateA = Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * a.Rows);
        var estimateB = Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * b.Rows);
        var height = Math.Max(MeasuredHeight($"##dash-{left}", estimateA), MeasuredHeight($"##dash-{right}", estimateB));
        using var table = ImRaii.Table($"##dash-pair-{left}-{right}", 2, ImGuiTableFlags.SizingStretchSame);
        if (!table)
        {
            return;
        }

        ImGui.TableNextColumn();
        AutoCard($"##dash-{left}", Theme.Surface, a.Body, estimateA, height);
        ImGui.TableNextColumn();
        AutoCard($"##dash-{right}", Theme.Surface, b.Body, estimateB, height);
    }

    private (float Rows, Action Body) HalfCard(DashboardSection section, DateTimeOffset now, LotteryState state) => section switch
    {
        DashboardSection.Watchlist => WatchlistCard(now),
        DashboardSection.Estates => EstatesCard(now),
        _ => PlotsCard(now, state),
    };

    /// <summary>A section title with an optional link to the tab that has everything.</summary>
    private void SectionTitle(FontAwesomeIcon icon, string title, string? count = null, int? tabIndex = null)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Accent, icon.ToIconString());
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, title);
        if (tabIndex is { } index)
        {
            Widgets.SameLineRight(ImGui.CalcTextSize("View all").X + (ImGui.GetStyle().FramePadding.X * 2));
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
            if (ImGui.SmallButton($"View all##view-{title}"))
            {
                tab = index;
            }

            ImGui.PopStyleColor(2);
        }
        else if (count is not null)
        {
            Widgets.SameLineRight(ImGui.CalcTextSize(count).X);
            ImGui.TextColored(Theme.Muted, count);
        }
    }

    /// <summary>
    /// The Overview's active entries (Renomaly's approved concept, 2026-12-11): one card with a summary strip (deposits at
    /// stake, when entries close, when results arrive, best chance), then one row per entry in the Plots tab's style
    /// (plot and details; who entered; entries and scan age; chance and likely range), then a legend.
    /// </summary>
    private void DrawActiveEntries(DateTimeOffset now, LotteryState state)
    {
        var entries = plugin.Store.Entries.InCycle(now);
        SectionTitle(FontAwesomeIcon.Ticket, "Active lottery entries", tabIndex: 1);
        if (entries.Count == 0)
        {
            Widgets.Hint(state.Phase == LotteryPhase.Entry
                ? "No entries this period yet. Open a plot's placard in game and EstateKeeper offers to record it."
                : "No entries this period. The next entry period opens when results close.");
            return;
        }

        var rows = entries.Select(e => EntryRow.Of(this, e, now, state)).ToList();

        // Entries on the same plot share one draw, so "at least one wins" combines chances per plot.
        var perPlot = rows.Where(r => r.Chance is not null)
            .GroupBy(r => $"{r.Entry.World}|{r.Entry.District}|{r.Entry.Ward}|{r.Entry.Plot}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First().Chance!.Value)
            .ToList();
        var best = rows.Where(r => r.Chance is not null).OrderByDescending(r => r.Chance).FirstOrDefault();
        var anyRough = rows.Any(r => r.Rough);

        var line = ImGui.GetTextLineHeightWithSpacing();
        AutoCard("##dash-entries", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;

            // Summary strip.
            var stake = entries.Where(e => e.Outcome == EntryOutcome.Entered).Sum(e => e.Deposit);
            var figures = new List<(string Label, string Value, Vector4 Colour, string? Tip)>
            {
                ("Deposits at stake", Gil.Short(stake), Theme.Text, "Refunded if you don't win. Not spendable until then."),
                state.Phase == LotteryPhase.Entry
                    ? ("Entries close in", AlertMessages.Countdown(state.Remaining), Theme.Entry, LongLocal(state.Cycle.ResultsStartAt))
                    : ("Results close in", AlertMessages.Countdown(state.Remaining), Theme.Results, LongLocal(state.Cycle.EndsAt)),
            };
            if (state.Phase == LotteryPhase.Entry)
            {
                figures.Add(("Results from", LongLocal(state.Cycle.ResultsStartAt), Theme.Text, null));
            }

            if (best is not null)
            {
                figures.Add(("Best chance", (best.Rough ? "~" : string.Empty) + OddsFormat.Percent(best.Chance!.Value), Theme.Prediction,
                    perPlot.Count > 1 ? $"Chance at least one of your plots wins: {OddsFormat.Percent(LotteryOdds.AtLeastOne(perPlot))}" : null));
            }

            var gap = 28 * scale;
            for (var i = 0; i < figures.Count; i++)
            {
                if (i > 0)
                {
                    ImGui.SameLine(0, gap);
                }

                var (label, value, colour, tip) = figures[i];
                using (ImRaii.Group())
                {
                    ImGui.TextColored(Theme.Muted, label);
                    using (plugin.Fonts.Stat.Push())
                    {
                        ImGui.TextColored(colour, value);
                    }
                }

                if (tip is not null && ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(tip);
                }
            }

            ImGuiHelpers.ScaledDummy(3f);
            Rule();

            foreach (var row in rows)
            {
                DrawEntryRow(row);
            }

            Rule();
            ImGui.TextColored(Theme.Faint, "Chances use your submitted entries" + (anyRough ? " ·" : string.Empty));
            if (anyRough)
            {
                ImGui.SameLine(0, 4 * scale);
                Widgets.Tilde(Theme.Faint);
                ImGui.SameLine(0, 2 * scale);
                ImGui.TextColored(Theme.Faint, "rough estimate");
            }

            const string open = "Record an entry ›";
            Widgets.SameLineRight(ImGui.CalcTextSize(open).X);
            ImGui.TextColored(Theme.Accent, open);
            if (ClickLastItem("Open the Lottery tab to record or check your entries"))
            {
                Navigate(NavTarget.Open(MainTab.Lottery));
            }
        }, estimate: Widgets.CardHeightFor(line * (5 + (rows.Count * 2.4f))));
    }

    /// <summary>A thin full-width rule.</summary>
    private static void Rule()
    {
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.Border), 1f);
        ImGuiHelpers.ScaledDummy(4f);
    }

    /// <summary>One entry on the Overview: everything a row shows, worked out once.</summary>
    private sealed record EntryRow(LotteryEntry Entry, string? Character, int? Count, TimeSpan? Age, bool Stale, double? Chance, double? Low, double? High, bool Rough)
    {
        public static EntryRow Of(MainWindow window, LotteryEntry entry, DateTimeOffset now, LotteryState state)
        {
            var character = window.plugin.Store.Characters.Find(entry.CharacterId)?.Name;
            var live = window.plugin.Store.FindLive(entry.World, entry.District, entry.Ward, entry.Plot);
            var outlook = live is not null && entry.Outcome == EntryOutcome.Entered ? window.OutlookOf(live, now) : null;

            // While entries are open, the estimate at the close; afterwards, the chance at the final count.
            var estimate = outlook is { Count.EntriesOpen: true, ProjectedChance: not null } && state.Phase == LotteryPhase.Entry;
            var chance = estimate ? outlook!.ProjectedChance : outlook?.CurrentChance;
            var rough = estimate && outlook!.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
            return new EntryRow(
                entry,
                character,
                outlook?.Count.Reported,
                outlook?.CountAge,
                outlook?.Freshness == CountFreshness.Stale,
                chance,
                estimate ? outlook!.ProjectedChanceLow : null,
                estimate ? outlook!.ProjectedChanceHigh : null,
                rough && chance is not null);
        }
    }

    /// <summary>
    /// One entry row: icon, "Ward · Plot" (click to copy) over district · size · buyer · deposit; who entered; entries
    /// over the scan age; chance over the likely range. Clicking the row opens the entry on the Lottery tab.
    /// </summary>
    private void DrawEntryRow(EntryRow row)
    {
        var entry = row.Entry;
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        var height = (line * 2) + (12 * scale);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        var hovered = ImGui.IsMouseHoveringRect(start, start + new Vector2(width, height)) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        if (hovered)
        {
            draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(Theme.Surface2), 8 * scale);
        }

        var pad = 6 * scale;
        var y1 = start.Y + (6 * scale);
        var y2 = y1 + line;

        // Columns: plot (the rest), who (24%), entries (17%), chance (15%).
        var chanceRight = start.X + width - pad;
        var chanceWidth = width * 0.15f;
        var entriesX = chanceRight - chanceWidth - (width * 0.17f);
        var whoX = entriesX - (width * 0.24f);

        // Plot.
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, start.Y + ((height - line) / 2)));
        Widgets.DistrictIcon(entry.District);
        var textX = ImGui.GetItemRectMax().X + (8 * scale);
        ImGui.SetCursorScreenPos(new Vector2(textX, y1));
        ImGui.TextColored(Theme.Text, $"Ward {entry.Ward} · Plot {entry.Plot}");
        var addressHovered = ImGui.IsItemHovered();
        CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
        ImGui.SetCursorScreenPos(new Vector2(textX, y2));
        var district = HousingInfo.Name(entry.District);
        if (district.StartsWith("The ", StringComparison.Ordinal))
        {
            district = district[4..];
        }

        ImGui.TextColored(Theme.Muted, $"{district} · {entry.Size} · {(entry.Buyer == BuyerType.FreeCompany ? "FC" : "Personal")} · {Gil.Short(entry.Deposit)}");

        // Who entered: a green tick while entered, otherwise the outcome in its colour.
        var who = row.Character ?? "Unknown character";
        ImGui.SetCursorScreenPos(new Vector2(whoX, start.Y + ((height - line) / 2)));
        if (entry.Outcome == EntryOutcome.Entered)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Good, FontAwesomeIcon.Check.ToIconString());
            }

            ImGui.SameLine(0, 5 * scale);
            ImGui.TextColored(Theme.Text, who);
        }
        else
        {
            ImGui.TextColored(OutcomeColor(entry.Outcome), $"{OutcomeLabel(entry.Outcome)} · {who}");
        }

        // Entries, with the scan age under it.
        ImGui.SetCursorScreenPos(new Vector2(entriesX, y1));
        if (row.Count is { } n)
        {
            ImGui.TextColored(Theme.Text, n.ToString(System.Globalization.CultureInfo.InvariantCulture));
            ImGui.SameLine(0, 4 * scale);
            ImGui.TextColored(Theme.Muted, n == 1 ? "entry" : "entries");
        }
        else
        {
            ImGui.TextColored(Theme.Faint, "—");
        }

        ImGui.SetCursorScreenPos(new Vector2(entriesX, y2));
        if (row.Count is not null && row.Age is { } age)
        {
            ClockAge(ShortAge(age), age > TimeSpan.FromDays(1) ? Theme.Bad : row.Stale ? Theme.Caution : Theme.Muted);
        }
        else
        {
            ImGui.TextColored(Theme.Faint, entry.Outcome == EntryOutcome.Entered ? "Not scanned yet" : string.Empty);
        }

        // Chance, right-aligned, with the likely range under it.
        var chance = row.Chance is { } c ? OddsFormat.Percent(c) : "—";
        var chanceTextWidth = ImGui.CalcTextSize(chance).X + (row.Rough ? Widgets.TildeWidth() : 0);
        ImGui.SetCursorScreenPos(new Vector2(chanceRight - chanceTextWidth, y1));
        if (row.Rough)
        {
            Widgets.Tilde(Theme.Faint);
            ImGui.SameLine(0, 0);
        }

        ImGui.TextColored(row.Chance is null ? Theme.Faint : Theme.Prediction, chance);
        if (row.Low is { } l && row.High is { } h)
        {
            var likely = $"Likely {OddsFormat.Percent(l).TrimEnd('%')}–{OddsFormat.Percent(h)}";
            ImGui.SetCursorScreenPos(new Vector2(chanceRight - ImGui.CalcTextSize(likely).X, y2));
            ImGui.TextColored(Theme.Faint, likely);
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
        if (hovered && !addressHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (RowClick())
            {
                Navigate(NavTarget.Entry(entry.Id));
            }
        }
    }

    /// <summary>
    /// The Overview's watchlist (Renomaly's approved concept, 2026-12-11): the same two-line rows as the Plots tab's Split
    /// list (plot, tag, district; entries and scan age; chance and likely range), then a legend and "Open watchlist".
    /// </summary>
    private (float Rows, Action Body) WatchlistCard(DateTimeOffset now)
    {
        var watched = plugin.Store.Watchlist.All;
        var shown = watched.Take(4).ToList();
        var rows = 3f + (Math.Max(1, shown.Count) * 2.6f);
        return (rows, () =>
        {
            SectionTitle(FontAwesomeIcon.Star, "Watchlist", watched.Count.ToString());
            ImGui.Separator();
            if (shown.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, "Right-click a plot in the Plots tab, or open its placard, to watch it.");
                return;
            }

            var rough = false;
            foreach (var plot in shown)
            {
                var opportunity = OpportunitiesOf(plot.World, now)
                    .FirstOrDefault(o => o.Plot.District == plot.District && o.Plot.Ward == plot.Ward && o.Plot.Plot == plot.Plot);
                if (opportunity is not null)
                {
                    rough |= opportunity.Outlook is { Count.EntriesOpen: true } ol && ol.Confidence.Level is Core.Prediction.ConfidenceLevel.Low or Core.Prediction.ConfidenceLevel.InsufficientData;
                    if (DrawSplitRow(opportunity, false, false, now, showDistrict: true, copyName: true))
                    {
                        Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
                    }

                    continue;
                }

                // Not for sale right now: where it is, and that it isn't listed.
                var row = RowStart();
                Widgets.DistrictIcon(plot.District);
                ImGui.SameLine();
                using (ImRaii.Group())
                {
                    ImGui.TextColored(Theme.Text, $"Ward {plot.Ward} · Plot {plot.Plot}");
                    CopyAddressOnClick(plot.District, plot.Ward, plot.Plot);
                    ImGui.TextColored(Theme.Muted, $"{HousingInfo.Name(plot.District).Replace("The ", string.Empty, StringComparison.Ordinal)} · {plot.Size}");
                }

                Widgets.SameLineRight(ImGui.CalcTextSize("Not for sale right now").X);
                ImGui.TextColored(Theme.Faint, "Not for sale right now");
                if (RowClicked(row, "Open this plot in the Plots tab"))
                {
                    Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
                }
            }

            // The one-entry assumption and the "~", once, then a way to the full watchlist.
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.TextColored(Theme.Faint, "Chances assume one entry until you enter");
            if (rough)
            {
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Faint, " · ");
                ImGui.SameLine(0, 0);
                Widgets.Tilde(Theme.Faint);
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Faint, "rough estimate");
            }

            const string OpenLabel = "Open watchlist ›";
            Widgets.SameLineRight(ImGui.CalcTextSize(OpenLabel).X);
            ImGui.TextColored(Theme.Accent, OpenLabel);
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            if (ImGui.IsItemClicked())
            {
                Navigate(NavTarget.Open(MainTab.Plots));
                pendingPlotsSection = 1;
            }
        });
    }

    private (float Rows, Action Body) EstatesCard(DateTimeOffset now)
    {
        var estates = plugin.Store.Estates.Statuses(now).Take(4).ToList();
        var rows = 1.6f + Math.Max(1, estates.Count) * 2.1f;
        return (rows, () =>
        {
            SectionTitle(FontAwesomeIcon.Home, "Your estates", plugin.Store.Estates.All.Count.ToString());
            ImGui.Separator();
            if (estates.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, "Houses and apartments you own appear here once you visit them with EstateKeeper running.");
                return;
            }

            foreach (var status in estates)
            {
                var estate = status.Estate;
                var row = RowStart();
                ImGui.TextColored(Theme.Text, estate.Label);
                ImGui.TextColored(
                    estate.CanBeDemolished ? DemolitionColor(status) : Theme.Faint,
                    estate.CanBeDemolished ? DemolitionText.Summary(status, now, TimeZoneInfo.Local, plugin.Store.Characters.Find(estate.OwnerCharacterId)?.Name) : $"{Estate.KindName(estate.Kind)} · no demolition timer");

                if (RowClicked(row, "Open this estate in the Estates tab"))
                {
                    Navigate(NavTarget.Estate(estate.Id));
                }
            }
        });
    }

    private (float Rows, Action Body) PlotsCard(DateTimeOffset now, LotteryState state)
    {
        var goals = plugin.Store.Data.Budgets.Where(g => g.IsHouse && g.IsActive).ToList();
        var best = plugin.Store.Data.LiveWorlds
            .SelectMany(w => w.Plots)
            .Where(p => p is { IsLottery: true, Phase: LottoPhase.Entry, Entries: not null } && ObservationCheck.CountIsCurrent(p, plugin.Store.Clock, now))
            .Where(p => goals.Count == 0 || goals.Any(g => HousingGoals.Wants(g, p)))
            .Select(p => (Plot: p, Outlook: OutlookOf(p, now)))
            .Where(x => x.Outlook is not null)
            .OrderByDescending(x => x.Outlook!.ProjectedChance ?? x.Outlook.CurrentChance ?? 0)
            .ThenBy(x => x.Plot.Price)
            .Take(3)
            .ToList();
        var rows = 1.6f + Math.Max(1, best.Count) * 2.1f;
        return (rows, () =>
        {
            SectionTitle(FontAwesomeIcon.MapMarkedAlt, goals.Count > 0 ? "Best plots for your goals" : "Best plots right now", tabIndex: 2);
            ImGui.Separator();
            if (best.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, state.Phase == LotteryPhase.Entry ? "No open lottery plots match right now." : "Plots open for entries in the next entry period.");
                return;
            }

            foreach (var (plot, outlook) in best)
            {
                var row = RowStart();
                ImGui.TextColored(Theme.Text, $"{HousingInfo.Name(plot.District).Replace("The ", string.Empty)} · W{plot.Ward} P{plot.Plot}");
                var odds = outlook!.ProjectedChanceLow is not null ? $"{outlook.ProjectedOddsText} winning chance" : $"{outlook.CurrentOddsText} at last count";
                var entries = outlook.Count.Reported is { } n ? $"{n.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(n == 1 ? "entry" : "entries")} · " : string.Empty;
                ImGui.TextColored(Theme.Prediction, $"{plot.Size} · {Gil.Short(plot.Price)} · {entries}{odds}");
                if (RowClicked(row, "Open this plot's details in the Plots tab"))
                {
                    Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
                }
            }
        });
    }

    private void DrawCharacterFooter(DateTimeOffset now)
    {
        var characters = plugin.Store.Characters.All;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Muted, FontAwesomeIcon.Users.ToIconString());
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, characters.Count == 1 ? "1 tracked character" : $"{characters.Count} tracked characters");
        if (ImGui.IsItemHovered() && characters.Count > 0)
        {
            var current = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0UL;
            Widgets.Tooltip(string.Join("\n", characters.Select(c => $"{c.Name} · {c.HomeWorldName} · {(c.ContentId == current ? "online" : $"seen {AlertMessages.Ago(now - c.LastSeen)}")}")));
        }

        var manage = "Manage characters";
        Widgets.SameLineRight(ImGui.CalcTextSize(manage).X + (ImGui.GetStyle().FramePadding.X * 2));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
        if (ImGui.SmallButton($"{manage}##dash-characters"))
        {
            plugin.ToggleConfigUi();
        }

        ImGui.PopStyleColor(2);
    }
}
