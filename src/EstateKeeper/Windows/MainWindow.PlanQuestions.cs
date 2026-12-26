using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// What the plans' pages ask (Renomaly approved the mock-ups, 2026-12-25): where a new plan goes among the others, what
/// another order would change, what a pause does with the beds, and what a plan may do by itself.
/// </summary>
internal sealed partial class MainWindow
{
    private const string PlanStart = "plan-start", PlanMove = "plan-move", PlanPause = "plan-pause", PlanLimits = "plan-limits", PlanChanged = "plan-changed", PlanOk = "plan-ok", PlanFork = "plan-fork";

    // How many weeks later than expected a plan can be allowed to be done.
    private static readonly int[] LaterWeeks = [1, 2, 3, 4, 8];

    // The question to open, and the plan it's about.
    private string? planAsked;
    private CrossUse? planAbout;

    // A new plan with the places it can go to, and how it goes there. The dates are worked out beside the game.
    private (CrossAim Aim, IReadOnlyList<(CrossPlace Place, CrossUse Use)> Places, IReadOnlyList<Estate> Apart, Task<IReadOnlyList<PlaceDates>> Dates)? planStart;
    private CrossPlace startPlace;

    // Another order, and what it changes.
    private (IReadOnlyList<CrossUse> Order, CrossUse Gets, IReadOnlyList<(uint Item, int Count)> Items, Task<(IReadOnlyList<(CrossUse Use, CrossDates? Dates)> Was, IReadOnlyList<(CrossUse Use, CrossDates? Dates)> Now)> Dates)? planMove;

    private bool pauseKeepsBeds;

    // How the player wants a plan to go on whose cross keeps failing, or null until they say.
    private CrossOnward? forkWay;

    // What the player is changing about a plan's limits, and what the plan is likely to need.
    private CrossLimits limitsNow = new();

    // Who buys the plan's supplies from now on, or null while the question leaves that as it is.
    private bool? limitsShop;

    // Whether another plugin is to gather for it, or null while that isn't changed.
    private bool? limitsGather;

    // How it's to fertilise from now on, or null while that isn't changed.
    private CrossFeeding? limitsFeeds;
    private long? limitsCost;

    /// <summary>How a new plan goes in one place, and how many days later the others are done.</summary>
    private sealed record PlaceDates(CrossDates? Dates, IReadOnlyList<(CrossUse Use, int? Later)> Others);

    private IReadOnlyList<CrossUse> PlansGoing => [.. plugin.CrossPlans.All.Where(u => u is { DoneAt: null, Away: false })];

    private void AskPlan(string question, CrossUse use) => (planAsked, planAbout) = (question, use);

    /// <summary>Draws the question about a plan that's open, if there is one.</summary>
    private void DrawPlanQuestions(DateTimeOffset now)
    {
        if (planAsked is { } asked && planAbout is { } use)
        {
            planAsked = null;
            if (asked == PlanLimits)
            {
                limitsNow = use.Limits is { } limits ? new() { Gil = limits.Gil, Each = limits.Each, Homes = [.. limits.Homes], DoneBy = limits.DoneBy } : new() { DoneBy = now + CrossLimits.Later };
                limitsCost = use.Costs;
            }

            (limitsShop, limitsGather, limitsFeeds) = (null, null, null);
            (pauseKeepsBeds, forkWay) = (false, use.Fork?.Best);
            Question.Open(asked);
        }

        // The notice about gathering stands in the limits' place until it's answered.
        if (Question.IsOpen(GatherNotice))
        {
            DrawGatherNotice();
            if (!Question.IsOpen(GatherNotice))
            {
                Question.Open(PlanLimits);
            }

            return;
        }

        DrawMovePlan(now);
        if (planAbout is { } about && plugin.CrossPlans.All.Contains(about))
        {
            var clock = new GardenClock(now, TimeZoneInfo.Local);
            DrawPausePlan(about, now);
            DrawPlanLimits(about, clock);
            DrawPlanChanged(about, clock);
            DrawPlanOk(about, clock);
            DrawPlanFork(about, clock);
        }
    }

    /// <summary>Starts a plan, and first asks where it goes when others are under way.</summary>
    private void AskToStart(CrossWay way, double day, GrowWish wish, DateTimeOffset now)
    {
        var plans = plugin.CrossPlans;
        var homes = GrowHomes(now);
        var others = PlansGoing;
        if (others.Count == 0)
        {
            StartPlan(plans.New(way, day, wish, homes, now), first: false, now);
            return;
        }

        // Gardens that no plan uses, when there's a choice.
        var used = plans.Shares(now).Plans.SelectMany(p => p.Progress.Patches.Select(a => a.Home)).ToHashSet();
        List<Estate> apart = [.. homes.Where(h => !used.Contains(h.Id))];
        List<(CrossPlace Place, CrossUse Use)> places = [(CrossPlace.After, plans.New(way, day, wish, homes, now)), (CrossPlace.Before, plans.New(way, day, wish, homes, now))];
        if (apart.Count > 0 && apart.Count < homes.Count)
        {
            places.Add((CrossPlace.Apart, plans.New(way, day, wish, apart, now)));
        }

        // The courses read everything now, and are worked out beside the game. What the player's other characters grow stays in its beds.
        List<CrossUse> theirs = [.. plans.All.Where(u => u is { DoneAt: null, Away: true })];
        var before = plans.Course(now, [.. others, .. theirs]);
        List<CrossCourse> courses = [.. places.Select(p => plans.Course(now, p.Place == CrossPlace.Before ? [p.Use, .. others, .. theirs] : [.. others, p.Use, .. theirs]))];
        var dates = Task.Run(() =>
        {
            var was = before.Dates();
            return (IReadOnlyList<PlaceDates>)[.. places.Select((place, n) =>
            {
                var first = place.Place == CrossPlace.Before;
                var all = courses[n].Dates(use => first || use == place.Use);
                return new PlaceDates(all[first ? 0 : others.Count], first ? [.. others.Select((o, i) => (o, CrossOrder.Later(was[i], all[i + 1])))] : []);
            })];
        });
        (planStart, startPlace) = ((wish.Aim, places, apart, dates), CrossPlace.After);
        Question.Open(PlanStart);
    }

    private void StartPlan(CrossUse use, bool first, DateTimeOffset now)
    {
        (use.Shops, use.GathersForMe) = (GrowShops, GrowForMe);
        plugin.CrossPlans.Start(use, first ? 0 : plugin.CrossPlans.All.Count, now);
        GardenChanged();
        OpenPlan(use);
    }

    /// <summary>Asks where a new plan goes among the others, with what each place means for its dates and theirs.</summary>
    private void DrawStartPlan(DateTimeOffset now)
    {
        if (planStart is not { } start)
        {
            return;
        }

        var names = plugin.Crops.Names;
        var open = true;
        using (var question = Question.Ask(PlanStart, $"Start {CrossPage.TitleOf(start.Aim, names)}", 440, ref open))
        {
            if (!question)
            {
                planStart = open ? planStart : null;
                return;
            }

            Question.Explain("A bed, seed or soil belongs to one plan at a time.");
            ImGuiHelpers.ScaledDummy(2f);
            var clock = new GardenClock(now, TimeZoneInfo.Local);
            var others = PlansGoing;
            var dates = start.Dates.IsCompletedSuccessfully ? start.Dates.Result : null;
            for (var i = 0; i < start.Places.Count; i++)
            {
                var place = start.Places[i].Place;
                var about = dates is { } known ? CrossOrder.About(place, known[i].Dates, known[i].Others, names, clock) : start.Dates.IsCompleted ? "No dates available" : "Calculating dates…";
                if (DrawPlanChoice($"start.{place}", CrossOrder.NameOf(place, others, start.Apart, names), about, startPlace == place))
                {
                    startPlace = place;
                }
            }

            if (Question.Answers(("Start plan", Answer.Next)) is null)
            {
                return;
            }

            Question.Close();
        }

        planStart = null;
        StartPlan(start.Places.First(p => p.Place == startPlace).Use, startPlace == CrossPlace.Before, now);
    }

    /// <summary>Moves a plan, and first says what that changes when something of it is still to grow.</summary>
    /// <param name="place">Where it is, from 0.</param>
    /// <param name="by">1 for down, -1 for up.</param>
    /// <param name="now">The time now.</param>
    private void AskToMove(int place, int by, DateTimeOffset now)
    {
        var plans = plugin.CrossPlans;
        List<CrossUse> was = [.. plans.All], order = [.. was];
        (order[place], order[place + by]) = (order[place + by], order[place]);
        var (gets, gives) = by < 0 ? (was[place], was[place + by]) : (was[place + by], was[place]);
        if (gets is { DoneAt: not null } or { Rests: true } || gives is { DoneAt: not null } or { Rests: true })
        {
            plans.Put(order, now);
            GardenChanged();
            return;
        }

        var items = CrossOrder.Items(gets, plans.Shares(now), new CrossShares(order, plans.Homes, plans.Owned, now));
        var (before, after) = (plans.Course(now), plans.Course(now, order));
        planMove = (order, gets, items, Task.Run(() =>
        {
            var (old, next) = (before.Dates(), after.Dates());
            return ((IReadOnlyList<(CrossUse, CrossDates?)>)[.. was.Select((u, i) => (u, old[i]))], (IReadOnlyList<(CrossUse, CrossDates?)>)[.. order.Select((u, i) => (u, next[i]))]);
        }));
        Question.Open(PlanMove);
    }

    /// <summary>Shows what another order changes, before anything moves.</summary>
    private void DrawMovePlan(DateTimeOffset now)
    {
        if (planMove is not { } move)
        {
            return;
        }

        const float Row = 62, Picture = 42;
        var open = true;
        using var question = Question.Ask(PlanMove, "Change the order?", 440, ref open);
        if (!question)
        {
            planMove = open ? planMove : null;
            return;
        }

        Question.Explain("Crops that are already growing aren't affected.");
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        var names = plugin.Crops.Names;
        var dates = move.Dates.IsCompletedSuccessfully ? move.Dates.Result : default;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var y = 4f;
        for (var i = 0; i < move.Order.Count; i++)
        {
            var use = move.Order[i];
            if (use.DoneAt is not null || use.Away)
            {
                continue;
            }

            Widgets.Rule(pen.At(0, y), width * scale);
            var middle = y + (Row / 2);
            DrawPlanNumber(pen, 0, middle, i, PlanInk(use, i));
            Widgets.PiecePicture(Crops.Find(use.Target) is { } crop ? plugin.Crops.Icon(crop) : 0, pen.At(33, middle - (Picture / 2)), Picture * scale);
            const float From = 33 + Picture + 13;
            var (was, then) = dates.Was is null ? (null, null) : (dates.Was.First(d => d.Use == use).Dates, dates.Now[i].Dates);
            var (shift, tone) = CrossOrder.Shift(CrossOrder.Later(was, then));
            var end = pen.Right(fonts.Strong, width, middle - 10.5f, 21, Theme.Quiet(tone), shift) - 12;
            pen.Write(fonts.Strong, From, middle - 20.5f, 21, Theme.Text, pen.Fit(fonts.Strong, CrossPage.TitleOf(use, names), end - From));
            if (was is null || then is null)
            {
                pen.Write(fonts.Note, From, middle + 1, 18.9f, Theme.Muted, use.Paused ? "Paused" : move.Dates.IsCompleted ? "No date available" : "Calculating dates…");
            }
            else
            {
                var x = pen.Write(fonts.Note, From, middle + 1, 18.9f, Theme.Muted, clock.ShortDate(was.Early)) + 5;
                pen.Icon(FontAwesomeIcon.LongArrowAltRight, x + 6, middle + 10.5f, 10.5f, Theme.Muted);
                pen.Write(fonts.Note, x + 17, middle + 1, 18.9f, Theme.Text, clock.ShortDate(then.Early));
            }

            y += Row;
        }

        Widgets.Rule(pen.At(0, y), width * scale);
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 6) * scale);
        if (dates.Was is not null && CrossOrder.Gets(move.Items, CrossOrder.Patches(move.Gets, dates.Was, dates.Now), plugin.Crops.Name, clock) is { Length: > 0 } gets)
        {
            Question.Tell($"Goes to {CrossPage.TitleOf(move.Gets, names)}:");
            Question.Explain(gets);
        }

        if (Question.Answers(("Keep the order", Answer.Plain), ("Change the order", Answer.Next)) is not { } answer)
        {
            return;
        }

        planMove = null;
        Question.Close();
        if (answer == 1)
        {
            // A plan may have ended while the player was reading.
            plugin.CrossPlans.Put([.. move.Order.Where(plugin.CrossPlans.All.Contains)], now);
            GardenChanged();
        }
    }

    /// <summary>Pauses a plan or goes on with it. When there are others, the player says what becomes of its beds.</summary>
    private void TurnPlan(CrossUse use, DateTimeOffset now)
    {
        if (!use.Paused && PlansGoing.Count > 1)
        {
            AskPlan(PlanPause, use);
            return;
        }

        (use.Paused, use.KeepsBeds) = (!use.Paused, false);
        plugin.CrossPlans.Changed(now);
        GardenChanged();
    }

    private void DrawPausePlan(CrossUse use, DateTimeOffset now)
    {
        var open = true;
        using var question = Question.Ask(PlanPause, $"Pause {CrossPage.TitleOf(use, plugin.Crops.Names)}?", 420, ref open);
        if (!question)
        {
            return;
        }

        Question.Explain("Its crops are still watered and harvested.");
        ImGuiHelpers.ScaledDummy(2f);
        var progress = new CrossProgress(use, plugin.CrossPlans.Homes, now);
        var beds = progress.Patches.Sum(p => plugin.CrossPlans.Homes.FirstOrDefault(h => h.Id == p.Home)?.Garden?.Planters.Find(a => a.Kind != PlanterKind.Flowerpot && a.Number == p.Patch) is { } planter ? Garden.BedsIn(planter.Kind) : 0);
        if (DrawPlanChoice("pause.lend", "Let other plans use its free beds", "Its seeds and soil stay reserved", !pauseKeepsBeds))
        {
            pauseKeepsBeds = false;
        }

        if (DrawPlanChoice("pause.keep", "Keep its beds empty", $"{HeaderWords.Capital(HeaderWords.Counted(beds, "bed"))}, seeds and soil stay reserved", pauseKeepsBeds))
        {
            pauseKeepsBeds = true;
        }

        DrawPauseStores(use, progress, now);
        if (Question.Answers(("Pause plan", Answer.Next)) is null)
        {
            return;
        }

        (use.Paused, use.KeepsBeds) = (true, pauseKeepsBeds);
        plugin.CrossPlans.Changed(now);
        GardenChanged();
        Question.Close();
    }

    /// <summary>Takes a plan out of use. What grows for it stays in its beds.</summary>
    private void StopPlan(CrossUse use, DateTimeOffset now)
    {
        List<CrossUse> before = [.. plugin.CrossPlans.All];
        var title = CrossPage.TitleOf(use, plugin.Crops.Names);
        var data = plugin.Store.Data;
        var list = data.DecorProjects.Find(p => p.PlanId == use.Id)?.Id;
        var keeps = list is not null && data.Wishlist.Exists(w => w.ProjectId == list) ? " Its shopping list is yours to keep or delete." : string.Empty;
        plugin.CrossPlans.Put([.. before.Where(u => u != use)], now);
        GardenChanged();
        openPlan = null;
        OfferUndo(use.DoneAt is null ? $"Plan stopped: {title}. Its crops stay in their beds.{keeps}" : $"Plan removed: {title}.", () =>
        {
            NextSupplies.Return(data, use, list);
            plugin.CrossPlans.Put(before, plugin.GardenTime.Now);
            GardenChanged();
        });
    }

    /// <summary>What a plan may do by itself after a harvest. Beyond that it asks.</summary>
    private void DrawPlanLimits(CrossUse use, GardenClock clock)
    {
        var open = true;
        using var question = Question.Ask(PlanLimits, "Plan limits", 420, ref open);
        if (!question)
        {
            return;
        }

        const float Field = 122;
        var scale = ImGuiHelpers.GlobalScale;
        Question.Explain($"{CrossPage.TitleOf(use, plugin.Crops.Names)}. The plan asks before it goes beyond these.");
        var (gil, each) = (limitsNow.Gil, limitsNow.Each);
        LimitRow("Spend up to", limitsCost is { } cost ? $"Expected: {cost:N0}" : string.Empty, Field, () => Widgets.GilInput("##limit-gil", ref gil, Field * scale));
        LimitRow("Ask before items dearer than", "For one seed or soil", Field, () => Widgets.GilInput("##limit-each", ref each, Field * scale));
        (limitsNow.Gil, limitsNow.Each) = (gil, each);

        // Its own gardens, and all others where it may grow.
        List<Estate> homes = [.. plugin.CrossPlans.Homes.Where(h => h.Garden is { } garden && garden.Planters.Exists(p => p.Kind != PlanterKind.Flowerpot) && (limitsNow.Homes.Contains(h.Id) || plugin.CrossPlans.Plants(h)))];
        List<Estate> chosen = [.. homes.Where(h => limitsNow.Homes.Contains(h.Id))];
        var where = chosen is [var only] ? HomeText.Name(only) : HeaderWords.Capital(HeaderWords.Counted(chosen.Count, "garden"));
        LimitRow("Grow in", string.Empty, Widgets.PlainComboWidth(where) / scale, () =>
        {
            using var list = Widgets.PlainCombo("##limit-homes", where, ImGuiComboFlags.HeightLarge);
            foreach (var home in list ? homes : [])
            {
                var on = limitsNow.Homes.Contains(home.Id);
                if (Widgets.Checkbox($"{HomeText.Name(home)}##limit-{home.Id}", ref on) && (on || chosen.Count > 1))
                {
                    limitsNow.Homes = [.. on ? limitsNow.Homes.Append(home.Id) : limitsNow.Homes.Where(h => h != home.Id)];
                }
            }
        });

        var done = clock.Date(limitsNow.DoneBy);
        var behind = BehindOf(use, clock);
        LimitRow("Ready by", use is { Early: { } early, Late: { } late } ? $"Expected: {clock.Between(early + behind, late + behind)}" : string.Empty, Widgets.PlainComboWidth(done) / scale, () =>
        {
            using var list = Widgets.PlainCombo("##limit-done", done);
            foreach (var weeks in list ? LaterWeeks : [])
            {
                var day = (use.Late ?? clock.Now) + behind + TimeSpan.FromDays(7 * weeks);
                if (ImGui.Selectable($"{clock.Date(day)} ({HeaderWords.Counted(weeks, "week")} later)", clock.Date(day) == done))
                {
                    limitsNow.DoneBy = day;
                }
            }
        });
        var buys = limitsShop ?? plugin.Supplies.BuysFor(use);
        LimitRow("Supplies", string.Empty, Widgets.SegmentSwitchWidth([new("I'll buy them"), new("Buy them for me")]) / scale, () => limitsShop = DrawSupplyChoice("limit-supplies", buys) ?? limitsShop);
        if (use.Gathers)
        {
            var forMe = limitsGather ?? use.GathersForMe;
            LimitRow("Gathering", string.Empty, Widgets.SegmentSwitchWidth([new("I'll gather"), new("Gather for me")]) / scale, () => limitsGather = DrawGatherChoice("limit-gather", forMe ? 2 : 1, null) is { } which ? which == 2 : limitsGather);
        }

        var feeds = limitsFeeds ?? use.Strategy.Feeds;
        LimitRow("Fertiliser", string.Empty, Widgets.SegmentSwitchWidth(FeedChoices(string.Empty)) / scale, () => limitsFeeds = DrawFeedChoice("limit-feeds", feeds) ?? limitsFeeds);
        LimitRow("Use what another plan keeps", string.Empty, ImGui.CalcTextSize("Always asks").X / scale, () => ImGui.TextColored(Theme.Muted, "Always asks"), centred: true);
        if (Question.Answers(("Save limits", Answer.Next)) is null)
        {
            return;
        }

        use.Limits = limitsNow;
        (use.Shops, use.GathersForMe) = (limitsShop ?? use.Shops, limitsGather ?? use.GathersForMe);
        if (limitsFeeds is { } fed)
        {
            use.Feed(fed);
        }

        CrossLimits.Recheck(use);
        limitsNow = new();
        plugin.CrossPlans.Changed(clock.Now);
        GardenChanged();
        Question.Close();
    }

    // A limit's name with what's expected under it, and its field at the right.
    private void LimitRow(string name, string note, float room, Action field, bool centred = false)
    {
        const float Row = 54;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        Widgets.Rule(pen.At(0, 0), width * scale);
        var end = width - room - 12;
        if (note.Length == 0)
        {
            pen.Write(fonts.Body, 0, 0, Row, Theme.Text, pen.Fit(fonts.Body, name, end));
        }
        else
        {
            pen.Write(fonts.Body, 0, (Row / 2) - 21, 22, Theme.Text, pen.Fit(fonts.Body, name, end));
            pen.Write(fonts.Note, 0, Row / 2, 18.9f, Theme.Muted, pen.Fit(fonts.Note, note, end));
        }

        var tall = (centred ? ImGui.GetTextLineHeight() : ImGui.GetFrameHeight()) / scale;
        ImGui.SetCursorScreenPos(pen.At(width - room, (Row - tall) / 2));
        field();
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, Row - (ImGui.GetStyle().ItemSpacing.Y / scale)) * scale);
    }

    /// <summary>What the last harvest changed, item by item.</summary>
    private void DrawPlanChanged(CrossUse use, GardenClock clock)
    {
        var open = true;
        using var question = Question.Ask(PlanChanged, CrossPage.News(use, NameOfHome, plugin.Crops.Names, clock) is { Title.Length: > 0 } news ? news.Title : "Plan adjusted after harvest", 440, ref open);
        if (!question)
        {
            return;
        }

        if (use.News is not { } last)
        {
            Question.Close();
            return;
        }

        Question.Explain(last.Buys > 0 ? $"Market board, {clock.Date(last.At)}" : $"{NameOfHome(last.Home) ?? "Harvested"}, {clock.Date(last.At)}");
        var rows = CrossPage.Changes(use, NameOfHome, plugin.Crops.Names, clock, BehindOf(use, clock));
        DrawPlanDeeds(rows);
        if (rows.All(r => r.Tone != Tone.Attention))
        {
            Question.Explain("All changes are within the plan's limits.");
        }

        switch (Question.Answers(("Plan limits", Answer.Plain), ("Done", Answer.Next)))
        {
            case 0:
                Question.Close();
                AskPlan(PlanLimits, use);
                break;
            case 1:
                last.Seen = true;
                plugin.Store.Save();
                Question.Close();
                break;
        }
    }

    /// <summary>What a plan would do beyond its limits, and the player's answer to it.</summary>
    private void DrawPlanOk(CrossUse use, GardenClock clock)
    {
        var open = true;
        using var question = Question.Ask(PlanOk, "This plan needs your OK", 440, ref open);
        if (!question)
        {
            return;
        }

        if (use.Asks is not { } change)
        {
            Question.Close();
            return;
        }

        if (CrossPage.Changes(use, NameOfHome, plugin.Crops.Names, clock) is [var first, ..])
        {
            Question.Explain(first.Title);
        }

        var behind = BehindOf(use, clock);
        var rows = PlanAsks(use, clock);
        DrawPlanDeeds(rows);
        Question.Explain("Until then, its crops are watered and harvested, and nothing new is planted.");
        var asks = rows.Count(r => r.Tone == Tone.Attention);
        var allow = asks switch { <= 1 => "Allow", 2 => "Allow both", _ => $"Allow all {HeaderWords.Spelled(asks)}" };
        List<(string Words, Answer Does)> answers = [("Pause plan", Answer.Plain)];
        if (change.Slower is { } slower)
        {
            answers.Add(($"Go slower, ready {clock.Between(slower.Early + behind, slower.DoneBy + behind)}", Answer.Plain));
        }

        answers.Add((allow, Answer.Next));
        if (Question.Answers([.. answers]) is not { } pressed)
        {
            return;
        }

        Question.Close();
        if (pressed == 0)
        {
            TurnPlan(use, clock.Now);
            return;
        }

        CrossLimits.Allow(use, slower: pressed < answers.Count - 1, behind);
        if (use.News is { } news)
        {
            news.Seen = true;
        }

        plugin.CrossPlans.Changed(clock.Now);
        GardenChanged();
    }

    /// <summary>The ways on from a cross that keeps failing, or from where another way has become better (mock-up approved by Renomaly, 2026-12-26).</summary>
    private void DrawPlanFork(CrossUse use, GardenClock clock)
    {
        var open = true;
        var names = plugin.Crops.Names;
        var (title, _, text) = CrossPage.Fork(use, names);
        using var question = Question.Ask(PlanFork, title.Length > 0 ? title : "How this plan goes on", 440, ref open);
        if (!question)
        {
            return;
        }

        if (use.Fork is not { } fork)
        {
            Question.Close();
            return;
        }

        Question.Explain(text);
        var behind = BehindOf(use, clock);
        foreach (var way in fork.Ways)
        {
            var works = way.Lacks == 0;
            if (DrawPlanChoice($"way-{way.Kind}", CrossPage.NameOf(use, way), CrossPage.About(use, way, names, plugin.Crops.Name, clock, behind), forkWay == way.Kind, fork.Best == way.Kind ? "Recommended" : string.Empty, works))
            {
                forkWay = way.Kind;
            }
        }

        Question.Explain(CrossPage.Foot(use));

        // Where nothing is recommended, the player chooses first.
        var chosen = fork.Ways.Find(w => w.Kind == forkWay && w.Lacks == 0);
        List<(string Words, Answer Does)> answers = [("Pause plan", Answer.Plain)];
        if (chosen is not null)
        {
            answers.Add(("Continue", Answer.Next));
        }

        if (Question.Answers([.. answers]) is not { } pressed)
        {
            return;
        }

        Question.Close();
        if (pressed == 0)
        {
            TurnPlan(use, clock.Now);
            return;
        }

        plugin.CrossPlans.GoOn(use, chosen!, clock.Now);
        GardenChanged();
    }

    // Lines of a question about a plan: a sign, what it is, and what it's held against.
    private void DrawPlanDeeds(IReadOnlyList<TendDeed> rows)
    {
        const float Row = 52, Sign = 30;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var y = 4f;
        foreach (var row in rows)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            var icon = row.Tone switch { Tone.Attention or Tone.Lost => FontAwesomeIcon.Exclamation, Tone.Good => FontAwesomeIcon.Check, Tone.Pending => FontAwesomeIcon.Plus, _ => FontAwesomeIcon.Seedling };
            pen.Icon(icon, 9, y + (Row / 2), 13.5f, Theme.Quiet(row.Tone));
            var (title, about) = (pen.Fit(fonts.Strong, row.Title, width - Sign), pen.Fit(fonts.Note, row.About, width - Sign));
            pen.Write(fonts.Strong, Sign, y + (Row / 2) - 20.5f, 21, Theme.Text, title);
            pen.Write(fonts.Note, Sign, y + (Row / 2) + 0.5f, 18.9f, Theme.Muted, about);
            if ((title != row.Title || about != row.About) && OnRow(pen.At(0, y), pen.At(width, y + Row)))
            {
                Widgets.Tooltip($"{row.Title}\n{row.About}");
            }

            y += Row;
        }

        Widgets.Rule(pen.At(0, y), width * scale);
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 4) * scale);
    }

    /// <summary>One of several answers to choose from, with what it means under it. Returns true when clicked.</summary>
    private bool DrawPlanChoice(string id, string title, string line, bool on, string tag = "", bool works = true)
    {
        const float Pad = 11, Ring = 9, From = 42;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var tagged = tag.Length == 0 ? 0 : pen.Width(fonts.NoteStrong, tag) + 12;
        var names = pen.Wrap(fonts.Strong, title, width - From - Pad - tagged);
        var lines = pen.Wrap(fonts.Note, line, width - From - Pad);
        var tall = (2 * Pad) + (names.Count * 21) + (lines.Count * 18.9f) - 2;
        var clicked = ImGui.InvisibleButton($"##plan-choice-{id}", new Vector2(width, tall) * scale) && works;
#if TEST_COMMANDS
        Qa.TestHook.Press($"plan.{id}", ref clicked, on);
#endif
        var hovered = ImGui.IsItemHovered() && works;
        var (min, max) = (pen.At(0, 0), pen.At(width, tall));
        if (on || hovered)
        {
            draw.AddRectFilled(min, max, ImGui.GetColorU32(on ? Theme.Surface3 : Theme.Surface2), 12 * scale);
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(min, max, 12 * scale);
        var ring = pen.At(Pad + 3 + Ring, Pad + 10);
        draw.AddCircle(ring, (Ring - 1) * scale, ImGui.GetColorU32(on ? Theme.Plain : Theme.Muted), 0, 2 * scale);
        if (on)
        {
            draw.AddCircleFilled(ring, 4.5f * scale, ImGui.GetColorU32(Theme.Plain));
        }

        if (tagged > 0)
        {
            pen.Right(fonts.NoteStrong, width - Pad, Pad - 1, 21, Theme.Good, tag);
        }

        var y = Pad - 1;
        foreach (var words in names)
        {
            pen.Write(fonts.Strong, From, y, 21, works ? Theme.Text : Theme.Muted, words);
            y += 21;
        }

        foreach (var words in lines)
        {
            pen.Write(fonts.Note, From, y, 18.9f, on ? Theme.Text : Theme.Muted, words);
            y += 18.9f;
        }

        return clicked;
    }
}
