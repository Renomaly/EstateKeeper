using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>
/// The Overview's three headline sections, each answering one question at a glance:
/// is there anything I need to do, am I making progress towards my goals, and is anything worth a look.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>The focus key of the Overview's "Needs your attention" section.</summary>
    private const string AttentionKey = "section:attention";

    /// <summary>One thing the player needs to do: what, where, by when, and where clicking it leads.</summary>
    private sealed record AttentionRow(
        FontAwesomeIcon Icon,
        Vector4 Color,
        string Title,
        string Where,
        string When,
        Vector4 WhenColor,
        NavTarget Target,
        int Rank,
        DateTimeOffset Due,
        Chore? Chore = null);

    private static string Place(ResidentialDistrict district, int ward, int plot) =>
        $"{HousingInfo.Name(district).Replace("The ", string.Empty, StringComparison.Ordinal)} · Ward {ward} · Plot {plot}";

    /// <summary>Red inside a day, amber inside three days, otherwise quiet.</summary>
    private static Vector4 DeadlineColor(DateTimeOffset? due, DateTimeOffset now) => due is not { } at ? Theme.Danger
        : at - now <= TimeSpan.FromDays(1) ? Theme.Danger
        : at - now <= TimeSpan.FromDays(3) ? Theme.Results
        : Theme.Muted;

    private List<AttentionRow> AttentionRows(DateTimeOffset now)
    {
        var rows = new List<AttentionRow>();
        foreach (var action in plugin.Store.Entries.ActionItems(now))
        {
            var entry = action.Entry;
            var place = Place(entry.District, entry.Ward, entry.Plot);
            var left = action.DueAt is { } at && at > now ? AlertMessages.Duration(at - now) : null;
            var color = DeadlineColor(action.DueAt, now);
            var target = NavTarget.For(action);
            var due = action.DueAt ?? now;
            rows.Add(action.Kind switch
            {
                ActionKind.ClaimPlot => new(FontAwesomeIcon.ExclamationCircle, Theme.Danger, "Claim your winning plot", place,
                    left is null ? "Claim deadline passed" : $"Deadline in {left}", Theme.Danger, target, 0, due),
                ActionKind.CollectRefund => new(FontAwesomeIcon.Coins, Theme.Results, "Collect lottery refund", $"{Gil.Full(entry.Deposit)} available · {place}",
                    left is null ? "Refund window closed" : $"Refund expires in {left}", color, target, 2, due),
                ActionKind.CheckResult => new(FontAwesomeIcon.Search, Theme.Accent, "Check your lottery result", place,
                    left is null ? "Results period ended" : $"Results close in {left}", color, target, 1, due),
                _ => new(FontAwesomeIcon.PenSquare, Theme.Accent, "Record your lottery result", place,
                    "The lottery has ended", Theme.Muted, target, 3, due),
            });
        }

        foreach (var status in plugin.Store.Estates.Statuses(now).Where(s => s.NeedsAttention))
        {
            var estate = status.Estate;
            var color = DemolitionColor(status);
            var where = status.Confirmed
                ? $"{estate.Label} · last visit seen {AlertMessages.Ago(now - estate.LastVisitAt)}"
                : $"{estate.Label} · no visit seen yet";
            rows.Add(new(
                FontAwesomeIcon.Home,
                color,
                DemolitionText.Action(status),
                where,
                DemolitionText.Due(status, TimeZoneInfo.Local),
                color,
                NavTarget.Estate(estate.Id),
                status.IsUrgent ? 0 : 1,
                status.EarliestAt ?? DateTimeOffset.MaxValue));
        }

        foreach (var estate in plugin.Store.Estates.All)
        {
            foreach (var chore in estate.Chores.Where(c => c.Remind && c.IsDue(now)))
            {
                var dueAt = chore.DueAt(now);
                rows.Add(new(
                    FontAwesomeIcon.Tasks,
                    Theme.Results,
                    chore.Title,
                    estate.Label,
                    chore.LastDoneAt is null ? "Not done yet" : $"Due since {AlertMessages.Ago(now - dueAt)}",
                    Theme.Muted,
                    NavTarget.Estate(estate.Id),
                    4,
                    dueAt,
                    chore));
            }
        }

        return rows.OrderBy(r => r.Rank).ThenBy(r => r.Due).ToList();
    }

    /// <summary>Is there anything I need to do?</summary>
    private void DrawAttention(DateTimeOffset now)
    {
        var rows = AttentionRows(now);
        var line = ImGui.GetTextLineHeightWithSpacing();
        var height = rows.Count == 0 ? line * 1.1f : line * (1.6f + (rows.Count * 3.55f));
        var focused = BeginFocus(AttentionKey);
        AutoCard("##dash-attention", Theme.Surface, () =>
        {
            if (rows.Count == 0)
            {
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(Theme.Entry, FontAwesomeIcon.CheckCircle.ToIconString());
                }

                // Round 2: one compact line (Renomaly approved overview-round2-concept.png, 2026-12-14).
                ImGui.SameLine();
                ImGui.TextColored(Theme.Text, "You're all caught up");
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Faint, " · no results, claims, refunds or visits to do");
                if (customizePending)
                {
                    customizePending = false;
                    ImGui.SameLine();
                    DrawCustomizeLink(rightAligned: true);
                }

                return;
            }

            HeadlineTitle("Needs your attention", rows.Count == 1 ? "1 action" : $"{rows.Count} actions");
            for (var i = 0; i < rows.Count; i++)
            {
                if (i > 0)
                {
                    ImGui.Separator();
                }

                DrawAttentionRow(rows[i], now);
            }
        }, estimate: Widgets.CardHeightFor(height));
        EndFocus(focused);
    }

    private void DrawAttentionRow(AttentionRow item, DateTimeOffset now)
    {
        var row = RowStart();
        ImGuiHelpers.ScaledDummy(1f);
        Widgets.IconTile(item.Icon, item.Color);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, item.Title);
        ImGui.TextColored(Theme.Muted, item.Where);
        ImGui.TextColored(item.WhenColor, item.When);
        ImGui.EndGroup();

        var chevron = ChevronWidth();
        if (item.Chore is { } chore)
        {
            var done = "Done";
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - (ImGui.CalcTextSize(done).X + (ImGui.GetStyle().FramePadding.X * 2) + chevron + ImGui.GetStyle().ItemSpacing.X)));
            if (ImGui.SmallButton($"{done}##ov-{chore.Id}"))
            {
                chore.LastDoneAt = now;
                plugin.Store.Save();
            }
        }

        DrawChevron(row);
        if (RowClicked(row, item.Target.Tab switch
        {
            MainTab.Estates => "Open this estate in the Estates tab",
            _ => "Open this entry in the Lottery tab",
        }))
        {
            Navigate(item.Target);
        }
    }

    /// <summary>Am I making progress towards my housing goals?</summary>
    private void DrawGoals()
    {
        var all = HousingGoals.Active(plugin.Store.Data.Budgets);
        var goals = all.Take(3).ToList();
        var line = ImGui.GetTextLineHeightWithSpacing();
        var height = goals.Count == 0 ? line * 3.2f : line * (1.6f + (goals.Count * 3.4f));
        AutoCard("##dash-goals", Theme.Surface, () =>
        {
            HeadlineTitle("Housing goals", all.Count > goals.Count ? $"{goals.Count} of {all.Count}" : null);
            if (goals.Count == 0)
            {
                ImGui.TextColored(Theme.Muted, "Set a goal, such as a medium house of your own, and see how close you are.");
                if (ImGui.SmallButton("Set a housing goal"))
                {
                    Navigate(NavTarget.Open(MainTab.Planner));
                }

                return;
            }

            for (var i = 0; i < goals.Count; i++)
            {
                if (i > 0)
                {
                    ImGuiHelpers.ScaledDummy(2f);
                }

                DrawGoalProgress(goals[i]);
            }
        }, estimate: Widgets.CardHeightFor(height));
    }

    private void DrawGoalProgress(Budget goal)
    {
        // A later path step is measured on the gil the earlier steps leave (GoalPathMath, audit 2026-12-20).
        var own = OwnStatus(goal);
        var path = PathPlanOf(plugin.Store.Data.Budgets, goal);
        var status = GoalPathMath.StatusOnPath(own, path.StepOf(goal));
        var funded = status.Funding == Funding.FullyFunded;
        var color = funded ? Theme.Entry : Theme.Accent;
        var row = RowStart();

        ImGui.TextColored(Theme.Text, goal.Name);
        if (path.IsSequential && path.NumberOf(goal) is var number and > 1)
        {
            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(Theme.Faint, $"step {number}" + (path.Steps[number - 1].Kind == PathStepKind.Relocation ? " · relocation" : string.Empty));
        }
        var percent = $"{Math.Min(status.Progress, 1f) * 100:0}%";
        using (plugin.Fonts.Stat.Push())
        {
            Widgets.SameLineRight(ImGui.CalcTextSize(percent).X);
            ImGui.TextColored(color, percent);
        }

        Widgets.ProgressLine(status.Progress, color);
        ImGui.TextColored(Theme.Muted, $"{Gil.Short(status.Available)} of {Gil.Short(status.Needed)}" + (own.Available > status.Available ? " after earlier steps" : string.Empty));
        if (!funded)
        {
            var (label, labelColor) = FundingLabel(status);
            Widgets.SameLineRight(ImGui.CalcTextSize(label).X);
            ImGui.TextColored(labelColor, label);
        }

        // Round 2: one reading of the goal's gil a day, and a pace estimate once there's a week of it.
        var now = DateTimeOffset.UtcNow;
        if (own.Available > 0 && GoalPace.Record(goal.Progress, own.Available, now))
        {
            plugin.Store.Save();
        }

        if (!funded && GoalPace.DaysToGo(goal.Progress, status.Shortfall, now) is { } days)
        {
            ImGui.TextColored(Theme.Faint, $"At your last 30 days' pace, about {days} {(days == 1 ? "day" : "days")}");
        }

        if (RowClicked(row, funded ? "Open this goal in the Planner" : "Open this goal's finances in the Planner"))
        {
            Navigate(NavTarget.Goal(goal.Id));
        }
    }

    /// <summary>Are there any opportunities worth looking at?</summary>
    private void DrawBestOpportunity(DateTimeOffset now, LotteryState state)
    {
        var hasHouseGoal = plugin.Store.Data.Budgets.Any(g => g.IsHouse && g.IsActive);
        var best = BestOpportunity.Pick(
            plugin.Configuration.WatchedWorlds.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(w => OpportunitiesOf(w, now))
                .Where(o => !RuledOut(o.Plot.World, o.Plot.District, o.Plot.Ward, o.Plot.Plot)),
            hasHouseGoal);
        var line = ImGui.GetTextLineHeightWithSpacing();
        AutoCard("##dash-opportunity", Theme.Surface, () =>
        {
            if (best is null)
            {
                // Round 2: a compact title with Browse plots on the right, and one faint line.
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, "Best opportunity");
                }

                const string browse = "Browse plots";
                Widgets.SameLineRight(ImGui.CalcTextSize(browse).X + (ImGui.GetStyle().FramePadding.X * 2));
                if (ImGui.SmallButton($"{browse}##dash-browse"))
                {
                    Navigate(NavTarget.Open(MainTab.Plots));
                }

                var opens = TimeZoneInfo.ConvertTime(state.Cycle.EndsAt, TimeZoneInfo.Local);
                Widgets.Hint(state.Phase == LotteryPhase.Entry
                    ? "Nothing stands out right now. EstateKeeper keeps looking as entries come in."
                    : $"Shows the best plot for you when entries open on {opens:ddd d MMM}.");
                return;
            }

            HeadlineTitle("Best opportunity for you", null);

            var plot = best.Plot;
            var row = RowStart();
            ImGuiHelpers.ScaledDummy(1f);
            Widgets.DistrictTile(plot.District);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, HousingInfo.Name(plot.District));
            var world = plugin.Configuration.WatchedWorlds.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1 ? $" · {plot.World}" : string.Empty;
            var entries = plot.IsLottery && best.Outlook?.Count.Reported is { } n ? $" · {n.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(n == 1 ? "entry" : "entries")}" : string.Empty;
            ImGui.TextColored(Theme.Muted, $"{plot.Size} · Ward {plot.Ward} · Plot {plot.Plot} · {Gil.Short(plot.Price)}{entries}{world}");
            ImGui.TextColored(best.Tone == OpportunityTone.Good ? Theme.Entry : Theme.Muted, best.Reason);
            ImGui.EndGroup();
            DrawChevron(row);
            if (RowClicked(row, "Open this plot's details in the Plots tab"))
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
            }
        }, estimate: Widgets.CardHeightFor(line * (best is null ? 2.6f : 4.9f)));
    }

    /// <summary>A headline section's title, with an optional quiet note on the right such as "2 actions".</summary>
    private void HeadlineTitle(string title, string? note)
    {
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, title);
        }

        var customize = customizePending;
        customizePending = false;
        var link = customize ? ImGui.CalcTextSize("Customize").X + (ImGui.GetStyle().FramePadding.X * 2) : 0f;
        if (note is not null)
        {
            var dot = customize ? " ·" : string.Empty;
            Widgets.SameLineRight(ImGui.CalcTextSize(note + dot).X + link + (customize ? ImGui.GetStyle().ItemSpacing.X : 0));
            ImGui.TextColored(Theme.Muted, note + dot);
            if (customize)
            {
                ImGui.SameLine();
                DrawCustomizeLink(rightAligned: false);
            }
        }
        else if (customize)
        {
            Widgets.SameLineRight(link);
            DrawCustomizeLink(rightAligned: false);
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    private static float ChevronWidth()
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            return ImGui.CalcTextSize(FontAwesomeIcon.ChevronRight.ToIconString()).X;
        }
    }

    /// <summary>Draws a chevron at the right edge of a row, centred on the row's height, to show it opens something.</summary>
    private static void DrawChevron((Vector2 Start, float Width) row)
    {
        var bottom = ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = FontAwesomeIcon.ChevronRight.ToIconString();
            var size = ImGui.CalcTextSize(glyph);
            var pos = new Vector2(row.Start.X + row.Width - size.X, row.Start.Y + ((bottom - row.Start.Y - size.Y) / 2));
            ImGui.GetWindowDrawList().AddText(pos, ImGui.GetColorU32(Theme.Faint), glyph);
        }
    }
}
