using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// What a plan's page shows first (Renomaly approved the mock-ups, 2026-12-26): what to do today, with a planting guide for
/// players who plant themselves, and what the next stage takes.
/// </summary>
internal sealed partial class MainWindow
{
    private const float TaskPad = 18, TaskHead = 52, TaskRow = 47;

    // A planting guide's beds, and the room around them.
    private const float GuideBed = 51, GuideGap = 7, GuidePad = 15, GuideLine = 26;

    // The plans' pages as they were a moment ago.
    private readonly Dictionary<CrossUse, PlanView> planViews = [];

    // The planting guides the player opened or closed. The first one is open by itself.
    private readonly HashSet<(Guid Home, int Patch)> guidesTurned = [];

    /// <summary>A plan's page, as it was a moment ago.</summary>
    /// <param name="At">When it was worked out, in the system's ticks.</param>
    /// <param name="Use">The plan.</param>
    /// <param name="Says">What the page says.</param>
    /// <param name="Tasks">What to do today.</param>
    /// <param name="Coming">What comes next.</param>
    /// <param name="Guides">Whether the player plants, and needs a guide for it.</param>
    /// <param name="Stage">What the next stage takes, or null when everything is planted.</param>
    /// <param name="Sources">Where that comes from, item by item.</param>
    /// <param name="Bags">How many of an item are in the player's bags for the plan.</param>
    /// <param name="ByHand">Whether the player gathers an item or trades something for it, so that Shopping doesn't buy it.</param>
    /// <param name="Spent">What has been spent so far.</param>
    /// <param name="Gathers">Whether another plugin gathers for the next stage, or could go on with that.</param>
    /// <param name="More">How many of the wanted crops the player got in another way, and hasn't said whether they count.</param>
    private sealed record PlanView(long At, CrossUse Use, PlanToday Says, IReadOnlyList<PlanTask> Tasks, IReadOnlyList<PlanTask> Coming, bool Guides, PlanStage? Stage, IReadOnlyList<string> Sources, Func<uint, int> Bags, Func<uint, bool> ByHand, long Spent, bool Gathers, int More)
    {
        /// <summary>Gets what else a plan that keeps growing shows, or null for one with an end.</summary>
        public KeepView? Keep { get; init; }

        /// <summary>Gets a value indicating whether there's something to do today.</summary>
        public bool Any => Tasks.Any(t => !t.Done);

        /// <summary>Gets a value indicating whether all there is to do waits for seeds or soils.</summary>
        public bool Waits => Any && Tasks.All(t => t.Done || t.When.Tone == Tone.Attention && t.Job == TendJob.Plant);

        /// <summary>Gets how many seeds and soils the player still has to buy for the next stage.</summary>
        public IReadOnlyList<(uint Item, int Need)> ToBuy => [.. (Stage?.Items ?? []).Where(i => i.Have < i.Need && i.Comes is null && !ByHand(i.Item)).Select(i => (i.Item, i.Need))];
    }

    private PlanView PlanViewOf(CrossUse use, CrossShares shares, DateTimeOffset now)
    {
        if (planViews.Count > 0 && planViews.Keys.Any(u => !plugin.CrossPlans.All.Contains(u)))
        {
            planViews.Clear();
        }

        var ticks = Environment.TickCount64;
        var all = GardensNow();
        if (planViews.TryGetValue(use, out var known) && ticks - known.At < PlansAgainMs && known.At >= all.At)
        {
            return known;
        }

        var (plans, gardener) = (plugin.CrossPlans, plugin.Gardener);
        var progress = shares.Plans.First(p => p.Use == use).Progress;
        PlanToday says = new(use, progress, plugin.Crops.Names, new(now, TimeZoneInfo.Local));

        // A task is to be done with what's in the bags, but what a retainer keeps doesn't have to be bought.
        var inBags = all.Plans;
        int Bags(uint item) => inBags.Of(use, item) + Math.Max(0, inBags.Free(item));
        var tasks = plans.Today(use, says, shares, all.Homes.Select(h => h.Home), Bags, now);
        var stage = plugin.Supplies.StageOf(use, shares, now);
        return planViews[use] = new(
            ticks,
            use,
            says,
            tasks,
            says.Coming(all.Week),
            !gardener.On || !plugin.Configuration.GardeningChoices().Plant,
            stage,
            [.. (stage?.Items ?? []).Select(i => says.Source(i, plans.Offer(i.Item, i.Have).For(use.GathersNext), Bags(i.Item), plans.KeeperOf(i.Item), plugin.Crops.GatheredAt(i.Item), plugin.Supplies.BuysFor(use), use.GathersForMe))],
            Bags,
            i => plans.Offer(i, 0).For(use.GathersNext).ByHand,
            plans.Spent(use, now),
            use.GathersForMe && ((plugin.Gathering.Going && plugin.Gathering.IsFor(use)) || plugin.Gathering.Lacks(use).Count > 0 || plugin.Gathering.Short(use)),
            progress.Elsewhere(plans.Owned, plugin.Store.Data.Harvests, plans.All))
        {
            Keep = use.Keeps ? KeepViewOf(use, progress, says.Clock) : null,
        };
    }

    /// <summary>Today's tasks and the supplies for the next stage, beside each other where there's room.</summary>
    private void DrawPlanCards(PlanView view, GardenClock clock, float width)
    {
        DrawBeside(width, w => PlanTasksTall(view, w), (w, tall) => DrawPlanTasks(view, clock, w, tall), _ => PlanSuppliesTall(view), (w, tall) => DrawPlanSupplies(view, clock, w, tall));
        if (view.Keep is { } keep)
        {
            Space(width < 820 ? 16 : 10);
            DrawBeside(width, _ => HarvestsTall, (w, tall) => DrawHarvests(view.Use, keep, w, tall), _ => KeptPatchesTall(keep), (w, tall) => DrawKeptPatches(keep, w, tall));
        }
    }

    /// <summary>Two cards beside each other and equally tall, or under each other where there's no room for that.</summary>
    /// <param name="width">The room for both.</param>
    /// <param name="one">Gets how tall the first one is in some width.</param>
    /// <param name="drawOne">Draws the first one, so wide and so tall.</param>
    /// <param name="other">Gets how tall the second one is in some width.</param>
    /// <param name="drawOther">Draws the second one.</param>
    private static void DrawBeside(float width, Func<float, float> one, Action<float, float> drawOne, Func<float, float> other, Action<float, float> drawOther)
    {
        const float Gap = 14.5f;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        if (width < 820)
        {
            drawOne(width, one(width));
            Space(16);
            drawOther(width, other(width));
            return;
        }

        var left = MathF.Round((width - Gap) * 0.626f);
        var tall = Math.Max(one(left), other(width - left - Gap));
        drawOne(left, tall);
        ImGui.SetCursorScreenPos(at + new Vector2((left + Gap) * scale, 0));
        drawOther(width - left - Gap, tall);
        ImGui.SetCursorScreenPos(at + new Vector2(0, (tall * scale) + ImGui.GetStyle().ItemSpacing.Y));
    }

    private static string NothingPlanned(PlanView view) => view.Use.Paused ? "Nothing new is planted while the plan is paused."
        : view.Use.Rests ? "Nothing new is planted now."
        : view.Stage is { Last: true } ? "Everything has grown. Only buying is left."
        : "Nothing comes up in the next seven days.";

    // The rows of the card: what's to do today, or what comes next.
    private static IReadOnlyList<PlanTask> RowsOf(PlanView view) => view.Any ? view.Tasks : [.. view.Tasks, .. view.Coming];

    private bool GuideOpen(PlanView view, PlanTask task) =>
        view.Guides && task is { Done: false, Guide: { } guide }
        && (task == view.Tasks.First(t => t is { Done: false, Guide: not null })) != guidesTurned.Contains((task.Homes[0].Id, guide.Planter.Place));

    private float PlanTasksTall(PlanView view, float width)
    {
        var rows = RowsOf(view);
        return TaskHead + (Math.Max(1, rows.Count) * TaskRow) + rows.Where(t => GuideOpen(view, t)).Sum(t => GuideTall(t.Guide!, width - (2 * TaskPad)) + 12) + 6;
    }

    /// <summary>What to do for the plan today, with what's done already in front, or what comes next.</summary>
    private void DrawPlanTasks(PlanView view, GardenClock clock, float width, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        CardGround(pen, width, tall);
        var rows = RowsOf(view);
        var done = view.Tasks.Count(t => t.Done);
        var note = view.Any ? done == 0 ? string.Empty : $"{done} of {view.Tasks.Count} done" : view.Coming.Count > 0 ? "Coming up" : string.Empty;
        var end = pen.Right(fonts.Note, width - TaskPad, 19, 22.5f, Theme.Muted, note) - 12;

        // With something still to come today there's nothing to do only for now.
        var title = view.Any ? GardenRound.Title(clock, byHand: true) : view.Coming is [{ Later: true }, ..] ? "Nothing to do right now" : done > 0 ? $"Done for {clock.Today}" : $"Nothing to do {clock.Today}";
        pen.Write(fonts.Stat, TaskPad, 19, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, title, end - TaskPad));
        var y = TaskHead;
        using var panel = Theme.OnPanel();
        if (rows.Count == 0)
        {
            Widgets.Rule(pen.At(TaskPad, y), (width - (2 * TaskPad)) * scale);
            pen.Write(fonts.Note, TaskPad, y, TaskRow, Theme.Muted, pen.Fit(fonts.Note, NothingPlanned(view), width - (2 * TaskPad)));
        }

        foreach (var (task, i) in rows.Select((t, n) => (t, n)))
        {
            const float From = TaskPad + 33;
            Widgets.Rule(pen.At(TaskPad, y), (width - (2 * TaskPad)) * scale);
            var (min, max) = (pen.At(TaskPad, y), pen.At(width - TaskPad, y + TaskRow));
            var hovered = OnRow(min, max);
            if (view.Guides && task is { Done: false, Guide: { } guides })
            {
                ImGui.SetCursorScreenPos(min);
                var clicked = ImGui.InvisibleButton($"##task-{i}", max - min);
#if TEST_COMMANDS
                Qa.TestHook.Press($"plan.guide.{task.Where}", ref clicked, GuideOpen(view, task) ? "open" : null);
#endif
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }

                Widgets.Outline(min, max, 8 * scale);
                if (clicked && !guidesTurned.Remove((task.Homes[0].Id, guides.Planter.Place)))
                {
                    guidesTurned.Add((task.Homes[0].Id, guides.Planter.Place));
                }
            }

            // What only comes up has no colour yet.
            var today = view.Any && !task.Done;
            var ink = task.Done ? Theme.Good : !today ? Theme.Muted : task.Job == TendJob.Plant && task.When.Tone != Tone.Attention ? Theme.Pending : Theme.Of(task.When.Tone);
            pen.Icon(task.Done ? FontAwesomeIcon.Check : SignOf(task.Job), TaskPad + 9, y + (TaskRow / 2), 13, ink);
            var to = pen.Right(fonts.NoteStrong, width - TaskPad, y, TaskRow, today || task.Done ? Theme.Of(task.When.Tone) : Theme.Muted, task.When.Words) - 12;
            var (name, place) = (pen.Fit(fonts.Strong, task.Title, to - From), pen.Fit(fonts.Note, task.Where, to - From));
            pen.Write(fonts.Strong, From, y + 4.5f, 20, task.Done ? Theme.Muted : Theme.Text, name);
            pen.Write(fonts.Note, From, y + 24, 18.9f, Theme.Muted, place);
            if (hovered && (name != task.Title || place != task.Where))
            {
                Widgets.Tooltip($"{task.Title}\n{task.Where}");
            }

            y += TaskRow;
            if (GuideOpen(view, task))
            {
                y += DrawPlantGuide(pen, view.Bags, task, TaskPad, y, width - (2 * TaskPad)) + 12;
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    private static FontAwesomeIcon SignOf(TendJob job) => job switch { TendJob.Water => FontAwesomeIcon.Tint, TendJob.Harvest => FontAwesomeIcon.Leaf, TendJob.Clear => FontAwesomeIcon.Times, TendJob.Fertilize => FontAwesomeIcon.Flask, _ => FontAwesomeIcon.Seedling };

    // Whether a guide's beds stand beside its seeds, or over them.
    private static bool GuideBeside(PlantGuide guide, float width) => width >= (2 * GuidePad) + GridWide(guide) + 21 + 300;

    // Which beds a guide shows, and how many beside each other. Flowerpots stand in twos.
    private static (int[] Beds, int Across) GridOf(PlantGuide guide) => guide.Pots ? ([.. guide.Beds.Select(b => b.Number)], Math.Min(2, guide.Beds.Count)) : BedsOf(guide.Planter.Kind);

    private static float GridWide(PlantGuide guide) => (GridOf(guide).Across * (GuideBed + GuideGap)) - GuideGap;

    private static float GridTall(PlantGuide guide) => GridOf(guide) is var (beds, across) ? ((beds.Length + across - 1) / across * (GuideBed + GuideGap)) - GuideGap : 0;

    private float GuideTall(PlantGuide guide, float width)
    {
        var pen = new Lettering(ImGui.GetWindowDrawList(), default);
        var beside = GuideBeside(guide, width);
        var room = width - (2 * GuidePad) - (beside ? GridWide(guide) + 21 : 0);
        var words = 28 + (guide.Lines.Count * GuideLine) + (guide.Note.Length == 0 ? 0 : 4 + (pen.Wrap(plugin.Fonts.Note, guide.Note, room).Count * 18.9f)) + 28;
        var grid = GridTall(guide);
        return (2 * GuidePad) + (beside ? Math.Max(grid, words) : grid + 12 + words) - 4;
    }

    /// <summary>Which seed goes into which bed, in which order and in which soil. Returns how tall it is.</summary>
    private float DrawPlantGuide(Lettering pen, Func<uint, int> bags, PlanTask task, float x, float y, float width, Vector4? ground = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var guide = task.Guide!;
        var tall = GuideTall(guide, width);
        var beside = GuideBeside(guide, width);
        draw.AddRectFilled(pen.At(x, y), pen.At(x + width, y + tall), ImGui.GetColorU32(ground ?? Theme.Surface2), 11 * scale);
        var left = beside ? x + GuidePad + GridWide(guide) + 21 : x + GuidePad;
        var end = x + width - GuidePad;
        var line = y + GuidePad - 2;
        if (!beside)
        {
            pen.Write(fonts.Strong, left, line, 21, Theme.Text, pen.Fit(fonts.Strong, guide.Title, end - left));
            line += 28;
        }

        DrawGuideBeds(pen, guide, x + GuidePad, beside ? y + GuidePad : line, ground is null ? Theme.Surface : Theme.Surface2);
        if (beside)
        {
            pen.Write(fonts.Strong, left, line, 21, Theme.Text, pen.Fit(fonts.Strong, guide.Title, end - left));
            line += 28;
        }
        else
        {
            line += GridTall(guide) + 10;
        }

        foreach (var row in guide.Lines)
        {
            const float Picture = 20;
            var to = pen.Right(fonts.Note, end, line, GuideLine, Theme.Muted, row.Beds) - 10;
            if (row.Crop is { } crop)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(left, line + 3), Picture * scale);
            }
            else
            {
                draw.AddCircleFilled(pen.At(left + (Picture / 2), line + (GuideLine / 2)), 5.5f * scale, SoilInk(row.Item));
            }

            pen.Write(fonts.Body, left + Picture + 8, line, GuideLine, Theme.Text, pen.Fit(fonts.Body, plugin.Crops.Name(row.Item), to - left - Picture - 8));
            line += GuideLine;
        }

        if (guide.Note.Length > 0)
        {
            line += 4;
            foreach (var words in pen.Wrap(fonts.Note, guide.Note, end - left))
            {
                pen.Write(fonts.Note, left, line, 18.9f, Theme.Muted, words);
                line += 18.9f;
            }
        }

        // Whether it's all there, and the way to say that it's done when EstateKeeper didn't see it.
        const string Mark = "Mark as done";
        line += 4;
        var link = end - (Widgets.LinkWidth(Mark) / scale);
        ImGui.SetCursorScreenPos(pen.At(link, line + 1));
        var marks = Widgets.LinkText($"{Mark}##guide-{task.Homes[0].Id}-{guide.Planter.Place}", "For when you planted it and EstateKeeper didn't see it.", quiet: true);
#if TEST_COMMANDS
        Qa.TestHook.Press($"plan.mark.{task.Where}", ref marks);
#endif
        var missing = guide.Missing(bags);
        var (sign, tone) = missing.Count == 0 ? (FontAwesomeIcon.Check, Theme.Good) : (FontAwesomeIcon.ExclamationTriangle, Theme.Attention);
        var all = missing.Count == 0 ? "All in your bags" : $"Missing: {GoalWords.Listed([.. missing.Select(m => $"{Figure(m.Count)} {plugin.Crops.Name(m.Item)}")])}";
        pen.Icon(sign, left + 10, line + 10, 11, tone);
        var said = pen.Fit(fonts.Note, [all, $"{Figure(missing.Sum(m => m.Count))} missing"], link - 12 - left - 28);
        pen.Write(fonts.Note, left + 28, line, 20, tone, said);
        if (said != all && OnRow(pen.At(left, line), pen.At(link - 12, line + 20)))
        {
            Widgets.Tooltip(all);
        }

        if (marks)
        {
            MarkPlanted(task.Homes[0], guide);
        }

        return tall;
    }

    /// <summary>The beds of a patch as they lie, each with its number and what goes into it.</summary>
    private void DrawGuideBeds(Lettering pen, PlantGuide guide, float x, float y, Vector4 fill)
    {
        const float Picture = 31;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var (beds, across) = GridOf(guide);
        var place = guide.Pots ? "Flowerpot" : "Bed";
        for (var i = 0; i < beds.Length; i++)
        {
            var (left, top) = (x + (i % across * (GuideBed + GuideGap)), y + (i / across * (GuideBed + GuideGap)));
            var (min, max) = (pen.At(left, top), pen.At(left + GuideBed, top + GuideBed));
            if (beds[i] == 0)
            {
                pen.Icon(FontAwesomeIcon.RedoAlt, left + (GuideBed / 2), top + (GuideBed / 2), 13, Theme.Muted);
                continue;
            }

            var bed = guide.Beds.FirstOrDefault(b => b.Number == beds[i]);
            var stands = bed is null ? guide.Planter.Beds.Find(b => b.Number == beds[i])?.Growing : null;
            if (bed is null)
            {
                DashedRect(draw, min, max, 9 * scale, ImGui.GetColorU32(Theme.Middle), scale);
            }
            else
            {
                draw.AddRectFilled(min, max, ImGui.GetColorU32(fill), 9 * scale);
            }

            if ((bed?.Crop ?? stands) is { } crop)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(left + GuideBed - Picture - 4.5f, top + GuideBed - Picture - 4.5f), Picture * scale);
            }

            pen.Write(fonts.NoteStrong, left + 7, top + 3, 18.9f, bed is null ? Theme.Muted : Theme.Text, $"{beds[i]}");
            if (OnRow(min, max))
            {
                Widgets.Tooltip(bed is not null ? $"{place} {beds[i]}: {plugin.Crops.Name(bed.Crop.Seed)}\n{plugin.Crops.Name(bed.Soil)}" : stands is not null ? $"Bed {beds[i]}: {plugin.Crops.Name(stands)}\nStays as it is." : $"Bed {beds[i]} stays free.");
            }
        }
    }

    /// <summary>The player says that they planted a patch as its guide says.</summary>
    private void MarkPlanted(Estate home, PlantGuide guide)
    {
        var record = plugin.CrossPlans.Correct(c => c.Planted(home, guide));
        Corrected();
        OfferUndo($"Marked as planted: {HomeText.Name(home)}, {HeaderWords.Counted(guide.Beds.Count, guide.Pots ? "flowerpot" : "bed")}.", record);
    }

    // When a round would shop for the plan by itself. Players who garden by hand have no round.
    private string[] JoinsRound(PlanView view, GardenClock clock)
    {
        if (!plugin.Gardener.On || !plugin.Configuration.GardeningChoices().Plant || view.Stage is not { } stage)
        {
            return ["you start each trip yourself", "you start each trip"];
        }

        var days = stage.From <= clock.Now ? 0 : clock.Days(stage.From);
        return stage.Last ? ["or it joins your next round", "or with the next round"]
            : days == 0 ? [$"or it joins {clock.Today}'s round", $"or with {clock.Today}'s round"]
            : [$"or it joins the round on {(days < 7 ? clock.Weekday(stage.From) : clock.ShortDate(stage.From))}", $"or on {(days < 7 ? clock.Weekday(stage.From) : clock.ShortDate(stage.From))}"];
    }

    /// <summary>Opens the plans' own shopping lists, or Shopping's review of one trip for them.</summary>
    private void ShopForPlans(IEnumerable<CrossUse> uses, bool now)
    {
        plugin.Supplies.Follow(plugin.GardenTime.Now, atOnce: true);
        var lists = uses.Select(plugin.Supplies.ListOf).OfType<Core.Decorating.DecorProject>().ToList();
        if (lists.Count == 0)
        {
            return;
        }

        if (now)
        {
            plugin.ReviewLists([.. lists.Select(l => l.Id)]);
            return;
        }

        // Several lists are ticked together, so their trip is planned as one.
        SelectShoppingAlone(ShoppingSource.Of(lists[0]));
        if (!plugin.Shopping.Running)
        {
            plugin.Planner.SetExtras(lists[0].Id, lists.Skip(1).Select(l => l.Id));
        }

        ShowShoppingView(0);
        OpenPage(MainTab.Shopping);
    }

    // Whether gathering is what the player's own part goes on with now, so that its button is the one that stands out.
    private bool GathersMain(PlanView view) =>
        view is { Gathers: true, Waits: true, Use.FellShort: false } && plugin.Gathering is { Going: false, Missing: null } && !plugin.Shopping.Running && !RoundStarts(view, GardensNow());

    /// <summary>What another plugin gathers for the plan: how far it is and the way to stop it, or the button that starts it.</summary>
    private void DrawPlanGathering(PlanView view, GardenClock clock, Lettering pen, float y, float to)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var gathering = plugin.Gathering;
        var (mine, over) = (gathering.IsFor(view.Use), view.Use.FellShort);
        var order = mine ? gathering.Order : null;
        var going = mine && gathering.Going;
        var missing = gathering.Missing;

        // Why it can't start now, in place of when it does.
        var why = going ? null
            : missing is not null ? $"Needs {missing}."
            : gathering.Going ? "It's gathering for another plan."
            : plugin.Shopping.Running ? "Shopping is under way."
            : plugin.Rounds.Going || plugin.Gardener.Working ? "A round is under way."
            : view.Use.Rests ? "The plan is paused." : null;
        using var panel = Theme.OnPanel();
        using var low = new Widgets.Buttons(30);
        var words = going ? "Stop gathering" : over ? "Gather the rest" : "Gather now";
        var icon = going ? FontAwesomeIcon.Stop : FontAwesomeIcon.MapMarkerAlt;
        ImGui.SetCursorScreenPos(pen.At(TaskPad, y));
        bool clicked;
        using (ImRaii.Disabled(why is not null || (going && order!.Stopping)))
        {
            clicked = GathersMain(view) ? Widgets.PrimaryButton($"{words}##plan-gather", icon: icon) : Widgets.IconTextButton(icon, $"{words}##plan-gather");
        }

#if TEST_COMMANDS
        Qa.TestHook.Press("plan.gather", ref clicked, why ?? (order is null ? null : GatherPage.Stands(order)));
#endif
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(why ?? (going ? "What was gathered stays in your bags." : $"{GatherPage.Name} gathers what the next stage needs. You can stop it at any time."));
        }

        var after = TaskPad + (Widgets.IconTextButtonWidth(icon, words) / scale) + 13;
        var (ink, says) = going ? (Theme.Text, (IReadOnlyList<string>)[GatherPage.Stands(order!)])
            : missing is not null ? (Theme.Attention, [why!, "Plugin missing"])
            : why is null && mine && gathering.Refused is { } refused ? (Theme.Attention, [refused, refused.Split(". ")[0]])
            : over ? (Theme.Muted, GatherPage.Ended(order))
            : (Theme.Muted, plugin.Gardener.On && plugin.Configuration.GardeningChoices().Plant ? JoinsRound(view, clock) : [$"with {GatherPage.Name}"]);
        pen.Write(fonts.Note, after, y, 28, ink, pen.Fit(fonts.Note, says, to - after));
        if (!clicked || why is not null)
        {
            return;
        }

        if (going)
        {
            gathering.Stop(clock.Now);
        }
        else
        {
            gathering.Start([view.Use], clock.Now);
        }

        planViews.Clear();
    }

    private static float PlanSuppliesTall(PlanView view) => TaskHead + (Math.Max(1, view.Stage?.Items.Count ?? 0) * TaskRow) + 56 + (view.Gathers ? 44 : 0) + (view.ToBuy.Count == 0 ? 0 : 44);

    /// <summary>What the next stage takes, what has been spent so far, and the way to the shopping list.</summary>
    private void DrawPlanSupplies(PlanView view, GardenClock clock, float width, float tall)
    {
        const float Picture = 35, From = TaskPad + Picture + 13;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        CardGround(pen, width, tall);
        var room = width - (2 * TaskPad);
        var keeps = view.Use.Keeps;
        var from = keeps && view.Use is { Rests: false, Until: { } until } ? $"to {clock.Date(until)}" : view.Stage is not { } stage || view.Use.Rests ? string.Empty : stage.From <= clock.Now ? "now" : $"from {(clock.Days(stage.From) == 0 ? clock.Today : clock.Date(stage.From))}";
        var end = pen.Right(fonts.Note, width - TaskPad, 19, 22.5f, Theme.Muted, from) - 12;
        pen.Write(fonts.Stat, TaskPad, 19, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, view.Stage switch { _ when keeps => ["Supplies for this week", "Supplies"], null => ["Supplies"], { Last: true } => ["Still to buy"], _ => ["Supplies for the next stage", "Next supplies"] }, end - TaskPad));
        var y = TaskHead;
        if (view.Stage is null)
        {
            Widgets.Rule(pen.At(TaskPad, y), room * scale);
            pen.Write(fonts.Note, TaskPad, y, TaskRow, Theme.Muted, pen.Fit(fonts.Note, !keeps ? ["Everything it needs is planted."] : view.Use.Rests ? ["Nothing new is planted now."] : ["Everything for this week is planted.", "All planted"], room));
            y += TaskRow;
        }

        foreach (var (item, source) in (view.Stage?.Items ?? []).Zip(view.Sources))
        {
            Widgets.Rule(pen.At(TaskPad, y), room * scale);
            Widgets.PiecePicture(plugin.Crops.Icon(item.Item), pen.At(TaskPad, y + ((TaskRow - Picture) / 2)), Picture * scale);
            var has = item.Have >= item.Need;
            var to = pen.Right(fonts.Body, width - TaskPad, y, TaskRow, has ? Theme.Good : Theme.Text, $"{Figure(item.Have)} of {Figure(item.Need)}") - 8;
            if (has)
            {
                pen.Icon(FontAwesomeIcon.Check, to - 5, y + (TaskRow / 2), 11, Theme.Good);
                to -= 20;
            }

            var name = plugin.Crops.Name(item.Item);
            var (said, about) = (pen.Fit(fonts.Strong, name, to - From), pen.Fit(fonts.Note, [source, source.Split(", ")[0]], to - From));
            pen.Write(fonts.Strong, From, y + 4.5f, 20, Theme.Text, said);
            pen.Write(fonts.Note, From, y + 24, 18.9f, Theme.Muted, about);
            if ((said != name || about != source) && OnRow(pen.At(TaskPad, y), pen.At(width - TaskPad, y + TaskRow)))
            {
                Widgets.Tooltip($"{name}\n{source}");
            }

            y += TaskRow;
        }

        // What it cost so far, held against what it may cost.
        Widgets.Rule(pen.At(TaskPad, y), room * scale);
        y += 9;
        var limit = view.Use.Limits is { Gil: < long.MaxValue and var most } ? most : (long?)null;
        var over = view.Spent > limit;
        var spent = pen.Right(fonts.NoteStrong, width - TaskPad, y, 20, over ? Theme.Attention : Theme.Text, $"{Figure(view.Spent)}{(limit is { } may ? $" of {Figure(may)}" : string.Empty)} {Lettering.Coin}") - 10;
        pen.Write(fonts.Note, TaskPad, y, 20, Theme.Muted, pen.Fit(fonts.Note, view.Use.Month is { } month ? [$"Spent in {clock.MonthName(month.From)}", "Spent"] : ["Spent so far", "Spent"], spent - TaskPad));
        if (limit is > 0 and var whole)
        {
            draw.AddRectFilled(pen.At(TaskPad, y + 25), pen.At(width - TaskPad, y + 31), ImGui.GetColorU32(Theme.Surface2), 3 * scale);
            if (view.Spent > 0)
            {
                draw.AddRectFilled(pen.At(TaskPad, y + 25), pen.At(TaskPad + Math.Max(6, room * Math.Min(1f, (float)((double)view.Spent / whole))), y + 31), ImGui.GetColorU32(over ? Theme.Attention : Theme.Plain), 3 * scale);
            }
        }

        y += 45;
        if (view.Gathers)
        {
            DrawPlanGathering(view, clock, pen, y, width - TaskPad);
            y += 44;
        }

        if (view.ToBuy is { Count: > 0 } toBuy)
        {
            // While Shopping buys for the plan the trip can start here, or with the round that needs the supplies.
            var shops = plugin.Supplies.BuysFor(view.Use);
            var list = shops ? "Shop now" : "Shopping list";
            using var panel = Theme.OnPanel();
            using var low = new Widgets.Buttons(30);
            ImGui.SetCursorScreenPos(pen.At(TaskPad, y));

            // One button stands out. A round that shops by itself goes first.
            var clicked = view.Waits && !GathersMain(view) && !RoundStarts(view, GardensNow()) ? Widgets.PrimaryButton($"{list}##plan-shop", icon: FontAwesomeIcon.ShoppingCart) : Widgets.IconTextButton(FontAwesomeIcon.ShoppingCart, $"{list}##plan-shop");
#if TEST_COMMANDS
            Qa.TestHook.Press("plan.shop", ref clicked, shops ? "now" : null);
#endif
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(shops ? "Opens Shopping's review. Nothing is bought until you start it." : keeps ? "The plan keeps a shopping list for this week. This opens it." : "The plan keeps a shopping list for its next stage. This opens it.");
            }

            var after = TaskPad + (Widgets.IconTextButtonWidth(FontAwesomeIcon.ShoppingCart, list) / scale) + 13;
            pen.Write(fonts.Note, after, y, 28, Theme.Muted, pen.Fit(fonts.Note, shops ? JoinsRound(view, clock) : ["where to buy, and at what price", "places and prices"], width - TaskPad - after));
            if (clicked)
            {
                ShopForPlans([view.Use], shops);
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }
}
