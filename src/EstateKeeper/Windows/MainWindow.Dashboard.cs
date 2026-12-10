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
        var sections = DashboardLayout.Resolve(situation, config.DashboardOrder, config.HiddenDashboard ?? []);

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
                Widgets.Card($"##dash-{section}", Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * card.Rows), card.Body);
            }
            else
            {
                DrawFullSection(section, now, state);
            }

            ImGuiHelpers.ScaledDummy(6f);
        }
    }

    private DashboardSituation Situation(DateTimeOffset now) => new(
        plugin.Store.Estates.All.Any(e => e.CanBeDemolished),
        plugin.Store.Data.Budgets.Any(g => g.IsHouse),
        plugin.Store.Entries.InCycle(now).Count > 0);

    private void DrawDashboardCustomize(DashboardSituation situation)
    {
        using var popup = ImRaii.Popup("##dashboard-customize");
        if (!popup)
        {
            return;
        }

        var config = plugin.Configuration;
        var hidden = config.HiddenDashboard ??= [];
        var auto = config.DashboardOrder is null;
        ImGui.TextColored(Theme.Text, "Overview sections");
        if (ImGui.Checkbox("Arrange for my situation", ref auto))
        {
            config.DashboardOrder = auto ? null : DashboardLayout.Full(situation, null);
            plugin.SaveConfiguration();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Puts your houses first if you own one and aren't house hunting, and entries, plots and odds first if you are.");
        }

        ImGui.Separator();
        var order = DashboardLayout.Full(situation, config.DashboardOrder);
        foreach (var section in order)
        {
            var shown = !hidden.Contains(section);
            if (ImGui.Checkbox($"{SectionName(section)}##show-{section}", ref shown))
            {
                hidden.RemoveAll(s => s == section);
                if (!shown)
                {
                    hidden.Add(section);
                }

                plugin.SaveConfiguration();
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
            hidden.Clear();
            plugin.SaveConfiguration();
        }
    }

    private static string SectionName(DashboardSection section) => section switch
    {
        DashboardSection.Attention => "Needs attention",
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
            case DashboardSection.Entries: DrawActiveEntries(now, state); break;
            default: DrawCharacterFooter(now); break;
        }
    }

    private void DrawHalfPair(DashboardSection left, DashboardSection right, DateTimeOffset now, LotteryState state)
    {
        var a = HalfCard(left, now, state);
        var b = HalfCard(right, now, state);
        var height = Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * Math.Max(a.Rows, b.Rows));
        using var table = ImRaii.Table($"##dash-pair-{left}-{right}", 2, ImGuiTableFlags.SizingStretchSame);
        if (!table)
        {
            return;
        }

        ImGui.TableNextColumn();
        Widgets.Card($"##dash-{left}", height, a.Body);
        ImGui.TableNextColumn();
        Widgets.Card($"##dash-{right}", height, b.Body);
    }

    private (float Rows, Action Body) HalfCard(DashboardSection section, DateTimeOffset now, LotteryState state) => section switch
    {
        DashboardSection.Watchlist => WatchlistCard(now),
        DashboardSection.Goals => GoalsCard(),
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

    private void DrawAttention(DateTimeOffset now)
    {
        var actions = plugin.Store.Entries.ActionItems(now);
        if (actions.Count == 0 && EstateAttentionCount(now) == 0)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Entry, FontAwesomeIcon.CheckCircle.ToIconString());
            }

            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, "You're all caught up");
            ImGui.TextColored(Theme.Muted, "No results, refunds or deadlines need attention.");
            ImGui.EndGroup();
            return;
        }

        var focused = BeginFocus(AttentionKey);
        Widgets.Eyebrow("Needs attention");
        foreach (var action in actions)
        {
            DrawActionRow(action, now);
        }

        DrawEstateAttention(now);
        EndFocus(focused);
    }

    /// <summary>The focus key of the Overview's "Needs attention" section.</summary>
    private const string AttentionKey = "section:attention";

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
        var closing = outlook is { Count.EntriesOpen: true, ProjectedChanceLow: not null } && state.Phase == LotteryPhase.Entry
            ? $"{outlook.ProjectedOddsText} · {PlotOutlook.Label(outlook.Confidence.Level).ToLowerInvariant()} confidence"
            : null;

        var line = ImGui.GetTextLineHeightWithSpacing();
        var rows = 6.6f + (closing is null ? 0 : 1) + 1;
        Widgets.Card($"##dash-entry-{entry.Id}", Widgets.CardHeightFor(line * rows), () =>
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
            void Figure(int column, string label, string value, Vector4 color)
            {
                if (column > 0)
                {
                    ImGui.SameLine(startX + (column * (width + spacing)));
                }

                ImGui.BeginGroup();
                ImGui.TextColored(Theme.Muted, label);
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(color, value);
                }

                ImGui.EndGroup();
            }

            Figure(0, "Deposit", Gil.Short(entry.Deposit), Theme.Text);
            Figure(1, "Last reported", count?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—", Theme.Text);
            Figure(2, "Current odds", chance is { } p ? OddsFormat.Percent(p) : "—", Theme.Results);

            if (closing is not null)
            {
                ImGui.TextColored(Theme.Muted, "Projected odds at close");
                Widgets.SameLineRight(ImGui.CalcTextSize(closing).X);
                ImGui.TextColored(Theme.Results, closing);
            }

            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(Theme.Faint, FontAwesomeIcon.Clock.ToIconString());
            }

            ImGui.SameLine();
            var stale = outlook?.Freshness == Core.Prediction.CountFreshness.Stale;
            ImGui.TextColored(stale ? Theme.Results : Theme.Faint, live is null
                ? "Not seen in PaissaDB's open plots right now"
                : outlook is null
                    ? "Entry count unavailable"
                    : outlook.UpdatedText + (stale ? " · may be out of date" : string.Empty));
        });

        if (ClickLastItem("Open this entry in the Lottery tab"))
        {
            Navigate(NavTarget.Entry(entry.Id));
        }

        return chance;
    }

    private (float Rows, Action Body) WatchlistCard(DateTimeOffset now)
    {
        var watched = plugin.Store.Watchlist.All;
        var shown = watched.Take(4).ToList();
        var rows = 1.6f + Math.Max(1, shown.Count) * 2.1f;
        return (rows, () =>
        {
            SectionTitle(FontAwesomeIcon.Bookmark, "Watchlist", watched.Count.ToString());
            ImGui.Separator();
            if (shown.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, "Right-click a plot in the Plots tab, or open its placard, to watch it.");
                return;
            }

            var entered = plugin.Store.Entries.InCycle(now);
            foreach (var plot in shown)
            {
                var row = RowStart();
                ImGui.TextColored(Theme.Text, $"{HousingInfo.Name(plot.District).Replace("The ", string.Empty)} · W{plot.Ward} P{plot.Plot}");
                var live = plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
                var isEntered = entered.Any(e => e.Outcome == EntryOutcome.Entered && plot.IsAt(e.World, e.District, e.Ward, e.Plot));
                var detail = isEntered ? "Entered"
                    : live is null ? "Not for sale right now"
                    : live is { IsLottery: true } && OutlookOf(live, now) is { CurrentChance: not null } o ? $"{o.CurrentOddsText} if you enter now"
                    : "For sale";
                ImGui.TextColored(isEntered ? Theme.Muted : live is null ? Theme.Faint : Theme.Entry, $"{plot.Size} · {detail}");
                if (RowClicked(row, "Open this plot in the Plots tab"))
                {
                    Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
                }
            }
        });
    }

    private (float Rows, Action Body) GoalsCard()
    {
        var goals = plugin.Store.Data.Budgets.Take(3).ToList();
        var rows = 1.6f + Math.Max(1, goals.Count) * 3.4f;
        return (rows, () =>
        {
            SectionTitle(FontAwesomeIcon.Bullseye, "Housing goals", plugin.Store.Data.Budgets.Count.ToString());
            ImGui.Separator();
            if (goals.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, "Set a goal in the Planner tab.");
                if (ImGui.SmallButton("Open the Planner"))
                {
                    Navigate(NavTarget.Open(MainTab.Planner));
                }

                return;
            }

            foreach (var goal in goals)
            {
                var status = BudgetMath.Status(goal, plugin.Store.Characters.All, plugin.Store.Data.Gil, plugin.Store.Entries.All, HousingGoals.ItemsFor(goal, plugin.Store.Data.Wishlist));
                var row = RowStart();
                ImGui.TextColored(Theme.Text, goal.Name);
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, $"{Gil.Short(status.Available)} / {Gil.Short(status.Needed)}");
                }

                Widgets.ProgressLine(status.Progress, status.Funding == Funding.FullyFunded ? Theme.Entry : Theme.Accent);
                var (label, color) = FundingLabel(status.Funding);
                ImGui.TextColored(Theme.Muted, $"{status.Progress * 100:0}% funded");
                ImGui.SameLine();
                ImGui.TextColored(color, $"· {label}");
                if (RowClicked(row, status.Funding == Funding.FullyFunded ? "Open this goal in the Planner" : "Open this goal's budget in the Planner"))
                {
                    Navigate(NavTarget.Goal(goal.Id));
                }
            }
        });
    }

    private (float Rows, Action Body) EstatesCard(DateTimeOffset now)
    {
        var estates = plugin.Store.Estates.All.OrderBy(e => e.CanBeDemolished ? e.DemolitionAt : DateTimeOffset.MaxValue).Take(4).ToList();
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

            foreach (var estate in estates)
            {
                var row = RowStart();
                ImGui.TextColored(Theme.Text, estate.Label);
                if (estate.CanBeDemolished)
                {
                    var left = estate.DemolitionAt - now;
                    ImGui.TextColored(DemolitionColor(estate, now), left > TimeSpan.Zero
                        ? $"Visited {AlertMessages.Ago(now - estate.LastVisitAt)} · {AlertMessages.Duration(left)} until demolition"
                        : "Visit now: past the demolition timer");
                }
                else
                {
                    ImGui.TextColored(Theme.Faint, $"{Estate.KindName(estate.Kind)} · no demolition timer");
                }

                if (RowClicked(row, "Open this estate in the Estates tab"))
                {
                    Navigate(NavTarget.Estate(estate.Id));
                }
            }
        });
    }

    private (float Rows, Action Body) PlotsCard(DateTimeOffset now, LotteryState state)
    {
        var goals = plugin.Store.Data.Budgets.Where(g => g.IsHouse).ToList();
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
                var odds = outlook!.ProjectedChanceLow is not null ? $"{outlook.ProjectedOddsText} at close" : $"{outlook.CurrentOddsText} now";
                ImGui.TextColored(Theme.Entry, $"{plot.Size} · {Gil.Short(plot.Price)} · {odds}");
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
            ImGui.SetTooltip(string.Join("\n", characters.Select(c => $"{c.Name} · {c.HomeWorldName} · {(c.ContentId == current ? "online" : $"seen {AlertMessages.Ago(now - c.LastSeen)}")}")));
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
