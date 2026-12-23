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
using EstateKeeper.Core.Travel;
using EstateKeeper.Core.Watchlist;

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
        var sections = DashboardLayout.Resolve(situation, config.DashboardOrder, DashboardChoices()).ToList();

        // With nothing to do, the strip's "All caught up" chip stands in for the attention card (mock-up A).
        if (heroCaughtUp)
        {
            sections.Remove(DashboardSection.Attention);
        }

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
    private bool heroCaughtUp;

    /// <summary>How much the watchlist rows were shortened last frame (0 full, 1 short text, 2 also no pills).</summary>
    private int watchShortLevel;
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
        DashboardSection.Estates => "Your homes",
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

    /// <summary>A section title with an optional link to the page that has everything.</summary>
    private void SectionTitle(FontAwesomeIcon icon, string title, string? count = null, MainTab? all = null)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(Theme.Accent, icon.ToIconString());
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, title);
        if (all is { } everything)
        {
            Widgets.SameLineRight(ImGui.CalcTextSize("View all").X + (ImGui.GetStyle().FramePadding.X * 2));
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Accent);
            if (ImGui.SmallButton($"View all##view-{title}"))
            {
                OpenPage(everything);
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
    /// The Overview's lottery entries (mock-up A, audit 2026-12-20): a summary only. One row per entry still waiting on
    /// the draw or a result, with its count, the count's age, the chance and how much to trust it. Deposits, past entries
    /// and recording live on the Lottery tab, which the title links to.
    /// </summary>
    private void DrawActiveEntries(DateTimeOffset now, LotteryState state)
    {
        var entries = plugin.Store.Entries.InCycle(now);
        var active = entries.Where(e => e.Outcome is EntryOutcome.Entered or EntryOutcome.Won or EntryOutcome.Lost).ToList();
        var rows = active.Select(e => EntryRow.Of(this, e, now, state)).ToList();
        var anyRough = rows.Any(r => r.Rough);

        var line = ImGui.GetTextLineHeightWithSpacing();
        AutoCard("##dash-entries", Theme.Surface, () =>
        {
            var info = rows.Count == 0 ? null
                : "Chances use your submitted entries." + (anyRough ? "\nA wavy mark before a chance means it is a rough estimate: there isn't enough history for this plot yet." : string.Empty);
            var results = TimeZoneInfo.ConvertTime(state.Phase == LotteryPhase.Entry ? state.Cycle.ResultsStartAt : state.PhaseEndsAt, TimeZoneInfo.Local);
            string? note = rows.Count == 0 ? null
                : state.Phase == LotteryPhase.Entry ? $"results from {results:ddd d MMM}" : $"results close {results:ddd d MMM}";
            if (DashCardTitle("Lottery entries", note, info, "Manage in Lottery ›"))
            {
                Navigate(NavTarget.Open(MainTab.Lottery));
            }

            if (rows.Count == 0)
            {
                Widgets.WrappedText(Theme.Muted, state.Phase == LotteryPhase.Entry
                    ? "No entries yet this period. Open a plot's placard in game and EstateKeeper offers to record it."
                    : entries.Count > 0 ? "No entries waiting on a draw. Earlier results are on the Lottery tab." : "No entries waiting on a draw.");
                return;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                if (i > 0)
                {
                    Rule();
                }

                DrawEntryRow(rows[i], state);
            }
        }, estimate: Widgets.CardHeightFor(line * (2 + (Math.Max(1, rows.Count) * 2.4f))));
    }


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

        // Narrow cards: drop the note before the link would clip, and move it into the info hover.
        var gap = 8 * ImGuiHelpers.GlobalScale;
        var free = Widgets.FreeAfterLastItem();
        var infoWidth = info is null ? 0 : gap + 16 * ImGuiHelpers.GlobalScale;
        var linkWidth = link is null ? 0 : gap + ImGui.CalcTextSize(link).X;
        if (note is not null && gap + ImGui.CalcTextSize("· " + note).X + infoWidth + linkWidth > free)
        {
            info = info is null ? char.ToUpperInvariant(note[0]) + note[1..] : $"{char.ToUpperInvariant(note[0])}{note[1..]}.\n{info}";
            note = null;
        }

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
    private sealed record EntryRow(LotteryEntry Entry, string? Character, int? Count, TimeSpan? Age, bool Stale, double? Chance, double? Low, double? High, bool Rough, ConfidenceLevel? Level = null)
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
                rough && chance is not null,
                estimate ? outlook!.Confidence.Level : null);
        }
    }

    /// <summary>
    /// One entry row (mock-up A): icon, "District · Ward · Plot" with size and ownership, over the entry count and its
    /// age; on the right, the chance over how much to trust it. Who entered and the deposit are in the hover. Clicking
    /// the row opens the entry on the Lottery tab.
    /// </summary>
    private void DrawEntryRow(EntryRow row, LotteryState state)
    {
        var entry = row.Entry;
        var scale = ImGuiHelpers.GlobalScale;
        var line = ImGui.GetTextLineHeight();
        var height = (line * 2) + (10 * scale);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();
        var hovered = ImGui.IsMouseHoveringRect(start, start + new Vector2(width, height)) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        if (hovered)
        {
            draw.AddRectFilled(start, start + new Vector2(width, height), ImGui.GetColorU32(Theme.Surface2), 8 * scale);
        }

        var pad = 6 * scale;
        var y1 = start.Y + (5 * scale);
        var y2 = y1 + line;
        var right = start.X + width - pad;

        // Right side first, so the address can give way on narrow windows.
        string top, bottom;
        Vector4 topColour, dot;
        if (entry.Outcome != EntryOutcome.Entered)
        {
            top = OutcomeLabel(entry.Outcome);
            topColour = OutcomeColor(entry.Outcome);
            bottom = entry.Outcome == EntryOutcome.Won ? "claim it" : "refund due";
            dot = topColour;
        }
        else if (row.Chance is { } c)
        {
            top = OddsFormat.Percent(c);
            topColour = Theme.Prediction;
            (bottom, dot) = ConfidenceWords(row.Level, state.Phase);
        }
        else
        {
            top = "—";
            topColour = Theme.Faint;
            bottom = "No chance yet";
            dot = Theme.Faint;
        }

        var dotSize = 6 * scale;
        var bottomWidth = ImGui.CalcTextSize(bottom).X + dotSize + (4 * scale);
        // A rough estimate gets the drawn tilde: the font's "~" sits high (QA on PR 67).
        var tilde = row.Rough && entry.Outcome == EntryOutcome.Entered && row.Chance is not null;
        var topWidth = ImGui.CalcTextSize(top).X + (tilde ? Widgets.TildeWidth() : 0);
        var rightWidth = Math.Max(topWidth, bottomWidth);
        ImGui.SetCursorScreenPos(new Vector2(right - topWidth, y1));
        if (tilde)
        {
            Widgets.Tilde(Theme.Faint);
            ImGui.SameLine(0, 0);
        }

        ImGui.TextColored(topColour, top);
        var bottomX = right - bottomWidth;
        draw.AddCircleFilled(new Vector2(bottomX + (dotSize / 2), y2 + (line / 2)), dotSize / 2, ImGui.GetColorU32(dot));
        ImGui.SetCursorScreenPos(new Vector2(bottomX + dotSize + (4 * scale), y2));
        ImGui.TextColored(Theme.Faint, bottom);

        // Plot.
        ImGui.SetCursorScreenPos(new Vector2(start.X + pad, start.Y + ((height - line) / 2)));
        Widgets.DistrictIcon(entry.District);
        var textX = ImGui.GetItemRectMax().X + (8 * scale);
        ImGui.SetCursorScreenPos(new Vector2(textX, y1));
        ImGui.TextColored(Theme.Text, $"{ShortDistrict(entry.District)} · Ward {entry.Ward} · Plot {entry.Plot}");
        var addressHovered = ImGui.IsItemHovered();
        CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
        var kind = $" · {entry.Size} · {(entry.Buyer == BuyerType.FreeCompany ? "FC" : "Personal")}";
        if (ImGui.GetItemRectMax().X + ImGui.CalcTextSize(kind).X < right - rightWidth - (12 * scale))
        {
            ImGui.SameLine(0, 0);
            ImGui.TextColored(Theme.Faint, kind);
        }

        // Entries and the count's age.
        ImGui.SetCursorScreenPos(new Vector2(textX, y2));
        if (row.Count is { } n)
        {
            ImGui.TextColored(Theme.Muted, $"{n} {(n == 1 ? "entry" : "entries")}");
            if (row.Age is { } age)
            {
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Faint, " · ");
                ImGui.SameLine(0, 0);
                ClockAge("counted " + ShortAge(age), age > TimeSpan.FromDays(1) ? Theme.Bad : row.Stale ? Theme.Caution : Theme.Faint);
            }
        }
        else if (entry.Outcome == EntryOutcome.Entered)
        {
            ImGui.TextColored(Theme.Faint, "No count yet");
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, height));
        if (hovered && !addressHovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip($"Entered by {row.Character ?? "an unknown character"} · {Gil.Short(entry.Deposit)} deposit"
                + (row.Low is { } l && row.High is { } h ? $"\nLikely {OddsFormat.Percent(l).TrimEnd('%')}–{OddsFormat.Percent(h)}" : string.Empty)
                + (row.Count is null && entry.Outcome == EntryOutcome.Entered ? "\nNo entry count has been seen for this plot yet. Counts come from players running PaissaHouse who pass the plot." : string.Empty)
                + "\n\nClick to open it on the Lottery tab.");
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
        var statuses = WatchStatuses(now);
        var notable = statuses.Where(s => s.Notable).Take(5).ToList();

        // Nothing for sale or changed: show a few plots anyway, so the card isn't just a title.
        var shown = notable.Count > 0 ? notable : statuses.Take(3).ToList();
        var rows = 1.8f + (Math.Max(1, shown.Count) * 1.25f);
        return (rows, () =>
        {
            var forSale = statuses.Count(s => s.ForSale);
            var changed = statuses.Count(s => s.Changed);
            string? note = watched.Count == 0 ? null
                : $"{watched.Count} {(watched.Count == 1 ? "plot" : "plots")}"
                    + (changed > 0 ? $" · {changed} changed today" : forSale == 0 ? " · none for sale right now" : $" · {forSale} for sale");
            if (DashCardTitle("Watchlist", note, "Plots you're watching, most worth a look first: for sale and fitting a goal, then what changed today (newly for sale, or 3 or more new entries), then the rest. Click one to open it in the Plots tab.", "Open watchlist ›"))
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
            var neededLevel = 0;
            foreach (var status in shown)
            {
                var plot = status.Plot;
                Rule();
                var row = RowStart();
                Widgets.DistrictIcon(plot.District);
                ImGui.SameLine(0, 8 * scale);
                ImGui.TextColored(Theme.Text, $"{ShortDistrict(plot.District)} · Ward {plot.Ward} · Plot {plot.Plot}");
                CopyAddressOnClick(plot.District, plot.Ward, plot.Plot);
                ImGui.SameLine(0, 6 * scale);
                ImGui.TextColored(Theme.Faint, $"· {plot.Size}");

                var (sale, colour) = status switch
                {
                    { NewlyForSale: true } => ($"Now for sale · {EntriesText(status.Entries)}", Theme.Good),
                    { Changed: true, EntriesAdded: { } added } => ($"+{added} entries today · {status.Entries} now", Theme.Caution),
                    { ForSale: true } => ($"For sale · {EntriesText(status.Entries)}", Theme.Good),
                    _ => ("Not for sale", Theme.Faint),
                };
                // Shorten rather than clip in narrow cards: the short text, then without the pill.
                var shortSale = status switch
                {
                    { NewlyForSale: true } => "Now for sale",
                    { Changed: true, EntriesAdded: { } gained } => $"+{gained} today",
                    _ => sale,
                };
                // Shorten rather than clip in narrow cards, the same way for every row: the short text first, then
                // no pills. The level is the most any row needed last frame, so the list reads consistently.
                var tag = status.FitsGoal ? "fits goal" : null;
                var free = Widgets.FreeAfterLastItem();
                float Width(string text, string? pill) => ImGui.CalcTextSize(text).X + (pill is null ? 0 : Widgets.PillWidth(pill) + ImGui.GetStyle().ItemSpacing.X);
                var need = Width(sale, tag) <= free ? 0 : Width(shortSale, tag) <= free ? 1 : 2;
                neededLevel = Math.Max(neededLevel, need);
                var level = Math.Max(watchShortLevel, need);
                if (level >= 1)
                {
                    sale = shortSale;
                }

                if (level >= 2)
                {
                    tag = null;
                }

                var tagWidth = tag is null ? 0 : Widgets.PillWidth(tag) + ImGui.GetStyle().ItemSpacing.X;
                var saleWidth = ImGui.CalcTextSize(sale).X;
                if (free >= saleWidth + tagWidth)
                {
                    Widgets.SameLineRight(saleWidth + tagWidth);
                    if (tag is not null)
                    {
                        Widgets.Pill(tag, Theme.Muted);
                        if (ImGui.IsItemHovered())
                        {
                            Widgets.Tooltip("One of your housing goals wants a plot like this.");
                        }

                        ImGui.SameLine();
                    }

                    ImGui.TextColored(colour, sale);
                }

                if (RowClicked(row, "Open this plot in the Plots tab"))
                {
                    Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
                }
            }

            watchShortLevel = neededLevel;
            var more = watched.Count - shown.Count;
            if (more > 0)
            {
                var quiet = statuses.Except(shown).All(s => !s.Notable);
                ImGui.TextColored(Theme.Faint, quiet ? $"+{more} more with no change" : $"+{more} more");
            }
        });
    }

    private static string EntriesText(int? entries) => entries is { } n ? $"{n} {(n == 1 ? "entry" : "entries")}" : "no count yet";

    private IReadOnlyList<WatchStatus> watchCache = [];
    private DateTimeOffset watchCacheAt;
    private int watchCacheCount = -1;

    /// <summary>
    /// The watchlist in Overview order (WatchlistPriority), worked out at most every 30 seconds: the day-ago entry
    /// counts come from the lottery history, which is too big to scan every frame.
    /// </summary>
    private IReadOnlyList<WatchStatus> WatchStatuses(DateTimeOffset now)
    {
        var watched = plugin.Store.Watchlist.All;
        if (watched.Count == watchCacheCount && now - watchCacheAt < TimeSpan.FromSeconds(30))
        {
            return watchCache;
        }

        var goals = plugin.Store.Data.Budgets.Where(g => g.IsHouse && g.IsActive).ToList();
        var observations = plugin.Store.History.Data.Observations;
        var statuses = new List<WatchStatus>(watched.Count);
        foreach (var plot in watched)
        {
            var opportunity = OpportunitiesOf(plot.World, now)
                .FirstOrDefault(o => o.Plot.District == plot.District && o.Plot.Ward == plot.Ward && o.Plot.Plot == plot.Plot);
            var live = opportunity?.Plot;
            var fits = live is not null && goals.Any(g => HousingGoals.Wants(g, live));
            var isNew = live is not null && now - live.FirstSeen < WatchlistPriority.Window;
            var added = live is { IsLottery: true }
                ? WatchlistPriority.EntriesAdded(observations, plot.World, plot.District, plot.Ward, plot.Plot, plugin.Store.Clock.CycleAt(now).EntryStartsAt, live.Entries, now)
                : null;
            statuses.Add(new WatchStatus(plot, live is not null, fits, live?.Entries, isNew, added));
        }

        watchCache = WatchlistPriority.Order(statuses);
        watchCacheAt = now;
        watchCacheCount = watched.Count;
        return watchCache;
    }

    private (float Rows, Action Body) EstatesCard(DateTimeOffset now)
    {
        var estates = plugin.Store.Estates.Statuses(now).Take(4).ToList();
        var rows = 1.6f + Math.Max(1, estates.Count) * 2.1f;
        return (rows, () =>
        {
            SectionTitle(FontAwesomeIcon.Home, "Your homes", plugin.Store.Estates.All.Count.ToString());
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
                var at = ImGui.GetCursorPos();
                var trip = Trip.For(estate);
                var frame = ImGui.GetFrameHeight();
                var room = row.Width - (trip is null ? 0 : frame + ImGui.GetStyle().ItemSpacing.X);
                var state = estate.CanBeDemolished
                    ? DemolitionText.Summary(status, now, TimeZoneInfo.Local, plugin.Store.Characters.Find(estate.OwnerCharacterId)?.Name)
                    : $"{Estate.KindName(estate.Kind)} · no demolition timer";
                var shown = FitText(state, room);
                ImGui.TextColored(Theme.Text, FitText(estate.Label, room));
                ImGui.TextColored(estate.CanBeDemolished ? DemolitionColor(status) : Theme.Faint, shown);
                if (trip is not null)
                {
                    var next = ImGui.GetCursorPosY();
                    ImGui.SetCursorPos(new Vector2(at.X + row.Width - frame, at.Y + ((next - ImGui.GetStyle().ItemSpacing.Y - at.Y - frame) / 2)));
                    DrawTravel(trip.Place, $"##dash-travel-{estate.Id}", TravelLook.QuietIcon);
                    ImGui.SetCursorPosY(next);
                }

                const string Open = "Open this home in Your homes";
                if (RowClicked(row, shown == state ? Open : $"{estate.Label}\n{state}\n{Open}"))
                {
                    Navigate(NavTarget.Estate(estate.Id));
                }
            }
        });
    }

    private (float Rows, Action Body) PlotsCard(DateTimeOffset now, LotteryState state)
    {
        // The same ranking as Best opportunity (owner, 2026-12-20), so the two never disagree about the top plot.
        var hasGoal = plugin.Store.Data.Budgets.Any(g => g.IsHouse && g.IsActive);
        var best = BestOpportunity.Rank(
                plugin.Configuration.WatchedWorlds.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(w => OpportunitiesOf(w, now))
                    .Where(o => !RuledOut(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot)),
                hasGoal)
            .Take(3)
            .ToList();
        var rows = 1.6f + Math.Max(1, best.Count) * 2.1f;
        return (rows, () =>
        {
            SectionTitle(FontAwesomeIcon.MapMarkedAlt, hasGoal ? "Best plots for your goals" : "Best plots right now", all: MainTab.Plots);
            ImGui.Separator();
            if (best.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, state.Phase == LotteryPhase.Entry ? "No open lottery plots stand out right now." : "Plots open for entries in the next entry period.");
                return;
            }

            foreach (var o in best)
            {
                var plot = o.Plot;
                var outlook = o.Outlook;
                var row = RowStart();
                ImGui.TextColored(Theme.Text, $"{ShortDistrict(plot.District)} · W{plot.Ward} P{plot.Plot}");
                var odds = outlook is null ? o.Odds
                    : outlook.ProjectedChanceLow is not null ? $"{outlook.ProjectedOddsText} winning chance" : $"{outlook.CurrentOddsText} at last count";
                var entries = outlook?.Count.Reported is { } n ? $"{n.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(n == 1 ? "entry" : "entries")} · " : string.Empty;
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
