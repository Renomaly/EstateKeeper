using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Windows;

/// <summary>
/// How to use a lottery's entries, on House Hunt's Plan (Renomaly approved the Daylight mock-ups, 2026-12-23): a plot each, all
/// on one plot, or the player's own mix, side by side with the chance each of them gives. "Save entry plan" writes a way down as who
/// enters where, which is what This cycle then shows. While results are out it's about the next lottery, and the chances are
/// rough ones from past lotteries.
/// </summary>
internal sealed partial class MainWindow
{
    // The most other members of a Free Company that can be counted on.
    private const int MostMembers = 30;

    private EntryView entryView = EntryView.Empty;

    // Which goal the ways are for, or null for the first one that somebody enters for.
    private Guid? entriesGoal;

    // Whether the chances go by the entries so far, rather than by those expected at the close.
    private bool countSoFar;

    // The most gil to have in deposits, or 0 for as much as it takes.
    private long mostInDeposits;

    /// <summary>The ways to use the entries for one goal, as they are drawn.</summary>
    private sealed record EntryView
    {
        public static readonly EntryView Empty = new();

        /// <summary>Gets the goals that somebody could enter for.</summary>
        public IReadOnlyList<HuntGroup> Groups { get; init; } = [];

        /// <summary>Gets the one that's shown.</summary>
        public HuntGroup? Group { get; init; }

        /// <summary>Gets a value indicating whether it's about the next lottery, because results are out.</summary>
        public bool Preview { get; init; }

        /// <summary>Gets the start of the entry period it's about.</summary>
        public DateTimeOffset Start { get; init; }

        public EntryTable Table { get; init; } = EntryTable.Empty;

        public IReadOnlyList<EntryWay> Ways { get; init; } = [];

        public IReadOnlyList<WayCard> Cards { get; init; } = [];

        /// <summary>Gets the plots that fit the goal but miss something the player needs, with what that is.</summary>
        public IReadOnlyList<string> LeftOut { get; init; } = [];

        /// <summary>Gets the goal that the suggested character enters for now, which they leave when a plan is saved here.</summary>
        public Budget? Leaves { get; init; }

        /// <summary>Gets a value indicating whether they enter for a Free Company.</summary>
        public bool FreeCompany => Group?.Goal?.Buyer == BuyerType.FreeCompany;

        /// <summary>Gets what the player's own mix starts from: the plan they have, else the best there is.</summary>
        public StrategyOutcome? Base => Ways.FirstOrDefault(w => w.Own)?.Plan
            ?? Ways.FirstOrDefault(w => w.Yours)?.Plan
            ?? Ways.Where(w => w.TooLate.Count == 0).Select(w => w.Plan).OfType<StrategyOutcome>().MaxBy(p => p.Win);
    }

    /// <summary>One of the ways, or one of the plots when only one enters.</summary>
    /// <param name="Id">What it's called for DalamudQA.</param>
    /// <param name="Title">Its name.</param>
    /// <param name="Read">The chance it gives.</param>
    /// <param name="Text">Who enters where, and what there is to know about it.</param>
    private sealed record WayCard(string Id, string Title, HuntRead? Read, string Text)
    {
        /// <summary>Gets a value indicating whether this is what the characters are down for.</summary>
        public bool Yours { get; init; }

        /// <summary>Gets why there's nothing to choose, or empty.</summary>
        public string Settled { get; init; } = string.Empty;

        /// <summary>Gets what "Save entry plan" writes down, or null for a mix that the player can start.</summary>
        public StrategyOutcome? Plan { get; init; }
    }

    /// <summary>Works out the ways to use the entries again.</summary>
    private void RefreshEntries(HuntSources sources, LotteryState state, DateTimeOffset now)
    {
        var store = plugin.Store;
        var board = hunt;
        var start = PlotChoices.PeriodFor(state);
        var preview = state.Phase != LotteryPhase.Entry;
        if (preview)
        {
            sources = sources with
            {
                Now = store.Clock.StateAt(start),
                Plots = [],
                Reached = GoalWins.Before(start, store.Data.Budgets, store.Entries, sources.Characters, now),
            };
            board = HuntBoard.Build(sources);
        }

        var groups = board.Groups.Where(g => g.Goal is { IsHouse: true }).ToList();
        var group = groups.FirstOrDefault(g => g.Goal!.Id == entriesGoal) ?? groups.FirstOrDefault(g => g.Rows.Count > 0) ?? groups.FirstOrDefault();
        if (group?.Goal is not { } goal || !store.PredictionsReady)
        {
            entryView = new EntryView { Groups = groups, Group = group, Preview = preview, Start = start };
            return;
        }

        var fitting = PlotsFitting(goal, sources, preview, now);
        var left = fitting.Where(p => RuledOut(p.World, p.District, p.Ward, p.Plot)).ToList();
        var table = EntryTable.Of(sources, board, goal, fitting.Except(left), p => OthersOn(p, preview, now), p => MembersOn(p, preview ? start : now, preview));
        var view = new EntryView
        {
            Groups = groups,
            Group = group,
            Preview = preview,
            Start = start,
            Table = table,
            Leaves = table.Suggested is { } suggested ? board.Groups.FirstOrDefault(g => g.Rows.Any(r => r.CharacterId == suggested.ContentId))?.Goal : null,
            LeftOut =
            [
                .. left.Select(p => $"{HousingInfo.PlainAddress(p.District, p.Ward, p.Plot)} ({string.Join(", ", MustHavesOf(p.World, p.District, p.Ward, p.Plot).Missing.Select(c => $"no {LowerFirst(c.Name)}"))})"),
            ],
        };

        if (table.Entrants is [var alone])
        {
            entryView = view with { Cards = [.. PlotCardsFor(alone, view, now)] };
            return;
        }

        var ways = EntryWays.Compare(table.Entrants, table.Plots, view.FreeCompany, OwnNumbers(goal.Id, table), mostInDeposits > 0 ? mostInDeposits : null);
        entryView = view with { Ways = ways, Cards = [.. ways.Select(w => CardOf(w, view, now))] };
    }

    // The plots that fit a goal and take entries, or all that could be in the next lottery.
    private List<LivePlot> PlotsFitting(Budget goal, HuntSources from, bool preview, DateTimeOffset now)
    {
        if (!preview)
        {
            return
            [
                .. from.Characters.Select(c => c.HomeWorldName).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                    .SelectMany(w => OpportunitiesOf(w, now))
                    .Where(o => o.Open && o.Eligibility.Status != EligibilityStatus.Ineligible && HousingGoals.Wants(goal, o.Plot))
                    .Select(o => o.Plot),
            ];
        }

        // Whatever is still there relists when entries open again.
        var filter = HousingGoals.FilterFor(goal);
        filter.EnterableOnly = false;
        return
        [
            .. plugin.Store.Data.LiveWorlds.SelectMany(w => w.Plots)
                .Where(p => p.IsLottery && filter.Matches(p) && (goal.World.Length == 0 || goal.World.Equals(p.World, StringComparison.OrdinalIgnoreCase))),
        ];
    }

    // How many others to count on for a plot, the same as wherever else its chance shows.
    private double? OthersOn(LivePlot plot, bool preview, DateTimeOffset now) => preview
        ? plugin.Store.Projection(now)?.ProjectUnknown(PlotTraits.Of(plot), now)?.Likely
        : EntryTable.OthersIn(OutlookOf(plot, now), atClose: !countSoFar);

    // How many other members have entered for a plot, by what the player typed there, and how many more are going to.
    private (int Entered, int Planned) MembersOn(LivePlot plot, DateTimeOffset at, bool preview)
    {
        var store = plugin.Store;
        if (store.AssumptionFor(plot.World, plot.District, plot.Ward, plot.Plot, at) is not { } typed)
        {
            return (0, 0);
        }

        var recorded = preview ? 0 : store.Entries.InCycle(at).Count(e => plot.IsAt(e.World, e.District, e.Ward, e.Plot));
        return (Math.Max(0, (typed.Submitted ?? recorded) - recorded), typed.Planned);
    }

    private WayCard CardOf(EntryWay way, EntryView view, DateTimeOffset now)
    {
        var entrants = view.Table.Entrants;
        var plan = way.Plan is { Assignments.Count: > 0 } ? way.Plan : null;
        return new WayCard(
            way.Kind switch { EntryWayKind.OneEach => "one-each", EntryWayKind.Together => "one-plot", _ => "mix" },
            WayWords.Title(way, entrants),
            plan is null ? null : ReadPlan(plan, view.Preview, now),
            WayWords.Text(way, entrants, view.FreeCompany))
        {
            Yours = way.Yours,
            Settled = way.TooLate.Count > 0 ? WayWords.TooLate(way) : way.SameAsYours ? "The same as your plan" : string.Empty,
            Plan = plan,
        };
    }

    // The best plots for the only one who enters, or the one they have entered for.
    private IEnumerable<WayCard> PlotCardsFor(StrategyEntrant who, EntryView view, DateTimeOffset now)
    {
        foreach (var plot in who.Entered is { } there ? [there] : EntryWays.For(who, view.Table.Plots).Take(3))
        {
            var plan = LotteryStrategy.Evaluate([new StrategyAssignment(who, plot)], view.FreeCompany);
            var yours = who.At == plot;
            var read = view.Preview ? ReadPlan(plan, preview: true, now) : ReadHunt(HuntPlot.Of(plot.Plot), who.Character?.ContentId ?? 0, !yours, now);
            var count = read.Count.Length == 0 ? string.Empty : $", {read.Count}{(read.Age.Count > 0 ? $" {read.Age[0]}" : string.Empty)}";
            yield return new WayCard(HousingInfo.ShortAddress(plot.Plot.District, plot.Plot.Ward, plot.Plot.Plot), WayWords.Place(plot), read,
                $"{plot.Plot.Size}, {Gil.Short(plot.Plot.Price)}{count}.{(who.ShortFor(plot) is > 0 and var missing ? $" {who.First} needs {Gil.Coined(missing)} more." : string.Empty)}")
            {
                Yours = yours,
                Settled = who.Entered is null ? string.Empty : $"{who.First} has entered here",
                Plan = plan,
            };
        }
    }

    // The chance of a plan. It's a rough one when that of any of its plots is.
    private HuntRead ReadPlan(StrategyOutcome plan, bool preview, DateTimeOffset now)
    {
        var rough = plan.Plots.Any(p => IsRoughGuess(p, preview, now));
        List<string> about = [.. WayWords.About(plan)];
        if (rough)
        {
            about.Add(preview ? "A rough estimate from past lotteries" : "A rough estimate, little data so far");
        }

        return new HuntRead(string.Empty, [], plan.Win, plan.Win, rough, string.Join('\n', about));
    }

    // Whether there's little to go by for a plot's chance.
    private bool IsRoughGuess(StrategyPlot plot, bool preview, DateTimeOffset now) => preview || !EntryTable.Knows(plot)
        || OutlookOf(plot.Plot, now) is { Count.EntriesOpen: true, Confidence.Level: ConfidenceLevel.Low or ConfidenceLevel.InsufficientData };

    /// <summary>Writes a way down as who enters where, for this lottery or the next.</summary>
    private void UseWay(StrategyOutcome plan, DateTimeOffset now)
    {
        var store = plugin.Store;
        var view = entryView;
        if (view.Group?.Goal is not { } goal)
        {
            return;
        }

        foreach (var who in view.Table.Entrants.Where(e => e is { Character: not null, Entered: null }))
        {
            var id = who.Character!.ContentId;
            if (plan.Assignments.FirstOrDefault(a => a.Entrant.Character?.ContentId == id) is { } place)
            {
                store.Choices.Choose(id, place.Plot.Plot, goal.Id, view.Start, now);
                HuntBoard.SetEntering(store.Data.Budgets, goal, id, true);
            }
            else
            {
                store.Choices.Clear(id, view.Start);
            }
        }

        if (view.Table.Members > 0)
        {
            var members = EntryTable.MembersIn(plan);
            foreach (var plot in view.Table.Plots)
            {
                PlanMembers(plot.Plot, members.GetValueOrDefault(plot), view);
            }
        }

        store.Data.OddsAssumptions.RemoveAll(a => a.IsDefault);
        HuntChanged();
    }

    private void PlanMembers(LivePlot plot, int count, EntryView view)
    {
        var at = view.Preview ? view.Start : DateTimeOffset.UtcNow;
        if (count > 0 || plugin.Store.AssumptionFor(plot.World, plot.District, plot.Ward, plot.Plot, at) is not null)
        {
            plugin.Store.EditAssumption(plot.World, plot.District, plot.Ward, plot.Plot, at).Planned = count;
        }
    }

    /// <summary>Sets how many other members enter. When that's fewer than are down for a plot, the ones with the least chance go first.</summary>
    private void SetMembers(Budget goal, int count)
    {
        var view = entryView;
        goal.OtherMembers = count;
        var placed = view.Table.Entrants.Where(e => e.IsMember && e.At is not null).ToList();
        var over = placed.Count - count;
        foreach (var plot in placed.Where(e => e.Entered is null).GroupBy(e => e.Chosen!).OrderByDescending(g => g.Key.Others))
        {
            var less = Math.Clamp(over, 0, plot.Count());
            if (less > 0)
            {
                PlanMembers(plot.Key.Plot, plot.Count() - less, view);
                over -= less;
            }
        }

        plugin.Store.Data.OddsAssumptions.RemoveAll(a => a.IsDefault);
        HuntChanged();
    }

    /// <summary>The section, from a place on the page down. Returns where it ends.</summary>
    /// <param name="pen">What to write with, from the page's corner.</param>
    /// <param name="behind">What is drawn before the page, for the panel that the section stands on in a wide window.</param>
    /// <param name="x">Where it starts.</param>
    /// <param name="y">Where it starts.</param>
    /// <param name="width">How wide it is.</param>
    /// <param name="small">Whether it's a small window, which has the ways under each other on the page itself.</param>
    /// <param name="now">The time.</param>
    /// <param name="state">The lottery now.</param>
    private float DrawEntries(Lettering pen, ImDrawListPtr behind, float x, float y, float width, bool small, DateTimeOffset now, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (small)
        {
            Widgets.Rule(pen.At(x, y), width * scale);
            y += 8;
        }
        else
        {
            var (min, max) = (ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize());
            var top = Math.Max(min.Y, pen.At(0, y).Y);
            if (top < max.Y)
            {
                behind.AddRectFilled(min with { Y = top }, max, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottom);
            }

            y += 17;
        }

        using var panel = Theme.OnPanel(!small);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Theme.Spacing * scale);
        var view = entryView;
        y = DrawEntriesTitle(pen, view, x, y, width, small);
        DrawEntriesMenus(view);
        if (view.Cards.Count > 0)
        {
            y = DrawWays(pen, view, x, y, width, small, now);
            y = DrawLeaves(pen, view, x, y, width);
            y = DrawBetter(pen, view, x, y, width, now);
            y = DrawEntryOptions(pen, view, x, y, width, small);
        }
        else
        {
            y = DrawNoWays(pen, view, x, y, width) + 6;
        }

        return DrawEntryFolds(pen, view, x, y + 10, width, now, state);
    }

    /// <summary>The section's name, with the goal it's about and who enters. Returns where what follows starts.</summary>
    private float DrawEntriesTitle(Lettering pen, EntryView view, float x, float y, float width, bool small)
    {
        const float Tall = 26.4f, Gap = 14;
        var fonts = plugin.Fonts;
        var title = (small, view.Preview) switch
        {
            (false, false) => "Entry plans for this cycle",
            (false, true) => "Entry plans for the next cycle",
            (true, false) => "This cycle's entry plans",
            _ => "Next cycle's entry plans",
        };
        var end = pen.Write(fonts.Heading, x, y, Tall, Theme.Pale, title) + Gap;
        var foot = y + pen.Foot(fonts.Heading, Tall);
        if (view.Group?.Goal is not { } goal)
        {
            return y + Tall + 9;
        }

        // A small window has room for the goal only. Who enters is under the ways there.
        var name = goal.Name.StartsWith("A ", StringComparison.Ordinal) || goal.Name.StartsWith("An ", StringComparison.Ordinal) || goal.Name.StartsWith("The ", StringComparison.Ordinal)
            ? LowerFirst(goal.Name) : goal.Name;
        if (small)
        {
            var words = pen.Fit(fonts.Note, name, x + width - end - NoteArrow);
            NoteMenu(pen, "entries-goal", words, x + width - pen.Width(fonts.Note, words) - (view.Groups.Count > 1 ? NoteArrow : 0), foot, EntriesGoalMenu, view.Groups.Count > 1);
            return y + Tall + 9;
        }

        // On the title's line if everything fits there, else on a line of its own.
        var who = WhoEnters(view);
        var with = view.Table.Entrants.Any(e => !e.IsMember) ? ", with " : ", ";
        var goals = pen.Width(fonts.Note, name) + (view.Groups.Count > 1 ? NoteArrow : 0);
        var about = pen.Width(fonts.Note, "for ") + goals + pen.Width(fonts.Note, with) + pen.Width(fonts.Note, who) + NoteArrow;
        var members = view.FreeCompany ? MembersWidth(pen, view) + 24 : 0;
        if (end + about + members > x + width)
        {
            y += Tall + 3;
            (end, foot) = (x, y + pen.Foot(fonts.Heading, Tall));
            name = pen.Fit(fonts.Note, name, width - members - (about - goals) - NoteArrow);
        }

        var at = pen.Stand(fonts.Note, end, foot, Theme.Muted, "for ");
        at = NoteMenu(pen, "entries-goal", name, at, foot, EntriesGoalMenu, view.Groups.Count > 1);
        at = pen.Stand(fonts.Note, at, foot, Theme.Muted, with);
        NoteMenu(pen, "entries-who", who, at, foot, EntriesWhoMenu);
        if (view.FreeCompany)
        {
            DrawMembers(pen, view, goal, x + width - MembersWidth(pen, view), y, Tall);
        }

        return y + Tall + 12;
    }

    private const string EntriesGoalMenu = "##entries-goal-menu";
    private const string EntriesWhoMenu = "##entries-who-menu";

    // The room for the small arrow after words that open a menu.
    private const float NoteArrow = 17;

    private static string WhoEnters(EntryView view) =>
        view.Table.Entrants.Where(e => !e.IsMember).ToList() is { Count: > 0 } mine ? WayWords.Who(mine) : "choose who enters";

    /// <summary>Quiet words that open a menu, whose letters stand on a height. Returns where they end.</summary>
    private float NoteMenu(Lettering pen, string id, string words, float x, float foot, string menu, bool opens = true)
    {
        var font = plugin.Fonts.Note;
        if (!opens)
        {
            return pen.Stand(font, x, foot, Theme.Muted, words);
        }

        var scale = ImGuiHelpers.GlobalScale;
        using var letters = font.Push();
        using var ink = ImRaii.PushColor(ImGuiCol.Text, Theme.Muted);
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, 4) * scale);
        var tall = ImGui.GetFrameHeight();
        ImGui.SetCursorScreenPos(pen.At(x, foot - pen.Foot(font, tall / scale)));
        var opened = Widgets.PlainMenu($"##{id}", words, ImGui.IsPopupOpen(menu));
#if TEST_COMMANDS
        Qa.TestHook.Press($"plan.{id}", ref opened, words);
#endif
        if (opened)
        {
            ImGui.OpenPopup(menu);
        }

        return x + (Widgets.PlainComboWidth(words) / scale);
    }

    /// <summary>The goals that somebody could enter for, and who enters for the one that's shown.</summary>
    private void DrawEntriesMenus(EntryView view)
    {
        using (var popup = Widgets.Popup(EntriesGoalMenu))
        {
            if (popup)
            {
                foreach (var goal in view.Groups.Select(g => g.Goal!))
                {
                    if (ImGui.Selectable($"{goal.Name}##{goal.Id}", goal.Id == view.Group?.Goal?.Id))
                    {
                        entriesGoal = goal.Id;
                        huntAt = long.MinValue;
                    }
                }
            }
        }

        if (view.Group is { } group)
        {
            DrawHuntGoalMenu(group, EntriesWhoMenu);
        }
    }

    // It only writes down who enters where. The entry itself is made at the placard.
    private const string SaveWay = "Save entry plan";

    private const string MembersWords = "Additional FC entries";

    private float MembersWidth(Lettering pen, EntryView view) =>
        pen.Width(plugin.Fonts.Note, MembersWords) + 12 + (Widgets.StepperWidth(view.Table.Members) / ImGuiHelpers.GlobalScale);

    /// <summary>How many other members of the Free Company enter besides the player's characters.</summary>
    private void DrawMembers(Lettering pen, EntryView view, Budget goal, float x, float y, float tall)
    {
        const float Stepper = 26;
        var end = pen.Write(plugin.Fonts.Note, x, y, tall, Theme.Muted, MembersWords);
        if (OnRow(pen.At(x, y), pen.At(end, y + tall)))
        {
            Widgets.Tooltip("Free Company members who enter too, besides your own characters. Each has to have been in it for 30 days, and be allowed to buy land.");
        }

        var members = view.Table.Members;
        var least = view.Table.Entrants.Count(e => e is { IsMember: true, Entered: not null });
        ImGui.SetCursorScreenPos(pen.At(end + 12, y + ((tall - Stepper) / 2)));
        var changed = Widgets.Stepper("members", ref members, least, MostMembers);
#if TEST_COMMANDS
        var typed = members;
        Qa.TestHook.Number("plan.members", ref typed);
        changed |= typed != members;
        members = Math.Clamp(typed, least, MostMembers);
#endif
        if (changed)
        {
            SetMembers(goal, members);
        }
    }

    /// <summary>Why there are no ways to show, and what to do about it. Returns where it ends.</summary>
    private float DrawNoWays(Lettering pen, EntryView view, float x, float y, float width)
    {
        var goals = plugin.Store.Data.Budgets.Where(g => g.IsActive).ToList();
        var (words, link) = view switch
        {
            { Group: null } when goals.Count > 0 && goals.TrueForAll(g => !g.IsHouse) => ("Apartments aren't sold by lottery. You buy one at the entrance of any apartment building.", null),
            { Group: null } when goals.Exists(g => g.IsHouse) => ("Every house you're saving for is won.", null),
            { Group: null } => ("Once you have a goal for a house, the ways to use your entries for it are here.", null),
            _ when !plugin.Store.PredictionsReady => (PredictionsLoadingText, null),
            { Table.Entrants.Count: 0 } => ("Nobody enters for this goal yet.", (string?)"Choose who enters"),
            { LeftOut.Count: > 0 } => ("Every plot that fits this goal misses one of your must-haves.", null),
            { Preview: true } => ("No plot that fits this goal has been in enough lotteries for a guess at the next one yet.", null),
            _ => ("No plot that fits this goal takes entries right now.", null),
        };
        var form = new FormRows(pen, "plan.entries", x, y, width);
        if (form.Text(words, link, Theme.Muted))
        {
            ImGui.OpenPopup(EntriesWhoMenu);
        }

        return form.Y;
    }

    /// <summary>The ways as cards beside each other, or under each other where they don't fit. Returns where they end.</summary>
    private float DrawWays(Lettering pen, EntryView view, float x, float y, float width, bool small, DateTimeOffset now)
    {
        const float Gap = 16;
        var fonts = plugin.Fonts;
        var cards = view.Cards;
        var each = (width - (2 * Gap)) / 3;
        if (!small && cards.Count <= 3 && cards.All(c => 36 + pen.Width(fonts.Stat, c.Title) + 14 + HuntChanceWidth(pen, fonts.Heading, c.Read) <= each) && each >= 225)
        {
            var lines = cards.Max(c => pen.Wrap(fonts.Note, c.Text, each - 36).Count);
            for (var i = 0; i < cards.Count; i++)
            {
                DrawWay(pen, cards[i], x + (i * (each + Gap)), y, each, lines, now);
            }

            return y + WayCardTall(lines);
        }

        foreach (var card in cards)
        {
            y = DrawWayRow(pen, card, x, y, width, now) + 8;
        }

        return y - 8;
    }

    private static float WayCardTall(int lines) => 14 + 26.4f + 4 + (lines * 18.9f) + 12 + 36 + 16;

    /// <summary>A way as a card, with what can be done about it at its foot.</summary>
    private void DrawWay(Lettering pen, WayCard card, float x, float y, float width, int lines, DateTimeOffset now)
    {
        const float Side = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var tall = WayCardTall(lines);
        DrawWayEdge(pen, card, x, y, width, tall);
        DrawHuntChance(pen, fonts.Heading, x + width - Side, y + 14, 26.4f, card.Read, HuntAlign.Right);
        pen.Write(fonts.Stat, x + Side, y + 14, 26.4f, Theme.Pale, card.Title);
        var top = y + 14 + 26.4f + 4;
        foreach (var line in pen.Wrap(fonts.Note, card.Text, width - (2 * Side)))
        {
            pen.Write(fonts.Note, x + Side, top, 18.9f, Theme.Muted, line);
            top += 18.9f;
        }

        top = y + tall - 16 - 36;
        if (card.Settled.Length > 0)
        {
            pen.Write(fonts.Note, x + Side, top, 36, Theme.Muted, pen.Fit(fonts.Note, card.Settled, width - (2 * Side)));
        }
        else if (card.Yours)
        {
            pen.Icon(FontAwesomeIcon.CheckCircle, x + Side + 7.5f, top + 18, 15, Theme.Accent);
            pen.Write(fonts.Strong, x + Side + 23, top, 36, Theme.Accent, "Your plan");
        }
        else
        {
            using var shape = new Widgets.Buttons(tall: 36);
            using var fill = ImRaii.PushColor(ImGuiCol.Button, Theme.Surface2).Push(ImGuiCol.ButtonHovered, Theme.Surface3).Push(ImGuiCol.ButtonActive, Theme.Surface3);
            ImGui.SetCursorScreenPos(pen.At(x + Side, top));
            var use = Widgets.Button($"{(card.Plan is null ? "Start one" : SaveWay)}##way-{card.Id}");
#if TEST_COMMANDS
            Qa.TestHook.Press($"plan.use.{card.Id}", ref use);
#endif
            if (use)
            {
                TakeWay(card, now);
            }

        }
    }

    /// <summary>A way over the full width of a small window. Returns where it ends.</summary>
    private float DrawWayRow(Lettering pen, WayCard card, float x, float y, float width, DateTimeOffset now)
    {
        const float Side = 14, Line = 18.9f;
        var fonts = plugin.Fonts;
        var room = width - (2 * Side);
        var lines = pen.Wrap(fonts.Note, card.Text, room);
        var words = card.Settled.Length > 0 ? card.Settled : card.Yours ? "Your plan" : card.Plan is null ? "Start one" : SaveWay;
        var quiet = card.Settled.Length > 0;
        var (font, mark) = (quiet ? fonts.Note : fonts.Medium, card.Yours && !quiet ? 21 : 0);
        var wide = pen.Width(font, words) + mark;

        // What can be done about it stands at the end of the last line, or on one of its own.
        var beside = pen.Width(fonts.Note, lines[^1]) + 16 + wide <= room;
        var tall = 10 + 26.4f + 4 + ((lines.Count + (beside ? 0 : 1)) * Line) + 10;
        DrawWayEdge(pen, card, x, y, width, tall);
        DrawHuntChance(pen, fonts.Heading, x + width - Side, y + 10, 26.4f, card.Read, HuntAlign.Right);
        pen.Write(fonts.Stat, x + Side, y + 10, 26.4f, Theme.Pale, card.Title);
        var top = y + 10 + 26.4f + 4;
        foreach (var line in lines)
        {
            pen.Write(fonts.Note, x + Side, top, Line, Theme.Muted, line);
            top += Line;
        }

        top -= beside ? Line : 0;
        var left = beside || !quiet ? x + width - Side - wide : x + Side;
        if (quiet)
        {
            pen.Write(font, left, top, Line, Theme.Muted, pen.Fit(font, words, room));
        }
        else if (card.Yours)
        {
            pen.Icon(FontAwesomeIcon.CheckCircle, left + 7, top + (Line / 2), 14, Theme.Accent);
            pen.Write(font, left + mark, top, Line, Theme.Accent, words);
        }
        else
        {
            ImGui.SetCursorScreenPos(pen.At(left, top + (Line / 2)) - new Vector2(0, ImGui.GetTextLineHeight() / 2));
            var use = Widgets.LinkText($"{words}##way-{card.Id}");
#if TEST_COMMANDS
            Qa.TestHook.Press($"plan.use.{card.Id}", ref use);
#endif
            if (use)
            {
                TakeWay(card, now);
            }

        }

        return y + tall;
    }

    // A card's fill and edge: yellow around what the characters are down for.
    private static void DrawWayEdge(Lettering pen, WayCard card, float x, float y, float width, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var (from, to) = (pen.At(x, y), pen.At(x + width, y + tall));
        if (card.Yours)
        {
            draw.AddRectFilled(from, to, ImGui.GetColorU32(Theme.Surface2), 14 * scale);
        }

        var thick = (card.Yours ? 2 : 1) * scale;
        var inset = new Vector2(thick / 2);
        draw.AddRect(from + inset, to - inset, ImGui.GetColorU32(card.Yours ? Theme.Accent : Theme.Border), (14 * scale) - inset.X, ImDrawFlags.None, thick);
#if QA_BUILD
        ImGui.SetCursorScreenPos(from);
        ImGui.Dummy(to - from);
        Qa.QaProbe.MarkItem($"plan.way.{card.Id}", $"{HuntChanceText(card.Read)}{(card.Yours ? ", your plan" : string.Empty)}");
#endif
    }

    private void TakeWay(WayCard card, DateTimeOffset now)
    {
        if (card.Plan is { } plan)
        {
            UseWay(plan, now);
        }
        else
        {
            StartMix();
        }
    }

    /// <summary>Says when other plots have become better than the ones the characters are down for. Returns where it ends.</summary>
    private float DrawBetter(Lettering pen, EntryView view, float x, float y, float width, DateTimeOffset now)
    {
        if (view.Ways.FirstOrDefault(w => w.Yours)?.Better is not { } better)
        {
            return y;
        }

        var form = new FormRows(pen, "plan", x, y + 10, width);
        if (form.Text($"{WayWords.Where(better).TrimEnd('.')} would give {OddsFormat.Percent(better.Win)} now.", "Use that instead"))
        {
            UseWay(better, now);
        }

        return form.Y;
    }

    /// <summary>Says that saving a plan here takes the only character off another goal, because each enters once. Returns where it ends.</summary>
    private float DrawLeaves(Lettering pen, EntryView view, float x, float y, float width)
    {
        if (view is not { Leaves: { } goal, Table.Suggested: { } who })
        {
            return y;
        }

        var form = new FormRows(pen, "plan.leaves", x, y + 8, width);
        form.Text($"{who.Name.Split(' ')[0]} enters for \"{goal.Name}\" now. Saving a plan here changes that.", null, Theme.Muted);
        return form.Y;
    }

    /// <summary>
    /// What the ways go by: the entries they count, the most to deposit and, in a small window, who enters. Returns where it
    /// ends.
    /// </summary>
    private float DrawEntryOptions(Lettering pen, EntryView view, float x, float y, float width, bool small)
    {
        const float Tall = 27, Gap = 18;
        const string Count = "##entries-count", Limit = "##entries-limit";

        // The one who enters alone pays for one plot, so there's no most to set.
        var several = view.Table.Several;
        if (!small && view.Preview && !several)
        {
            return y;
        }

        y += 8;
        var fonts = plugin.Fonts;
        var at = x;
        var foot = y + pen.Foot(fonts.Note, Tall);
        void Menu(string id, string words, string menu)
        {
            var wide = pen.Width(fonts.Note, words) + NoteArrow;
            Fit(wide);
            NoteMenu(pen, id, words, at, foot, menu);
            at += wide + Gap;
        }

        void Fit(float wide)
        {
            if (at > x && at + wide > x + width)
            {
                (at, y) = (x, y + Tall);
                foot = y + pen.Foot(fonts.Note, Tall);
            }
        }

        if (small)
        {
            Menu("entries-who", WhoEnters(view), EntriesWhoMenu);
            if (view is { FreeCompany: true, Group.Goal: { } goal })
            {
                var wide = MembersWidth(pen, view);
                Fit(wide);
                DrawMembers(pen, view, goal, at, y, Tall);
                at += wide + Gap;
            }
        }

        if (!view.Preview)
        {
            Menu("entries-count", countSoFar ? "Counting the entries so far" : "Counting the entries expected at close", Count);
        }

        if (several)
        {
            Menu("entries-limit", mostInDeposits > 0 ? $"At most {Gil.Short(mostInDeposits)} in deposits" : "No limit on deposits", Limit);
        }

        DrawCountMenu(Count);
        DrawLimitMenu(Limit);
        return y + Tall;
    }

    private void DrawCountMenu(string id)
    {
        using var popup = Widgets.Popup(id);
        if (!popup)
        {
            return;
        }

        void Choice(string words, string about, bool soFar)
        {
            if (Widgets.Radio(words, countSoFar == soFar))
            {
                countSoFar = soFar;
                huntAt = long.MinValue;
            }

            Widgets.Note(about);
        }

        Choice("The entries expected at close", "From how counts grew in past lotteries.", soFar: false);
        Choice("The entries so far", "As if nobody else entered anymore.", soFar: true);
    }

    private void DrawLimitMenu(string id)
    {
        using var popup = Widgets.Popup(id);
        if (!popup)
        {
            return;
        }

        void Set(long gil)
        {
            mostInDeposits = gil;
            huntAt = long.MinValue;
        }

        if (ImGui.Selectable("No limit", mostInDeposits == 0))
        {
            Set(0);
        }

        if (saving.ToSpend > 0 && ImGui.Selectable($"All your available gil, {Gil.Short(saving.ToSpend)}", mostInDeposits == saving.ToSpend))
        {
            Set(saving.ToSpend);
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.GroupName("Another amount");
        NumberWithUnit("##limit-number", 130, mostInDeposits, int.MaxValue, "gil", Set);
        Widgets.Note("Every entry locks its plot's price until the draw.");
    }
}
