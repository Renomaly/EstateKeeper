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
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The Overview's three headline sections, each answering one question at a glance:
/// is there anything I need to do, am I making progress towards my goals, and is anything worth a look.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>The focus key of the Overview's "Needs your attention" section.</summary>
    private const string AttentionKey = "section:attention";

    /// <summary>One thing the player needs to do: what, where, by when, where clicking it leads, and the trip there.</summary>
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
        Trip? Trip,
        Chore? Chore = null);

    /// <summary>Gets an address as a name, the shorter way when there isn't room for all of it.</summary>
    private static string AddressIn(float room, ResidentialDistrict district, int ward, int plot) =>
        HousingInfo.Address(district, ward, plot) is { } address && Widgets.NameWidth(address) <= room ? address : HousingInfo.ShortAddress(district, ward, plot);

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
            var place = HousingInfo.Address(entry.District, entry.Ward, entry.Plot);
            var left = action.DueAt is { } at && at > now ? AlertMessages.Duration(at - now) : null;
            var color = DeadlineColor(action.DueAt, now);
            var target = NavTarget.For(action);
            var due = action.DueAt ?? now;
            var trip = Trip.For(entry);
            rows.Add(action.Kind switch
            {
                ActionKind.ClaimPlot => new(FontAwesomeIcon.ExclamationCircle, Theme.Danger, "Claim your winning plot", place,
                    left is null ? "Claim deadline passed" : $"Deadline in {left}", Theme.Danger, target, 0, due, trip),
                ActionKind.CollectRefund => new(FontAwesomeIcon.Coins, Theme.Results, "Collect lottery refund", $"{place}, {Gil.Full(entry.Deposit)} back",
                    left is null ? "Refund window closed" : $"Refund expires in {left}", color, target, 2, due, trip),
                ActionKind.CheckResult => new(FontAwesomeIcon.Search, Theme.Accent, "Check your lottery result", place,
                    left is null ? "Results period ended" : $"Results close in {left}", color, target, 1, due, trip),
                _ => new(FontAwesomeIcon.PenSquare, Theme.Accent, "Record your lottery result", place,
                    "The lottery has ended", Theme.Muted, target, 3, due, trip),
            });
        }

        foreach (var status in plugin.Store.Estates.Statuses(now).Where(s => s.NeedsAttention))
        {
            var estate = status.Estate;
            var color = DemolitionColor(status);
            var where = status.Confirmed
                ? $"{estate.Label}, last visit seen {AlertMessages.Ago(now - estate.LastVisitAt)}"
                : $"{estate.Label}, no visit seen yet";
            rows.Add(new(
                FontAwesomeIcon.Home,
                color,
                DemolitionText.Action(status),
                where,
                DemolitionText.Due(status, TimeZoneInfo.Local),
                color,
                NavTarget.Estate(estate.Id),
                status.IsUrgent ? 0 : 1,
                status.EarliestAt ?? DateTimeOffset.MaxValue,
                Trip.For(status)));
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
                    Trip.For(estate),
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
                Widgets.Icon(FontAwesomeIcon.CheckCircle, Theme.Entry);

                // Round 2: one compact line (Renomaly approved overview-round2-concept.png, 2026-12-14).
                ImGui.SameLine();
                using var words = ImRaii.Group();
                const string Nothing = "No results, claims, refunds or visits to do";
                ImGui.TextColored(Theme.Text, "You're all caught up");
                var link = customizePending ? ImGui.GetStyle().ItemSpacing.X + Widgets.SmallButtonWidth("Customize") : 0;
                Widgets.Beside(Widgets.NoteWidth(Nothing) + link, 10 * ImGuiHelpers.GlobalScale);
                Widgets.Note(Nothing);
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
                    Widgets.Divider();
                }

                DrawAttentionRow(rows[i], now);
            }
        }, estimate: Widgets.CardHeightFor(height));
        EndFocus(focused);
    }

    private void DrawAttentionRow(AttentionRow item, DateTimeOffset now)
    {
        const string Done = "Done";
        var style = ImGui.GetStyle();
        var row = RowStart();
        var top = ImGui.GetCursorPosY();
        ImGuiHelpers.ScaledDummy(1f);
        Widgets.IconTile(item.Icon, item.Color);
        ImGui.SameLine();
        var at = ImGui.GetCursorPos();
        var room = ImGui.GetContentRegionAvail().X - ChevronWidth() - style.ItemSpacing.X;

        // Travel, or who has to log in for it, and a chore's Done. The place may take two more lines to keep them beside it.
        var done = item.Chore is null ? 0 : Widgets.ButtonWidth(Done);
        var others = done > 0 && item.Trip is not null ? done + style.ItemSpacing.X : done;
        var words = Math.Max(Widgets.NameWidth(item.Title), ImGui.CalcTextSize(item.When).X);
        var place = ImGui.CalcTextSize(item.Where).X;
        var (beside, brief) = PlaceActions(item.Trip, Math.Max(words, place), others, room);
        if (!beside)
        {
            (beside, brief) = PlaceActions(item.Trip, Math.Max(words, place * 0.45f), others, room);
        }

        var actions = others + (item.Trip is null ? 0 : TripWidth(item.Trip, brief));

        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(at.X + (beside && actions > 0 ? room - actions - style.ItemSpacing.X : room));
        Widgets.Name(item.Title);
        ImGui.TextColored(Theme.Muted, item.Where);
        ImGui.TextColored(item.WhenColor, item.When);
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var height = ImGui.GetItemRectSize().Y;

        string? why = null;
        if (actions > 0)
        {
            ImGui.SetCursorPos(beside
                ? new Vector2(at.X + room - actions, (top + at.Y + height - ImGui.GetFrameHeight()) / 2)
                : new Vector2(at.X, at.Y + height + style.ItemSpacing.Y));
            if (item.Trip is { } trip)
            {
                why = DrawTrip(trip, $"##ov-travel-{item.Target.Focus}-{item.Chore?.Id}", brief, item.Chore is null ? TravelLook.Filled : TravelLook.Plain, item.Target.Tab == MainTab.Lottery ? PlotTip : DoorTip);
                if (item.Chore is not null)
                {
                    ImGui.SameLine();
                }
            }

            if (item.Chore is { } chore && Widgets.Button($"{Done}##ov-{chore.Id}"))
            {
                chore.LastDoneAt = now;
                plugin.Store.Save();
            }

            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), at.Y + height + style.ItemSpacing.Y));
        }

        DrawChevron(row);
        var opens = item.Target.Tab switch
        {
            MainTab.Estates => "Open this home in Your homes",
            _ => "Open this entry in the Lottery tab",
        };
        if (RowClicked(row, why ?? opens))
        {
            Navigate(item.Target);
        }
    }

    /// <summary>
    /// Am I making progress towards my housing goals? (mock-up A, audit 2026-12-20) Each goal shows a state rather than
    /// only a percent: "Ready to buy" with a route to matching plots, or how much is still to go. When goals count the
    /// same characters' gil, one line says so instead of each goal looking as if the gil were its own.
    /// </summary>
    private void DrawGoals()
    {
        var all = HousingGoals.Active(plugin.Store.Data.Budgets);
        var goals = all.Take(3).ToList();
        var shared = goals.Count > 1 && goals.Any(g => HousingGoals.Competing(goals, g, plugin.Store.Characters.All).Count > 0);
        var line = ImGui.GetTextLineHeightWithSpacing();
        var height = goals.Count == 0 ? line * 3.2f : line * (1.6f + (shared ? 1f : 0f) + (goals.Count * 3.4f));
        AutoCard("##dash-goals", Theme.Surface, () =>
        {
            HeadlineTitle("Housing goals", all.Count > goals.Count ? $"{goals.Count} of {all.Count}" : null);
            if (goals.Count == 0)
            {
                Widgets.WrappedText(Theme.Muted, "Set a goal, such as a medium house of your own, and see how close you are.");
                Widgets.SmallButtonLine();
                if (Widgets.SmallButton("Set a housing goal"))
                {
                    Navigate(NavTarget.Open(MainTab.Planner));
                }

                return;
            }

            if (shared)
            {
                var gil = OwnStatus(goals[0]).Available;
                Widgets.WrappedText(Theme.Results, goals.Count == 2 ? $"Both goals draw on the same {Gil.Short(gil)}" : $"These goals draw on the same {Gil.Short(gil)}");
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("They count some of the same characters' gil, so it can only be spent once. Goals linked with \"Leads to\" are counted in order: a later step gets what the earlier ones leave.");
                }

                ImGuiHelpers.ScaledDummy(2f);
            }

            for (var i = 0; i < goals.Count; i++)
            {
                if (i > 0)
                {
                    Rule();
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
        var color = funded ? Theme.Entry : Theme.Plain;
        var scale = ImGuiHelpers.GlobalScale;
        var row = RowStart();

        Widgets.Name(goal.Name);
        if (path.IsSequential && path.NumberOf(goal) is var number and > 1)
        {
            ImGui.SameLine(0, 6 * scale);
            ImGui.TextColored(Theme.Faint, $"step {number}" + (path.Steps[number - 1].Kind == PathStepKind.Relocation ? ", relocation" : string.Empty));
        }

        var linkClicked = false;
        if (status.Funding != Funding.Insufficient)
        {
            // A state, not a percent: ready now, or ready once lottery deposits come back.
            ImGui.SameLine(0, 8 * scale);
            Widgets.Pill(funded ? "Ready to buy" : "Ready if refunded", funded ? Theme.Entry : Theme.Results);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(funded
                    ? "Your spendable gil covers this goal."
                    : "Covered once your lottery deposits come back as refunds, which they won't for an entry that wins.");
            }

            // The link to its plots goes under the words when there's no room for it at the right.
            const string Find = "Find plots";
            var find = Widgets.LinkWidth(Find);
            var beside = goal.IsHouse && Widgets.FreeAfterLastItem() >= find;
            if (beside)
            {
                Widgets.SameLineRight(find);
                linkClicked = Widgets.LinkText($"{Find}##{goal.Id}", "Open the Plots tab filtered to this goal");
            }

            var left = status.Available - status.Needed;
            Widgets.WrappedText(Theme.Muted, $"Needs {Gil.Short(status.Needed)}"
                + (left >= 0 ? $", {Gil.Short(left)} left after buying" : $", {Gil.Short(status.Shortfall)} short until refunds come back"));
            if (goal.IsHouse && !beside)
            {
                linkClicked = Widgets.LinkText($"{Find}##{goal.Id}", "Open the Plots tab filtered to this goal");
            }

            if (linkClicked)
            {
                FindPlotsFor(goal);
            }
        }
        else
        {
            var percent = $"{Math.Min(status.Progress, 1f) * 100:0}%";
            using (plugin.Fonts.Stat.Push())
            {
                Widgets.SameLineRight(ImGui.CalcTextSize(percent).X);
                ImGui.TextColored(color, percent);
            }

            Widgets.ProgressLine(status.Progress, color);
            var (label, labelColor) = FundingLabel(status);
            var amounts = $"{Gil.Short(status.Available)} of {Gil.Short(status.Needed)}";
            var suffix = own.Available > status.Available ? " after earlier steps" : string.Empty;
            if (suffix.Length > 0
                && ImGui.CalcTextSize(amounts + suffix).X + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(label).X > ImGui.GetContentRegionAvail().X)
            {
                suffix = string.Empty; // the Planner still says which steps come first
            }

            ImGui.TextColored(Theme.Muted, amounts + suffix);
            var width = ImGui.CalcTextSize(label).X;
            if (Widgets.FreeAfterLastItem() >= width)
            {
                Widgets.SameLineRight(width);
            }
            else
            {
                // Too narrow for both: the label takes its own line, still right-aligned.
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width));
            }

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

        if (RowClicked(row, funded ? "Open this goal in the Planner" : "Open this goal's finances in the Planner") && !linkClicked)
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
                Widgets.Heading("Best opportunity");
                const string browse = "Browse plots";
                Widgets.SameLineRight(Widgets.SmallButtonWidth(browse));
                if (Widgets.SmallButton($"{browse}##dash-browse"))
                {
                    Navigate(NavTarget.Open(MainTab.Plots));
                }

                var opens = TimeZoneInfo.ConvertTime(state.Cycle.EndsAt, TimeZoneInfo.Local);
                Widgets.Hint(state.Phase == LotteryPhase.Entry
                    ? "Nothing stands out right now. EstateKeeper keeps looking as entries come in."
                    : $"Shows the best plot for you when entries open on {opens:ddd d MMM}.");
                return;
            }

            // Mock-up A: the plot, then which goal it matches, why it stands out, and how fresh and reliable the count is.
            Widgets.Heading("Best opportunity");
            var strength = best.StrongOpportunity ? ("Strong", Theme.Entry) : best.Tone == OpportunityTone.Good ? ("Good", Theme.Entry) : ("Worth a look", Theme.Muted);
            Widgets.SameLineRight(Widgets.PillWidth(strength.Item1));
            Widgets.Pill(strength.Item1, strength.Item2);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(best.StrongOpportunity
                    ? "Fewer entries than similar plots usually get, backed by reliable counts."
                    : "Good projected odds for a plot you can enter.");
            }

            ImGuiHelpers.ScaledDummy(2f);
            var plot = best.Plot;
            var scale = ImGuiHelpers.GlobalScale;
            var row = RowStart();
            ImGuiHelpers.ScaledDummy(1f);
            Widgets.DistrictTile(plot.District);
            ImGui.SameLine();
            ImGui.BeginGroup();
            Widgets.Name(HousingInfo.Address(plot.District, plot.Ward, plot.Plot));
            var world = plugin.Configuration.WatchedWorlds.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1 ? $", {plot.World}" : string.Empty;
            var entries = plot.IsLottery && best.Outlook?.Count.Reported is { } n ? $", {n.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(n == 1 ? "entry" : "entries")}" : string.Empty;
            ImGui.TextColored(Theme.Muted, $"{plot.Size}, {Gil.Short(plot.Price)}{entries}{world}");
            ImGui.EndGroup();
            DrawChevron(row);
            var rowClicked = RowClicked(row, "Open this plot's details in the Plots tab");

            ImGuiHelpers.ScaledDummy(2f);
            void Reason(Vector4 mark, string label, string text, Vector4 colour)
            {
                Widgets.Dot(mark);
                ImGui.SameLine(0, 6 * scale);
                ImGui.TextColored(Theme.Muted, label);
                ImGui.SameLine(0, 4 * scale);
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(colour, text);
                ImGui.PopTextWrapPos();
            }

            var matches = best.Goals.Count > 0 ? string.Join(", ", best.Goals)
                : best.Relocation is { } move ? $"Moving {move.Estate.Label}"
                : "Plots you can enter";
            Reason(best.Goals.Count > 0 || best.Relocation is not null ? Theme.Good : Theme.Faint, "Matches", matches, Theme.Text);
            Reason(best.Tone == OpportunityTone.Good ? Theme.Good : Theme.Faint, "Why", best.Reason, Theme.Text);
            if (best.Outlook is { } outlook)
            {
                var age = outlook.CountAge is { } a ? $"counted {ShortAge(a)}" : "no count yet";
                var trust = outlook.Confidence.Level switch
                {
                    ConfidenceLevel.High => ("high confidence", Theme.Good),
                    ConfidenceLevel.Moderate => ("moderate confidence", Theme.Accent),
                    _ => ("rough estimate", Theme.Caution),
                };
                Reason(trust.Item2, "Data", $"{age}, {trust.Item1}", Theme.Text);
                if (ImGui.IsItemHovered() && outlook.Confidence.Reasons.Count > 0)
                {
                    Widgets.Tooltip(string.Join('\n', outlook.Confidence.Reasons));
                }
            }

            // Actions: watch it (when not watched yet) and open it.
            ImGuiHelpers.ScaledDummy(2f);
            var watched = plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot)) is not null;
            const string View = "View plot";
            const string Watch = "Watch";
            var style = ImGui.GetStyle();
            var buttons = Widgets.ButtonWidth(View) + (watched ? 0 : Widgets.ButtonWidth(Watch) + style.ItemSpacing.X);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - buttons));
            if (!watched)
            {
                if (Widgets.Button($"{Watch}##dash-best-watch"))
                {
                    plugin.Store.Watchlist.AddAddress(plot.World, plot.District, plot.Ward, plot.Plot, plot.Size, now);
                    plugin.Store.Save();
                }

                ImGui.SameLine();
            }

            if (Widgets.PrimaryButton($"{View}##dash-best-view") || rowClicked)
            {
                Navigate(NavTarget.Plot(plot.World, plot.District, plot.Ward, plot.Plot));
            }
        }, estimate: Widgets.CardHeightFor(line * (best is null ? 2.6f : 8.4f)));
    }

    /// <summary>A headline section's title, with an optional quiet note on the right such as "2 actions".</summary>
    private void HeadlineTitle(string title, string? note)
    {
        Widgets.Heading(title);
        var customize = customizePending;
        customizePending = false;
        var link = customize ? Widgets.SmallButtonWidth("Customize") : 0f;
        if (note is not null)
        {
            Widgets.SameLineRight(ImGui.CalcTextSize(note).X + link + (customize ? ImGui.GetStyle().ItemSpacing.X : 0));
            ImGui.TextColored(Theme.Muted, note);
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
