using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// Planner › goal › Strategy: the lottery strategy planner (Renomaly approved lottery-strategy-concept.png, 2026-12-18).
/// Who's entering (the player's characters and, for an FC, other members as a number), three strategies side by side
/// (all on one plot, one each spread out, best mix) plus the player's own mix, the plan as a table with steppers,
/// the double-win fee warning, small-now-large-later when the goal leads to another, and an odds calculator with a
/// plot picker. Between entry periods the plan is a preview from past lotteries.
/// </summary>
internal sealed partial class MainWindow
{
    private const int MaxMembers = 30;
    private const int PlanRows = 8;

    private readonly Dictionary<Guid, int> strategyMembers = [];
    private readonly Dictionary<Guid, StrategyKind> strategyPick = [];
    private readonly Dictionary<Guid, Dictionary<string, int>> strategyCustom = [];
    private int strategyCountMode; // 0 = expected at close, 1 = entries now
    private int calcOthers = 14;
    private int calcYours = 4;
    private string? calcPlotKey;
    private int calcPlotOthers = -1;

    /// <summary>Opens the Planner's strategy section with a plot picked in the odds calculator (from Simulate entries).</summary>
    internal bool OpenStrategyFor(LivePlot plot, int entries)
    {
        var goals = plugin.Store.Data.Budgets;
        var goal = HousingGoals.Active(goals).FirstOrDefault(g => HousingGoals.Wants(g, plot))
            ?? HousingGoals.PrimaryOf(goals)
            ?? HousingGoals.Active(goals).FirstOrDefault(g => g.IsHouse);
        if (goal is null)
        {
            return false;
        }

        Navigate(Core.Dashboard.NavTarget.Goal(goal.Id, Core.Dashboard.GoalSection.Strategy));
        BringToFront();
        calcPlotKey = StrategyKey(plot);
        calcPlotOthers = -1;
        calcYours = Math.Clamp(entries, 1, 30);
        return true;
    }

    private static string StrategyKey(LivePlot p) => $"{p.World}|{(int)p.District}|{p.Ward}|{p.Plot}";

    private static string ShortPlot(LivePlot p) => HousingInfo.ShortAddress(p.District, p.Ward, p.Plot);

    private static string KindName(StrategyKind kind) => kind switch
    {
        StrategyKind.OnePlot => "All on one plot",
        StrategyKind.Spread => "One each, spread out",
        StrategyKind.BestMix => "Best mix",
        _ => "Your mix",
    };

    private void DrawEntryPlanner(DateTimeOffset now, LotteryState state, Budget goal)
    {
        if (!goal.IsHouse)
        {
            Widgets.Hint("Apartments aren't sold by lottery: buy one from any apartment building's entrance.");
            ImGuiHelpers.ScaledDummy(6f);
            DrawOddsCalculator(now, state, null, goal);
            return;
        }

        var entryPeriod = state.Phase == LotteryPhase.Entry;
        var fc = goal.Buyer == BuyerType.FreeCompany;
        Widgets.WrappedText(Theme.Faint, $"Looking for: {goal.Size?.ToString() ?? "Any size"}, {HousingGoals.Describe(goal)}, up to {Gil.Short(goal.GoalGil)}");
        if (entryPeriod)
        {
            ImGui.TextColored(Theme.Faint, "Entries close in");
            ImGui.SameLine();
            ImGui.TextColored(Theme.Entry, AlertMessages.Duration(state.Remaining));
        }
        else
        {
            Widgets.WrappedText(Theme.Muted, $"Entries open {Theme.LocalDate(state.PhaseEndsAt)}. Until then the plan is a preview from past lotteries.");
        }

        var projection = plugin.Store.Projection(now);
        if (projection is null)
        {
            Widgets.Hint(PredictionsLoadingText);
            return;
        }

        // Who's entering.
        Widgets.Eyebrow("Who's entering");
        var entrants = DrawEntrants(now, goal, fc);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Most to deposit");
        ImGui.SameLine();
        Widgets.GilInput("gil##plan-limit", ref planLimit, 150 * ImGuiHelpers.GlobalScale);
        ImGui.SameLine();
        var onHand = BudgetMath.Status(goal, plugin.Store.Characters.All, plugin.Store.Data.Gil, [], []).OnHand;
        if (onHand > 0 && Widgets.SmallButton("Gil on hand"))
        {
            planLimit = onHand;
        }

        if (planLimit == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "No limit");
        }
        else
        {
            ImGui.SameLine();
            if (Widgets.SmallButton("No limit##plan-no-limit"))
            {
                planLimit = 0;
            }
        }

        var (candidates, skipped) = StrategyCandidates(now, state, goal, projection, entryPeriod);
        if (entrants.Count > 0)
        {
            var price = candidates.Count > 0 ? candidates.Min(c => c.Plot.Price) : goal.GoalGil;
            Widgets.WrappedText(Theme.Muted, $"{entrants.Count} {(entrants.Count == 1 ? "entry" : "entries")}. Each locks a deposit of the plot's price{(price > 0 ? $" (from {Gil.Short(price)})" : string.Empty)}, refunded in full if it loses.{(planLimit > 0 ? " The deposit limit may leave some unplaced." : string.Empty)}");
        }

        if (entrants.Count == 0)
        {
            Widgets.Hint(fc ? "Tick a character or add the other FC members who'll enter." : "Tick at least one character.");
        }
        else if (candidates.Count == 0)
        {
            Widgets.Hint(skipped.Count > 0
                ? "Every plot that matches this goal is missing one of your must-haves."
                : entryPeriod
                    ? "No lottery plots on your characters' worlds match this goal right now."
                    : "No plots that match this goal have enough lottery history for a preview yet.");
        }
        else
        {
            DrawStrategies(goal, entrants, candidates, fc, entryPeriod);
            foreach (var (plot, must) in skipped)
            {
                Widgets.WrappedText(Theme.Faint, $"Skipped {ShortPlot(plot)}: no {string.Join(", ", must.Missing.Select(c => c.Name.ToLowerInvariant()))}");
            }

            DrawSteppingStone(now, state, goal, entrants, candidates, projection, entryPeriod, fc);
        }

        ImGuiHelpers.ScaledDummy(8f);
        DrawOddsCalculator(now, state, projection, goal);
    }

    /// <summary>Character chips and, for an FC goal, the other members stepper. Returns everyone entering.</summary>
    private List<StrategyEntrant> DrawEntrants(DateTimeOffset now, Budget goal, bool fc)
    {
        var entered = plugin.Store.Entries.InCycle(now).Select(e => e.CharacterId).ToHashSet();
        var ownedKind = fc ? EstateKind.FreeCompanyHouse : EstateKind.PersonalHouse;
        var owners = plugin.Store.Estates.All.Where(e => e.Kind == ownedKind && e.Id != goal.ReplacesEstateId).Select(e => e.OwnerCharacterId).ToHashSet();
        var entrants = new List<StrategyEntrant>();
        var first = true;
        var gap = 16 * ImGuiHelpers.GlobalScale;
        foreach (var character in BudgetMath.CharactersIn(goal, plugin.Store.Characters.All))
        {
            // As many beside each other as fit.
            var known = entered.Contains(character.ContentId);
            var words = known ? $"{character.Name} (entered)" : character.Name;
            if (!first)
            {
                Widgets.Beside(ImGui.CalcTextSize(words).X + (known ? 0 : ImGui.GetFrameHeight()), gap);
            }

            first = false;
            if (known)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Faint, words);
                continue;
            }

            // Characters who already own a house start unticked: entering would mean relocating.
            var include = planIncluded.TryGetValue(character.ContentId, out var chosen) ? chosen : !owners.Contains(character.ContentId);
            if (Widgets.Checkbox($"{character.Name}##plan-{character.ContentId}", ref include))
            {
                planIncluded[character.ContentId] = include;
            }

            if (owners.Contains(character.ContentId) && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(fc
                    ? "Their Free Company already owns a house, so winning would mean relocating it."
                    : "Already owns a personal house, so winning would mean relocating it.");
            }

            if (include)
            {
                entrants.Add(new StrategyEntrant(character.Name, character.HomeWorldName, character));
            }
        }

        if (fc)
        {
            const string Others = "Other FC members entering";
            if (!first)
            {
                Widgets.Beside(ImGui.CalcTextSize(Others).X + (ImGui.GetFrameHeight() * 2) + (22 * ImGuiHelpers.GlobalScale) + (ImGui.GetStyle().ItemSpacing.X * 3), gap);
            }

            var members = strategyMembers.GetValueOrDefault(goal.Id);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, Others);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Members EstateKeeper can't see who will also enter for the company. Each needs to have been in the FC for 30 days and to have permission to buy land.");
            }

            ImGui.SameLine();
            if (Widgets.Stepper($"members-{goal.Id}", ref members, 0, MaxMembers, inForm: true))
            {
                strategyMembers[goal.Id] = members;
            }

            // An FC is on one world: other members enter there.
            var world = goal.World.Length > 0 ? goal.World
                : entrants.FirstOrDefault()?.World
                ?? BudgetMath.CharactersIn(goal, plugin.Store.Characters.All).FirstOrDefault()?.HomeWorldName
                ?? string.Empty;
            for (var i = 1; i <= members && world.Length > 0; i++)
            {
                entrants.Add(new StrategyEntrant($"FC member {i}", world));
            }
        }

        return entrants;
    }

    /// <summary>The plots this goal could enter, with the other entries assumed there, and plots skipped for must-haves.</summary>
    private (List<StrategyPlot> Plots, List<(LivePlot Plot, MustHaveStatus Must)> Skipped) StrategyCandidates(
        DateTimeOffset now, LotteryState state, Budget goal, EntryProjection projection, bool entryPeriod)
    {
        IEnumerable<LivePlot> live = plugin.Store.Data.LiveWorlds.SelectMany(w => w.Plots).Where(p => p.IsLottery);
        if (entryPeriod)
        {
            live = live.Where(p => p.Entries is not null && HousingGoals.Wants(goal, p))
                .Where(p => plugin.Store.Status(p, now) is { Status: PlotAvailabilityStatus.TakingEntries, CountIsCurrent: true });
        }
        else
        {
            // Preview: every plot this goal wants, whatever its phase; all of them relist when entries reopen.
            var filter = HousingGoals.FilterFor(goal);
            filter.EnterableOnly = false;
            live = live.Where(p => filter.Matches(p) && (goal.World.Length == 0 || string.Equals(goal.World, p.World, StringComparison.OrdinalIgnoreCase)));
        }

        var eligible = live.ToList();
        var skipped = eligible
            .Where(p => RuledOut(p.World, p.District, p.Ward, p.Plot))
            .Select(p => (Plot: p, Must: MustHavesOf(p.World, p.District, p.Ward, p.Plot)))
            .ToList();
        var plots = new List<StrategyPlot>();
        foreach (var p in eligible.Where(p => !skipped.Any(x => ReferenceEquals(x.Plot, p))))
        {
            if (OthersFor(p, now, state, projection, entryPeriod) is not { } others)
            {
                continue;
            }

            var want = plugin.Store.Watchlist.Find(p.World, ToPlacard(p))?.Want ?? Core.Watchlist.PlotWant.Normal;
            plots.Add(new StrategyPlot(p, others, Core.Watchlist.WatchedPlot.WeightOf(want)));
        }

        return (plots, skipped);
    }

    /// <summary>Other players' entries to assume on a plot: now, or expected at the close; between periods, from history.</summary>
    private double? OthersFor(LivePlot p, DateTimeOffset now, LotteryState state, EntryProjection projection, bool entryPeriod)
    {
        if (!entryPeriod)
        {
            return projection.ProjectUnknown(PlotTraits.Of(p), now)?.Likely;
        }

        var count = p.Entries ?? 0;
        return strategyCountMode == 1 ? count : projection.ProjectLive(p, count, state.Cycle, now)?.Likely ?? Math.Max(1, count);
    }

    private void DrawStrategies(Budget goal, List<StrategyEntrant> entrants, List<StrategyPlot> plots, bool fc, bool entryPeriod)
    {
        long? budget = planLimit > 0 ? planLimit : null;
        var outcomes = new List<StrategyOutcome>
        {
            LotteryStrategy.OnePlot(entrants, plots, budget, fc),
            LotteryStrategy.Spread(entrants, plots, budget, fc),
            LotteryStrategy.BestMix(entrants, plots, budget, fc),
        };

        // The player's own numbers, kept by plot so they survive count updates.
        var custom = strategyCustom.GetValueOrDefault(goal.Id);
        if (custom is { Count: > 0 })
        {
            var counts = plots.ToDictionary(p => p, p => custom.GetValueOrDefault(StrategyKey(p.Plot)));
            outcomes.Add(LotteryStrategy.Custom(entrants, plots, counts, fc));
        }

        if (outcomes.All(o => o.Assignments.Count == 0))
        {
            Widgets.Hint("Nothing fits: try a higher deposit limit, or widen the goal's districts or price. Characters can only enter on their home world.");
            return;
        }

        var best = outcomes.Where(o => o.Assignments.Count > 0).MaxBy(o => o.Win)!;
        var pickKind = strategyPick.TryGetValue(goal.Id, out var picked) && outcomes.Any(o => o.Kind == picked) ? picked : best.Kind;
        var selected = outcomes.First(o => o.Kind == pickKind);

        Widgets.Eyebrow(entryPeriod ? "Compare" : "Compare (preview from past lotteries)");
        DrawStrategyCards(goal, outcomes, best, selected, entryPeriod);
        if (LotteryStrategy.EitherIsFine(outcomes))
        {
            var one = outcomes.First(o => o.Kind == StrategyKind.OnePlot);
            var points = (best.Win - one.Win) * 100;
            Widgets.WrappedText(Theme.Muted, $"{KindName(best.Kind)} is only {points.ToString("0.0", CultureInfo.InvariantCulture)} points ahead of one plot, and one plot can never win twice. Either is a good pick.");
        }

        Widgets.Eyebrow($"The plan you're using: {KindName(selected.Kind).ToLowerInvariant()}");
        DrawPlanTable(goal, entrants, plots, selected, entryPeriod);

        if (selected.TwoOrMore > 1e-9)
        {
            ImGuiHelpers.ScaledDummy(4f);
            var text = fc
                ? $"If two of these entries win, the FC keeps one plot and the other winner pays a 50% fee on their deposit (up to {Gil.Short(selected.FeeAtRisk)}). Chance: {LotteryStrategy.Percent(selected.TwoOrMore)}."
                : $"If two characters on one account win private plots on one world, only one can be kept and the other winner pays a 50% fee on their deposit (up to {Gil.Short(selected.FeeAtRisk)}). Chance: {LotteryStrategy.Percent(selected.TwoOrMore)}.";
            DrawWarning(text);
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.WrappedText(Theme.Faint, "Favourite watched plots count double and backups half when choosing plots. Nothing is entered for you: enter in game as usual and EstateKeeper records it.");
    }

    private void DrawStrategyCards(Budget goal, List<StrategyOutcome> outcomes, StrategyOutcome best, StrategyOutcome selected, bool entryPeriod)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var count = outcomes.Count;
        var width = ImGui.GetContentRegionAvail().X;
        // As many columns as fit the widest card's content (title + pill, the big number, the plot line).
        float needed = 0;
        foreach (var o in outcomes)
        {
            float stat;
            using (plugin.Fonts.Stat.Push())
            {
                stat = ImGui.CalcTextSize("~" + LotteryStrategy.Percent(o.Win)).X;
            }

            needed = Math.Max(needed, Math.Max(ImGui.CalcTextSize(KindName(o.Kind)).X + spacing + Widgets.PillWidth("Best chance"), Math.Max(stat, ImGui.CalcTextSize(Describe(o)).X)));
        }

        needed += (Widgets.CardPadding.X * 2) + (8 * scale);
        var columns = Math.Clamp((int)((width + spacing) / (needed + spacing)), 1, count);
        var cardWidth = (width - (spacing * (columns - 1))) / columns;
        var line = ImGui.GetTextLineHeightWithSpacing();
        float statHeight;
        using (plugin.Fonts.Stat.Push())
        {
            statHeight = ImGui.GetTextLineHeightWithSpacing();
        }

        var height = Widgets.CardHeightFor(statHeight + (line * 5) + (12 * scale) + ImGui.GetFrameHeightWithSpacing());
        for (var i = 0; i < count; i++)
        {
            var outcome = outcomes[i];
            if (i % columns != 0)
            {
                ImGui.SameLine();
            }

            var isSelected = outcome.Kind == selected.Kind;
            Widgets.Card($"##strategy-{goal.Id}-{outcome.Kind}", height, () =>
            {
                ImGui.TextColored(Theme.Muted, KindName(outcome.Kind));
                if (outcome.Assignments.Count > 0 && outcome.Win >= best.Win - 1e-9)
                {
                    ImGui.SameLine();
                    Widgets.Pill("Best chance", Theme.Entry);
                }

                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, (entryPeriod ? string.Empty : "~") + LotteryStrategy.Percent(outcome.Win));
                }

                ImGui.TextColored(Theme.Faint, Describe(outcome));
                Widgets.ProgressLine((float)outcome.Win, Theme.Plain);
                ImGui.TextColored(Theme.Text, "All lose");
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, LotteryStrategy.Percent(outcome.LoseAll));
                ImGui.TextColored(Theme.Text, "Two or more win");
                ImGui.SameLine();
                if (outcome.TwoOrMore <= 1e-9)
                {
                    ImGui.TextColored(Theme.Entry, "never");
                }
                else
                {
                    ImGui.TextColored(Theme.Results, LotteryStrategy.Percent(outcome.TwoOrMore));
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(outcome.TwoOrMore <= 1e-9
                        ? "No two of these entries can both win something only one of them could keep."
                        : $"Only one win can be kept; the other winner pays a 50% fee (up to {Gil.Short(outcome.FeeAtRisk)}).");
                }

                ImGui.TextColored(Theme.Faint, $"Deposits {Gil.Short(outcome.Deposits)}");
                if (isSelected)
                {
                    Widgets.PrimaryButton($"Using this##use-{outcome.Kind}");
                }
                else if (outcome.Assignments.Count > 0 && Widgets.Button($"Use this##use-{outcome.Kind}"))
                {
                    strategyPick[goal.Id] = outcome.Kind;
                }
            }, Theme.Surface2, scroll: false, width: cardWidth);

            if (isSelected)
            {
                var min = ImGui.GetItemRectMin();
                var max = ImGui.GetItemRectMax();
                var draw = ImGui.GetWindowDrawList();
                draw.AddRect(min, max, ImGui.GetColorU32(Theme.Accent), ImGui.GetStyle().ChildRounding, ImDrawFlags.None, 2 * scale);
            }
        }
    }

    private static string Describe(StrategyOutcome outcome)
    {
        var plots = outcome.Plots;
        var entries = outcome.Assignments.Count;
        if (entries == 0)
        {
            return "Nothing fits the deposit limit";
        }

        if (plots.Count == 1)
        {
            return $"{ShortPlot(plots[0].Plot)}, {(entries == 1 ? "1 entry" : $"all {entries} entries")}";
        }

        var counts = plots.Select(outcome.EntriesOn).ToList();
        var each = counts.Distinct().Count() == 1
            ? $"{counts[0]} {(counts[0] == 1 ? "entry" : "entries")} each"
            : string.Join("+", counts) + " entries";
        return $"{plots.Count} plots, {each}";
    }

    private void DrawPlanTable(Budget goal, List<StrategyEntrant> entrants, List<StrategyPlot> plots, StrategyOutcome selected, bool entryPeriod)
    {
        // The plan's plots and the next best ones, in a fixed order (quietest for you first), so a row never moves
        // under the cursor when + or − changes the plan.
        var used = selected.Plots.ToList();
        var rest = plots.Where(p => !used.Contains(p) && entrants.Any(e => string.Equals(e.World, p.Plot.World, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Others / Math.Max(0.01, p.Weight))
            .ThenBy(p => p.Plot.Price)
            .Take(Math.Max(2, PlanRows - used.Count));
        var rows = used.Concat(rest)
            .OrderBy(p => p.Others / Math.Max(0.01, p.Weight))
            .ThenBy(p => p.Plot.Price)
            .ThenBy(p => StrategyKey(p.Plot), StringComparer.Ordinal)
            .ToList();

        // Without room for every column, a plot's entries stand under its address and who enters moves to its tooltip.
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var plotWidth = rows.Max(r => ImGui.CalcTextSize(ShortPlot(r.Plot)).X + ImGui.CalcTextSize(Gil.Short(r.Plot.Price)).X + gap + (r.Weight > 1 ? ImGui.CalcTextSize("★").X + gap : 0));
        var yoursWidth = Widgets.StepperWidth(10) + (10 * ImGuiHelpers.GlobalScale);
        var others = ((90 + 70 + 60 + 130) * ImGuiHelpers.GlobalScale) + yoursWidth + (12 * ImGui.GetStyle().CellPadding.X);
        var narrow = ImGui.GetContentRegionAvail().X < plotWidth + others;
        var nowMode = entryPeriod && strategyCountMode == 1;
        using (var table = ImRaii.Table($"##plan-{goal.Id}", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.Hideable))
        {
            if (table)
            {
                var scale = ImGuiHelpers.GlobalScale;
                ImGui.TableSetupColumn("Plot", narrow ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed, narrow ? 1 : plotWidth + (12 * scale));
                ImGui.TableSetupColumn(entryPeriod ? "Entries now" : "Now", ImGuiTableColumnFlags.WidthFixed, 90 * scale);
                ImGui.TableSetupColumn(entryPeriod ? "At close" : "Expected", ImGuiTableColumnFlags.WidthFixed, 70 * scale);
                ImGui.TableSetupColumn("Yours", ImGuiTableColumnFlags.WidthFixed, yoursWidth);
                ImGui.TableSetupColumn("Who enters", ImGuiTableColumnFlags.WidthStretch, 1);
                ImGui.TableSetupColumn("Chance", ImGuiTableColumnFlags.WidthFixed, 60 * scale);

                ImGui.TableSetColumnEnabled(1, !narrow);
                ImGui.TableSetColumnEnabled(2, !narrow);
                ImGui.TableSetColumnEnabled(4, !narrow);
                Widgets.TableHeadings();

                foreach (var row in rows)
                {
                    var mine = selected.EntriesOn(row);
                    var dim = mine == 0;
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.BeginGroup();
                    if (!narrow)
                    {
                        ImGui.AlignTextToFramePadding();
                    }

                    ImGui.TextColored(dim ? Theme.Muted : Theme.Text, ShortPlot(row.Plot));
                    if (row.Weight > 1)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Theme.Accent, "★");
                    }

                    var price = Gil.Short(row.Plot.Price);
                    if (narrow)
                    {
                        var count = row.Plot.Entries ?? 0;
                        var counted = entryPeriod ? $", {count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? "entry" : "entries")}" : string.Empty;
                        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y);
                        Widgets.Note(nowMode ? price + counted : $"{price}{counted}, ~{Math.Round(row.Others).ToString(CultureInfo.InvariantCulture)} at close", Theme.Faint);
                    }
                    else
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Theme.Faint, price);
                    }

                    ImGui.EndGroup();
                    var tall = ImGui.GetItemRectSize().Y;
                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(narrow && !dim ? $"{row.Plot.World}, {selected.WhoEnters(row)}" : row.Plot.World);
                    }

                    // The number and the chance stand in the middle of the two lines.
                    void Middle()
                    {
                        if (narrow)
                        {
                            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((tall - ImGui.GetFrameHeight()) / 2));
                        }
                    }

                    ImGui.TableNextColumn();
                    if (entryPeriod)
                    {
                        // The count only; its scan age is in the hover, so it can't run into the next column.
                        ImGui.TextColored(dim ? Theme.Faint : Theme.Text, (row.Plot.Entries ?? 0).ToString(CultureInfo.InvariantCulture));
                        if (CountAge(row.Plot) is { } age && ImGui.IsItemHovered())
                        {
                            Widgets.Tooltip(age);
                        }
                    }
                    else
                    {
                        ImGui.TextColored(Theme.Faint, "—");
                    }

                    ImGui.TableNextColumn();
                    // In Entries now mode the plan doesn't use an estimate, so none is shown.
                    ImGui.TextColored(dim ? Theme.Faint : Theme.Muted, nowMode ? "—" : "~" + Math.Round(row.Others).ToString(CultureInfo.InvariantCulture));

                    ImGui.TableNextColumn();
                    Middle();
                    var value = mine;
                    var room = LotteryStrategy.Room(entrants, selected, row);
                    if (Widgets.Stepper($"yours-{goal.Id}-{StrategyKey(row.Plot)}", ref value, 0, mine + room, inForm: true))
                    {
                        // Any change turns the plan into the player's own mix, starting from what was shown.
                        var counts = plots.ToDictionary(p => StrategyKey(p.Plot), selected.EntriesOn);
                        counts[StrategyKey(row.Plot)] = value;
                        strategyCustom[goal.Id] = counts.Where(c => c.Value > 0).ToDictionary(c => c.Key, c => c.Value);
                        strategyPick[goal.Id] = StrategyKind.Custom;
                    }

                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextColored(dim ? Theme.Faint : Theme.Text, dim ? "—" : selected.WhoEnters(row));

                    ImGui.TableNextColumn();
                    Middle();
                    ImGui.AlignTextToFramePadding();
                    if (dim)
                    {
                        ImGui.TextColored(Theme.Faint, "—");
                    }
                    else
                    {
                        Widgets.Name(LotteryStrategy.Percent(selected.ChanceOn(row)));
                    }
                }
            }
        }

        var left = entrants.Count - selected.Assignments.Count;
        if (left > 0)
        {
            ImGui.TextColored(Theme.Faint, $"{left} {(left == 1 ? "entry isn't" : "entries aren't")} placed{(planLimit > 0 && selected.Kind != StrategyKind.Custom ? " within the deposit limit" : string.Empty)}.");
        }

        Widgets.WrappedText(Theme.Muted, "Change any Yours number and the plan becomes Your mix, shown as its own card above so you can compare it.");
        if (strategyCustom.ContainsKey(goal.Id))
        {
            if (Widgets.LinkText("Clear your mix"))
            {
                strategyCustom.Remove(goal.Id);
                strategyPick.Remove(goal.Id);
            }
        }

        if (entryPeriod)
        {
            DrawCountModeSwitch("plan");
        }
    }

    private void DrawCountModeSwitch(string id, string extra = "")
    {
        var segments = new List<Widgets.Segment>
        {
            new("Expected at close", null, "Other players' entries expected when entries close, from how counts grew in past lotteries."),
            new("Entries now", null, "Only the entries placed so far: assumes no more entries before the lottery closes."),
        };
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Other players' entries:");
        Widgets.Beside(Widgets.SegmentSwitchWidth(segments));
        Widgets.SegmentSwitch($"count-mode-{id}", segments, ref strategyCountMode);
        Widgets.WrappedText(Theme.Faint, (strategyCountMode == 1
            ? "Using only the entries placed so far: assumes no more entries before the lottery closes."
            : "Using the entries expected when the lottery closes, from how counts grew in past lotteries.") + extra);
    }

    private static void DrawWarning(string text)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        ImGui.Indent(10 * scale);
        Widgets.WrappedText(Theme.Text, text);
        ImGui.Unindent(10 * scale);
        var end = new Vector2(start.X + (3 * scale), ImGui.GetItemRectMax().Y);
        draw.AddRectFilled(start, end, ImGui.GetColorU32(Theme.Results));
    }

    /// <summary>When this goal leads to another house goal: this goal first against going straight for the next one.</summary>
    private void DrawSteppingStone(DateTimeOffset now, LotteryState state, Budget goal, List<StrategyEntrant> entrants, List<StrategyPlot> plots, EntryProjection projection, bool entryPeriod, bool fc)
    {
        var next = plugin.Store.Data.Budgets.FirstOrDefault(g => g.Id == goal.NextGoalId && g.IsHouse && g.Id != goal.Id);
        if (next is null || entrants.Count == 0)
        {
            return;
        }

        var nextPlots = StrategyCandidates(now, state, next, projection, entryPeriod).Plots;
        long? budget = planLimit > 0 ? planLimit : null;
        var first = LotteryStrategy.BestMix(entrants, plots, budget, fc);
        var straight = LotteryStrategy.BestMix(entrants, nextPlots, budget, next.Buyer == BuyerType.FreeCompany);
        if (first.Assignments.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow($"{goal.Name} now, {next.Name} later");
        using (var table = ImRaii.Table($"##stone-{goal.Id}", 4, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX))
        {
            if (table)
            {
                ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthStretch, 2f);
                ImGui.TableSetupColumn("Best plan", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Deposits", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableSetupColumn("Move up later", ImGuiTableColumnFlags.WidthStretch, 1.6f);
                Widgets.TableHeadings();

                var better = straight.Assignments.Count == 0 || first.Win >= straight.Win ? first : straight;
                var refund = (long)Math.Round(AveragePrice(first) * RelocationMath.RefundShare);
                var nextPrice = nextPlots.Count > 0 ? (long)nextPlots.Select(p => p.Plot.Price).OrderBy(p => p).ElementAt(nextPlots.Count / 2) : next.GoalGil;

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                Widgets.Name($"{goal.Name} first");
                if (better == first)
                {
                    ImGui.SameLine();
                    Widgets.Pill("Better odds", Theme.Entry);
                }

                ImGui.TableNextColumn();
                Widgets.Name(LotteryStrategy.Percent(first.Win));
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Muted, DepositText(first));
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Muted, nextPrice > 0 ? $"~{Gil.Short(Math.Max(0, nextPrice - refund))} after the 15% refund" : "—");

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                Widgets.Name($"{next.Name} now");
                if (better == straight && straight != first)
                {
                    ImGui.SameLine();
                    Widgets.Pill("Better odds", Theme.Entry);
                }

                ImGui.TableNextColumn();
                Widgets.Name(straight.Assignments.Count == 0 ? "—" : LotteryStrategy.Percent(straight.Win));
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Muted, straight.Assignments.Count == 0 ? "No plots now" : DepositText(straight));
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Faint, "—");
            }
        }

        if (straight.Assignments.Count > 0 && straight.Win > 0 && first.Win > straight.Win)
        {
            var ratio = first.Win / straight.Win;
            Widgets.WrappedText(Theme.Muted, $"{goal.Name} now is {ratio.ToString("0.0", CultureInfo.InvariantCulture)} times as likely, and a later win on a {next.Name.ToLowerInvariant()} plot relocates the house. Furnishings over {RelocationMath.IndoorCarried} indoor / {RelocationMath.OutdoorCarried} outdoor would need storing first.");
        }
    }

    private static double AveragePrice(StrategyOutcome outcome) =>
        outcome.Assignments.Count == 0 ? 0 : outcome.Assignments.Average(a => (double)a.Plot.Plot.Price);

    private static string DepositText(StrategyOutcome outcome)
    {
        var prices = outcome.Assignments.Select(a => a.Plot.Plot.Price).Distinct().ToList();
        return prices.Count == 1 ? $"{outcome.Assignments.Count} × {Gil.Short(prices[0])}" : Gil.Short(outcome.Deposits);
    }

    /// <summary>The odds calculator (Renomaly's spec): sliders for other players' entries and yours, plus a plot picker that fills them in.</summary>
    private void DrawOddsCalculator(DateTimeOffset now, LotteryState state, EntryProjection? projection, Budget goal)
    {
        Widgets.Eyebrow("Odds calculator");
        var entryPeriod = state.Phase == LotteryPhase.Entry;

        // Plot picker: watched plots first, then the rest on your worlds, quietest first.
        var all = plugin.Store.Data.LiveWorlds.SelectMany(w => w.Plots)
            .Where(p => p.IsLottery && (!entryPeriod || (p.Entries is not null && plugin.Store.Status(p, now) is { Status: PlotAvailabilityStatus.TakingEntries, CountIsCurrent: true })))
            .ToList();
        var picked = calcPlotKey is null ? null : all.FirstOrDefault(p => StrategyKey(p) == calcPlotKey);
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Plot");
        ImGui.SameLine(110 * scale);
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, 420 * scale));
        using (var combo = Widgets.Combo("##calc-plot", picked is null ? "Any plot: set the numbers yourself" : PlotChoice(picked)))
        {
            if (combo)
            {
                if (ImGui.Selectable("Any plot: set the numbers yourself", picked is null))
                {
                    calcPlotKey = null;
                }

                var watched = all.Where(p => plugin.Store.Watchlist.Find(p.World, ToPlacard(p)) is not null).ToList();
                foreach (var (heading, list) in new[]
                {
                    ("Watched", watched),
                    ("Other plots", all.Except(watched).OrderBy(p => p.Entries ?? int.MaxValue).ThenBy(p => p.Price).ToList()),
                })
                {
                    if (list.Count == 0)
                    {
                        continue;
                    }

                    Widgets.GroupName(heading);
                    foreach (var p in list.Take(80))
                    {
                        if (ImGui.Selectable($"{PlotChoice(p)}##calc-{StrategyKey(p)}", picked == p))
                        {
                            calcPlotKey = StrategyKey(p);
                            calcPlotOthers = -1;
                        }
                    }
                }
            }
        }

        if (picked is not null)
        {
            ImGui.SameLine();
            if (Widgets.IconButton("##calc-clear", FontAwesomeIcon.Times))
            {
                calcPlotKey = null;
                picked = null;
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Stop using this plot's numbers.");
            }
        }

        // A picked plot fills in other players' entries (again whenever its count or the count mode changes).
        if (picked is not null && projection is not null && OthersFor(picked, now, state, projection, entryPeriod) is { } fill)
        {
            var filled = (int)Math.Round(fill);
            if (filled != calcPlotOthers)
            {
                calcPlotOthers = filled;
                calcOthers = Math.Clamp(filled, 0, 300);
            }
        }

        CalcSlider("Other players' entries", "##calc-others", ref calcOthers, 0, Math.Max(200, calcOthers));
        CalcSlider("Your entries", "##calc-yours", ref calcYours, 1, 30);

        if (picked is not null)
        {
            var now0 = picked.Entries is { } n ? $"{n} {(n == 1 ? "entry" : "entries")} now" : "no count yet";
            Widgets.WrappedText(Theme.Faint, $"{ShortPlot(picked)}, {picked.World}, {now0}, deposits {calcYours} × {Gil.Short(picked.Price)} = {Gil.Short(calcYours * picked.Price)}");
            if (goal.IsHouse && !HousingGoals.Wants(goal, picked))
            {
                Widgets.WrappedText(Theme.Muted, $"This plot doesn't match {goal.Name} (size, buyers, districts, world or price), so the plan above leaves it out.");
            }
            if (entryPeriod)
            {
                DrawCountModeSwitch("calc", " It's the same setting as the plan's switch: changing one changes both.");
            }
        }

        var result = LotteryStrategy.Calculate(calcOthers, calcYours);
        var one = picked is null ? "All on one plot" : "All on this plot";
        var spread = $"One each on {calcYours} plots like it";
        const string Both = "Two or more win";
        var figures = ImGui.CalcTextSize("100.0%").X + (ImGui.GetStyle().CellPadding.X * 2) + (12 * scale);
        var words = Math.Max(ImGui.CalcTextSize(one).X, calcYours > 1 ? ImGui.CalcTextSize(spread).X : 0) + (ImGui.GetStyle().CellPadding.X * 2) + (12 * scale);
        var last = Widgets.NoteWidth(Both) + (ImGui.GetStyle().CellPadding.X * 2);
        if (words + (figures * 2) + last > ImGui.GetContentRegionAvail().X)
        {
            // Too narrow for columns: what each way gives stands under its name.
            CalcLines(one, result.OneWin, 0);
            if (calcYours > 1)
            {
                CalcLines(spread, result.SpreadWin, result.SpreadTwoOrMore);
            }
        }
        else
        {
            using var table = ImRaii.Table("##calc-results", 4, ImGuiTableFlags.SizingStretchProp);
            if (table)
            {
                ImGui.TableSetupColumn(string.Empty, ImGuiTableColumnFlags.WidthFixed, words);
                ImGui.TableSetupColumn("Win", ImGuiTableColumnFlags.WidthStretch, figures);
                ImGui.TableSetupColumn("Lose", ImGuiTableColumnFlags.WidthStretch, figures);
                ImGui.TableSetupColumn(Both, ImGuiTableColumnFlags.WidthStretch, last);
                Widgets.TableHeadings();
                CalcRow(one, result.OneWin, 0);
                if (calcYours > 1)
                {
                    CalcRow(spread, result.SpreadWin, result.SpreadTwoOrMore);
                }
            }
        }

        var assumes = picked is not null && entryPeriod ? string.Empty : "Assumes no more entries before the lottery closes. ";
        Widgets.WrappedText(Theme.Faint, $"{assumes}With equal competition everywhere, spreading wins a little more often; a quieter plot usually changes that.");
    }

    private static string PlotChoice(LivePlot p) =>
        $"{ShortPlot(p)}, {p.World}, {p.Size}, {Gil.Short(p.Price)}{(p.Entries is { } n ? $", {n} {(n == 1 ? "entry" : "entries")}" : string.Empty)}";

    private static void CalcSlider(string label, string id, ref int value, int min, int max)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, label);
        ImGui.SameLine(ImGui.GetCursorPosX() + (176 * scale));
        var number = ImGui.CalcTextSize("000").X;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - number - ImGui.GetStyle().ItemSpacing.X);
        Widgets.Slider(id, ref value, min, max);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static void CalcRow(string label, double win, double twoOrMore)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Text, label);
        ImGui.TableNextColumn();
        Widgets.Name(LotteryStrategy.Percent(win));
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Muted, LotteryStrategy.Percent(1 - win));
        ImGui.TableNextColumn();
        ImGui.TextColored(BothColour(twoOrMore), BothText(twoOrMore));
    }

    private static void CalcLines(string label, double win, double twoOrMore)
    {
        ImGui.TextColored(Theme.Text, label);
        var lose = $"{LotteryStrategy.Percent(1 - win)} lose";
        Widgets.Name(LotteryStrategy.Percent(win));
        ImGui.SameLine(0, 0);
        ImGui.TextColored(Theme.Muted, $" win, {lose}");
        var both = twoOrMore <= 1e-9 ? "two never win" : $"{BothText(twoOrMore)} two or more win";
        Widgets.Beside(ImGui.CalcTextSize(both).X);
        ImGui.TextColored(BothColour(twoOrMore), both);
        ImGuiHelpers.ScaledDummy(2f);
    }

    private static Vector4 BothColour(double chance) => chance <= 1e-9 ? Theme.Good : Theme.Caution;

    private static string BothText(double chance) => chance <= 1e-9 ? "never" : LotteryStrategy.Percent(chance);
}
