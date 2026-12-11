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

        // A small "Customize" link above the first section.
        var customize = "Customize";
        var customizeWidth = ImGui.CalcTextSize(customize).X + (ImGui.GetStyle().FramePadding.X * 2);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - customizeWidth));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        if (ImGui.SmallButton($"{customize}##dash-customize"))
        {
            ImGui.OpenPopup("##dashboard-customize");
        }

        ImGui.PopStyleColor(2);
        DrawDashboardCustomize(situation);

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

        // Entries on the same plot share one draw, so chances are combined per plot, not per entry.
        var odds = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (DrawEntryCard(entry, now, state) is { } chance)
            {
                odds[$"{entry.World}|{entry.District}|{entry.Ward}|{entry.Plot}"] = chance;
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        if (odds.Count > 1)
        {
            ImGui.TextColored(Theme.Entry, $"Chance at least one wins if entries closed now: {OddsFormat.Percent(LotteryOdds.AtLeastOne(odds.Values))}");
        }
    }

    /// <summary>Draws one entry with its deposit, participants and odds. Returns the current chance of winning, when known.</summary>
    private double? DrawEntryCard(LotteryEntry entry, DateTimeOffset now, LotteryState state)
    {
        var character = plugin.Store.Characters.Find(entry.CharacterId);
        var live = plugin.Store.FindLive(entry.World, entry.District, entry.Ward, entry.Plot);
        var outlook = live is not null && entry.Outcome == EntryOutcome.Entered ? OutlookOf(live, now) : null;
        var count = outlook?.Count.Reported;
        var chance = outlook?.CurrentChance;
        // One chance: the estimate at the close while entries are open, otherwise the chance at the count (the draw's odds).
        var estimate = outlook is { Count.EntriesOpen: true, ProjectedChanceLow: not null } && state.Phase == LotteryPhase.Entry;
        var chanceText = outlook is null ? "—" : estimate ? outlook.ProjectedOddsText : outlook.CurrentOddsText;
        var chanceNote = estimate ? $"{PlotOutlook.Label(outlook!.Confidence.Level)} confidence" : null;

        var line = ImGui.GetTextLineHeightWithSpacing();
        var rows = 6.6f + 1;
        AutoCard($"##dash-entry-{entry.Id}", Theme.Surface, () =>
        {
            Widgets.DistrictTile(entry.District);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, HousingInfo.Name(entry.District));
            ImGui.TextColored(Theme.Muted, $"Ward {entry.Ward} · Plot {entry.Plot} · {entry.Size} · {HousingInfo.Name(entry.Buyer)}");
            ImGui.TextColored(Theme.Muted, character?.Name ?? "Unknown character");
            ImGui.EndGroup();
            var status = OutcomeLabel(entry.Outcome);
            Widgets.SameLineRight(Widgets.PillWidth(status));
            Widgets.Pill(status, OutcomeColor(entry.Outcome));
            ImGui.Separator();

            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var width = (ImGui.GetContentRegionAvail().X - (spacing * 2)) / 3;
            var startX = ImGui.GetCursorPosX();
            void Figure(int column, string label, string value, Vector4 color, string? note = null, FontAwesomeIcon? icon = null, Vector4? labelColor = null)
            {
                if (column > 0)
                {
                    ImGui.SameLine(startX + (column * (width + spacing)));
                }

                ImGui.BeginGroup();
                if (icon is { } i)
                {
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.TextColored(labelColor ?? Theme.Muted, i.ToIconString());
                    }

                    ImGui.SameLine();
                }

                ImGui.TextColored(labelColor ?? Theme.Muted, label);
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(color, value);
                }

                if (note is not null)
                {
                    ImGui.TextColored(Theme.Faint, note);
                }

                ImGui.EndGroup();
            }

            // Bids: the count, with when it was scanned in place of a label (amber when it may be out of date).
            var stale = outlook?.Freshness == Core.Prediction.CountFreshness.Stale;
            var entriesText = count is { } c ? $"{c.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(c == 1 ? "entry" : "entries")}" : "—";
            var scanned = live is null ? "Not open right now" : outlook is null ? "Count unavailable" : outlook.UpdatedText;
            Figure(0, "Deposit", Gil.Short(entry.Deposit), Theme.Text);
            Figure(1, scanned, entriesText, Theme.Text, stale ? "May be out of date" : null, FontAwesomeIcon.Clock, stale ? Theme.Results : Theme.Faint);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Everyone's entries on this plot, yours included, as last scanned by a PaissaHouse user. The real count can be higher.");
            }

            Figure(2, estimate ? "Estimated winning chance" : "Winning chance", chanceText, estimate ? Theme.Prediction : Theme.Text, chanceNote);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(estimate
                    ? $"Your chance when entries close, from the expected final count. With {count?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "the current"} entries it would be {outlook!.CurrentOddsText}."
                    : "Your chance in the draw with the count as it stands.");
            }
        }, estimate: Widgets.CardHeightFor(line * rows));

        if (ClickLastItem("Open this entry in the Lottery tab"))
        {
            Navigate(NavTarget.Entry(entry.Id));
        }

        return chance;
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
