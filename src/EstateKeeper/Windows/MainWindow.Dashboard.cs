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
        // Round 2: when the countdown strip shows, Customize already sits on it.
        customizeSituation = situation;
        customizePending = !heroCustomize && sections.Count > 0 && sections[0] is DashboardSection.Attention or DashboardSection.Goals or DashboardSection.Opportunity;
        if (!customizePending && !heroCustomize)
        {
            DrawCustomizeLink(rightAligned: true);
        }

        // Two columns on wide windows: what to do now on the left (attention, entries), goals and the best opportunity
        // on the right. Everything else follows below, full width, in the player's order. Narrow windows keep one column.
        var wide = ImGui.GetContentRegionAvail().X >= 760 * ImGuiHelpers.GlobalScale;
        var left = wide ? sections.Where(s => s is DashboardSection.Attention or DashboardSection.Entries or DashboardSection.Watchlist).ToList() : new List<DashboardSection>();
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
    private bool heroCustomize;
    private DashboardSituation? customizeSituation;

    private void DrawColumn(List<DashboardSection> sections, DateTimeOffset now, LotteryState state)
    {
        for (var i = 0; i < sections.Count; i++)
        {
            if (i > 0)
            {
                ImGuiHelpers.ScaledDummy(6f);
            }

            if (DashboardLayout.HalfWidth.Contains(sections[i]))
            {
                var card = HalfCard(sections[i], now, state);
                AutoCard($"##dash-{sections[i]}", Theme.Surface, card.Body, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * card.Rows));
            }
            else
            {
                DrawFullSection(sections[i], now, state);
            }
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
        DashboardSection.Entries => "Lottery entries",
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
    /// The Overview's lottery entries (Renomaly's approved concept, 2026-12-11; round 2, overview-round2-concept.png,
    /// 2026-12-14): one card titled "Lottery entries" with View all. Entries still waiting on the draw or a result get a
    /// summary strip (deposits at stake only when gil is tied up, when results arrive, best chance) and a row each;
    /// refunded, claimed and forfeited entries fold under "Past". The chances footnote lives in the ⓘ hover.
    /// </summary>
    private void DrawActiveEntries(DateTimeOffset now, LotteryState state)
    {
        var entries = plugin.Store.Entries.InCycle(now);
        var active = entries.Where(e => e.Outcome is EntryOutcome.Entered or EntryOutcome.Won or EntryOutcome.Lost).ToList();
        var past = entries.Where(e => !active.Contains(e)).ToList();
        var rows = active.Select(e => EntryRow.Of(this, e, now, state)).ToList();
        var pastRows = past.Select(e => EntryRow.Of(this, e, now, state)).ToList();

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
            var info = rows.Count == 0 ? null
                : "Chances use your submitted entries." + (anyRough ? "\n~ marks a rough estimate: there isn't enough history for this plot yet." : string.Empty);
            if (DashCardTitle("Lottery entries", null, info, "View all"))
            {
                Navigate(NavTarget.Open(MainTab.Lottery));
            }

            if (rows.Count == 0)
            {
                Widgets.WrappedText(Theme.Muted, state.Phase == LotteryPhase.Entry
                    ? "No entries this period yet. Open a plot's placard in game and EstateKeeper offers to record it."
                    : "No entries waiting on a draw.");
            }
            else
            {
                // Summary strip.
                var stake = active.Where(e => e.Outcome == EntryOutcome.Entered).Sum(e => e.Deposit);
                var figures = new List<(string Label, string Value, Vector4 Colour, string? Tip)>();
                if (stake > 0)
                {
                    figures.Add(("Deposits at stake", Gil.Short(stake), Theme.Text, "Refunded if you don't win. Not spendable until then."));
                }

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

                if (figures.Count > 0)
                {
                    ImGuiHelpers.ScaledDummy(3f);
                    Rule();
                }

                foreach (var row in rows)
                {
                    DrawEntryRow(row);
                }
            }

            // Past entries fold away; one past entry is summed up on the fold line itself.
            const string open = "Record an entry ›";
            if (pastRows.Count > 0)
            {
                ImGuiHelpers.ScaledDummy(2f);
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(Theme.Faint, (entriesPastOpen ? FontAwesomeIcon.CaretDown : FontAwesomeIcon.CaretRight).ToIconString());
                }

                var foldHovered = ImGui.IsItemHovered();
                ImGui.SameLine(0, 4 * scale);
                ImGui.TextColored(Theme.Faint, $"Past · {pastRows.Count}");
                foldHovered |= ImGui.IsItemHovered();
                if (!entriesPastOpen && pastRows.Count == 1)
                {
                    var e = pastRows[0].Entry;
                    ImGui.SameLine(0, 8 * scale);
                    ImGui.TextColored(Theme.Muted, $"{ShortDistrict(e.District)} · Ward {e.Ward} · Plot {e.Plot} · {OutcomeLabel(e.Outcome).ToLowerInvariant()} {Gil.Short(e.Deposit)}");
                    foldHovered |= ImGui.IsItemHovered();
                }

                if (foldHovered)
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    Widgets.Tooltip(entriesPastOpen ? "Hide past entries" : "Show past entries");
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    {
                        entriesPastOpen = !entriesPastOpen;
                    }
                }

                if (entriesPastOpen)
                {
                    foreach (var row in pastRows)
                    {
                        DrawEntryRow(row);
                    }
                }
            }

            var openWidth = ImGui.CalcTextSize(open).X;
            if (pastRows.Count > 0 && !entriesPastOpen)
            {
                Widgets.SameLineRight(openWidth);
            }
            else
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - openWidth));
            }

            ImGui.TextColored(Theme.Accent, open);
            if (ClickLastItem("Open the Lottery tab to record or check your entries"))
            {
                Navigate(NavTarget.Open(MainTab.Lottery));
            }
        }, estimate: Widgets.CardHeightFor(line * (3 + (rows.Count > 0 ? 2.5f : 0) + ((rows.Count + (entriesPastOpen ? pastRows.Count : 0)) * 2.4f))));
    }

    private bool entriesPastOpen;

    /// <summary>A district's name without a leading "The".</summary>
    private static string ShortDistrict(ResidentialDistrict district)
    {
        var name = HousingInfo.Name(district);
        return name.StartsWith("The ", StringComparison.Ordinal) ? name[4..] : name;
    }

    /// <summary>
    /// An Overview card's title (round 2): the title, an optional faint note ("· 4 plots"), an optional ⓘ hover, and an
    /// optional accent link on the right. Returns true when the link is clicked.
    /// </summary>
    private bool DashCardTitle(string title, string? note, string? info, string? link)
    {
        var customize = customizePending;
        customizePending = false;
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, title);
        }

        var middle = ImGui.GetItemRectMin().Y + (ImGui.GetItemRectSize().Y / 2);
        var textY = middle - (ImGui.GetTextLineHeight() / 2);
        if (note is not null)
        {
            ImGui.SameLine(0, 8 * ImGuiHelpers.GlobalScale);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, textY));
            ImGui.TextColored(Theme.Faint, "· " + note);
        }

        if (info is not null)
        {
            ImGui.SameLine(0, 8 * ImGuiHelpers.GlobalScale);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, textY));
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Faint, FontAwesomeIcon.InfoCircle.ToIconString());
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(info);
            }
        }

        var clicked = false;
        if (link is not null)
        {
            Widgets.SameLineRight(ImGui.CalcTextSize(link).X);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, textY));
            ImGui.TextColored(Theme.Accent, link);
            clicked = ClickLastItem(link);
        }
        else if (customize)
        {
            Widgets.SameLineRight(ImGui.CalcTextSize("Customize").X + (ImGui.GetStyle().FramePadding.X * 2));
            DrawCustomizeLink(rightAligned: false);
        }

        ImGuiHelpers.ScaledDummy(2f);
        return clicked;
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
        var district = ShortDistrict(entry.District);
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
        else if (entry.Outcome == EntryOutcome.Entered)
        {
            // No count yet: one quiet line, centred on the row, instead of a dash over "Not scanned yet".
            ImGui.SetCursorScreenPos(new Vector2(entriesX, start.Y + ((height - line) / 2)));
            ImGui.TextColored(Theme.Faint, "No count yet");
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("No entry count has been seen for this plot yet, so there's no chance to show. Counts come from players running PaissaHouse who pass the plot.");
            }
        }

        if (row.Count is not null && row.Age is { } age)
        {
            ImGui.SetCursorScreenPos(new Vector2(entriesX, y2));
            ClockAge(ShortAge(age), age > TimeSpan.FromDays(1) ? Theme.Bad : row.Stale ? Theme.Caution : Theme.Muted);
        }

        // Chance, right-aligned, with the likely range under it.
        var chance = row.Chance is { } c ? OddsFormat.Percent(c) : string.Empty;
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
    /// The Overview's watchlist (round 2, Renomaly approved overview-round2-concept.png, 2026-12-14): one line per plot
    /// (district icon, "District · Ward · Plot", size). A status every plot shares, such as not for sale, is said once in
    /// the title; only plots for sale get a note on their line.
    /// </summary>
    private (float Rows, Action Body) WatchlistCard(DateTimeOffset now)
    {
        var watched = plugin.Store.Watchlist.All;
        var shown = watched.Take(5).ToList();
        var rows = 1.8f + (Math.Max(1, shown.Count) * 1.25f);
        return (rows, () =>
        {
            var forSale = watched.Select(plot => (Plot: plot, Opportunity: OpportunitiesOf(plot.World, now)
                    .FirstOrDefault(o => o.Plot.District == plot.District && o.Plot.Ward == plot.Ward && o.Plot.Plot == plot.Plot)))
                .ToList();
            var notForSale = forSale.Count(x => x.Opportunity is null);
            string? note = watched.Count == 0 ? null
                : $"{watched.Count} {(watched.Count == 1 ? "plot" : "plots")}"
                    + (notForSale == 0 ? string.Empty : notForSale == watched.Count ? " · none for sale right now" : $" · {notForSale} not for sale right now");
            if (DashCardTitle("Watchlist", note, "Plots you're watching. Click one to open it in the Plots tab.", "Open watchlist ›"))
            {
                Navigate(NavTarget.Open(MainTab.Plots));
                pendingPlotsSection = 1;
            }

            if (shown.Count == 0)
            {
                Widgets.WrappedText(Theme.Faint, "Right-click a plot in the Plots tab, or open its placard, to watch it.");
                return;
            }

            var scale = ImGuiHelpers.GlobalScale;
            for (var i = 0; i < shown.Count; i++)
            {
                var plot = shown[i];
                Rule();
                var row = RowStart();
                Widgets.DistrictIcon(plot.District);
                ImGui.SameLine(0, 8 * scale);
                ImGui.TextColored(Theme.Text, $"{ShortDistrict(plot.District)} · Ward {plot.Ward} · Plot {plot.Plot}");
                CopyAddressOnClick(plot.District, plot.Ward, plot.Plot);
                ImGui.SameLine(0, 6 * scale);
                ImGui.TextColored(Theme.Faint, $"· {plot.Size}");
                if (forSale[i].Opportunity is { } opportunity)
                {
                    var entries = opportunity.Plot.Entries;
                    var sale = entries is { } n ? $"For sale · {n} {(n == 1 ? "entry" : "entries")}" : "For sale · no count yet";
                    Widgets.SameLineRight(ImGui.CalcTextSize(sale).X);
                    ImGui.TextColored(Theme.Good, sale);
                }

                if (RowClicked(row, "Open this plot in the Plots tab"))
                {
                    Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
                }
            }

            if (watched.Count > shown.Count)
            {
                ImGui.TextColored(Theme.Faint, $"+{watched.Count - shown.Count} more");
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
                Widgets.WrappedText(Theme.Faint, "Houses and apartments you own appear here once you visit them with EstateKeeper running.");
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
            .Where(p => p is { IsLottery: true, Entries: not null } && plugin.Store.Status(p, now) is { Status: PlotAvailabilityStatus.TakingEntries, CountIsCurrent: true })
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
