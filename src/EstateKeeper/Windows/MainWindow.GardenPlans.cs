using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Gardening's plans (Renomaly approved the mock-ups, 2026-12-25): the crossbreeding plans the player uses, and the way to
/// a new one.
/// </summary>
internal sealed partial class MainWindow
{
    private const int PlansAgainMs = 500;

    // The least width with two columns beside each other, and the least where a calendar can be read.
    private const float PlansBeside = 860, CalendarFrom = 700;

    // What's kept for the plans, with all the player owns counted, as it was a moment ago.
    private (long At, CrossShares Shares, IReadOnlyList<CrossUse> For)? plansNow;

    // The plan whose page is open, or null for all of them.
    private CrossUse? openPlan;

    private bool HasCrosses => plugin.Crops.Crosses.Crossed.Any() || plugin.CrossPlans.All.Count > 0;

    private HeaderWords PlansWords => CrossPage.Heading([.. plugin.CrossPlans.All], plugin.Crops.Names);

    /// <summary>Gets the plan to show: the one the player opened, or the only one there is.</summary>
    private CrossUse? PlanOpen => plugin.CrossPlans.All is var all && openPlan is { } open && all.Contains(open) ? open : all.Count == 1 ? all[0] : null;

    private void OpenPlan(CrossUse use)
    {
        openPlan = use;
        OpenPage(MainTab.GardenPlans);
    }

    private CrossShares PlansNow(DateTimeOffset now)
    {
        var ticks = Environment.TickCount64;
        var all = plugin.CrossPlans.All;
        if (plansNow is { } known && ticks - known.At < PlansAgainMs && known.For.SequenceEqual(all))
        {
            return known.Shares;
        }

        var shares = plugin.CrossPlans.Shares(now);
        plansNow = (ticks, shares, [.. all]);
        return shares;
    }

    private void DrawGardenPlans(DateTimeOffset now)
    {
        if (!GoesOn("plans"))
        {
            return;
        }

        if (plugin.CrossPlans.All.Count == 0)
        {
            DrawNoPlans();
        }
        else if (PlanOpen is { } use)
        {
            DrawOnePlan(use, PlansNow(now), now);
        }
        else
        {
            DrawAllPlans(PlansNow(now), now);
        }

        DrawPlanQuestions(now);
        DrawUndo();
    }

    private void DrawNoPlans()
    {
        DrawGardenActionsHere();
        Space(46);
        using (plugin.Fonts.Heading.Push())
        {
            Widgets.CentredText(Theme.Pale, "No growing plans yet");
        }

        Space(6);
        Widgets.CentredText(Theme.Muted, "Choose a crop, and EstateKeeper works out how to grow it, what it costs and what to do each day.");
        if (plugin.Crops.Crosses.Crossed.Any())
        {
            Space(14);
            DrawFirstPlan();
        }

        DrawFootView();
    }

    /// <summary>The button to the first plan, in the middle of an empty page.</summary>
    private void DrawFirstPlan()
    {
        const string Create = "Create growing plan";
        var wide = Widgets.IconTextButtonWidth(FontAwesomeIcon.Plus, Create);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - wide) / 2));
        var clicked = Widgets.PrimaryButton($"{Create}##first-plan", icon: FontAwesomeIcon.Plus);
        LightAct("new-plan");
#if TEST_COMMANDS
        Qa.TestHook.Press("plans.first", ref clicked);
#endif
        if (clicked)
        {
            OpenPage(MainTab.GrowNew);
        }
    }

    // A plan's number is on its row, its column and its patches, always in the same colour.
    private static Vector4 PlanInk(CrossUse use, int place) => use.Rests || use.DoneAt is not null ? Theme.Muted : place switch { 0 => Theme.Pending, 1 => Theme.Pale, _ => Theme.Plain };

    private void DrawPlanNumber(Lettering pen, float x, float middle, int place, Vector4 ink)
    {
        const float Round = 11;
        var fonts = plugin.Fonts;
        var words = $"{place + 1}";
        ImGui.GetWindowDrawList().AddCircleFilled(pen.At(x + Round, middle), Round * ImGuiHelpers.GlobalScale, ImGui.GetColorU32(ink));
        pen.Write(fonts.NoteStrong, x + Round - (pen.Width(fonts.NoteStrong, words) / 2), middle - 9.5f, 18.9f, Theme.OnAccent, words);
    }

    /// <summary>All plans: their order, what's kept for each, and who has which patch when.</summary>
    private void DrawAllPlans(CrossShares shares, DateTimeOffset now)
    {
        const float Gap = 38;
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var small = SmallWindow || width < CalendarFrom;
        var foot = small ? TendFoot : 58f;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (foot * scale);
        DrawScroll("##plans", bottom, () =>
        {
            DrawGardenActionsHere();
            var at = ImGui.GetCursorScreenPos();
            var beside = width >= PlansBeside;
            var left = beside ? MathF.Round((width - Gap) * 0.5f) : width;
            DrawPlanRows(shares, left, now);
            DrawContest(shares, left);
            var low = ImGui.GetCursorScreenPos().Y;
            if (beside)
            {
                ImGui.SetCursorScreenPos(at + new Vector2((left + Gap) * scale, 0));
                DrawReserved(shares, width - left - Gap);
                low = Math.Max(low, ImGui.GetCursorScreenPos().Y);
            }
            else
            {
                Space(18);
                DrawReserved(shares, width);
                low = ImGui.GetCursorScreenPos().Y;
            }

            ImGui.SetCursorScreenPos(at with { Y = low });
            var calendar = CrossCalendar.Of(shares.Plans, [.. plugin.CrossPlans.Homes], now, past: false);
            if (width >= CalendarFrom && calendar.Lanes.Count > 0)
            {
                Space(18);
                var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                pen.Write(plugin.Fonts.Stat, 0, 0, 22.5f, Theme.Pale, "Patch schedule");
                Space(28);
                DrawPlanCalendar(calendar, shares, width, now, all: true);
            }

            Space(16);
        });

        // Each plan has a shopping list of its own for its next stage. One trip buys for all of them.
        var supplies = plugin.Supplies;
        var lacks = shares.Plans.Select(p => p.Use).Where(u => supplies.Of(u).ToBuy > 0 && supplies.ListOf(u) is not null).ToList();
        var bought = lacks.Where(supplies.BuysFor).ToList();
        var words = bought.Count > 0 ? "Shop now" : lacks.Count > 1 ? "Shopping lists" : "Shopping list";
        List<WindowFrame.Button> buttons = lacks.Count == 0 ? [] :
        [
            new(
                "shop",
                words,
                () => ShopForPlans(bought.Count > 0 ? bought : lacks, bought.Count > 0),
                bought.Count > 0 ? "Opens Shopping's review. Nothing is bought until you start it." : "Each plan keeps a shopping list for its next stage. This opens it.",
                FontAwesomeIcon.ShoppingCart,
                Main: true),
        ];
        var count = lacks.Sum(u => supplies.Of(u).Lines.Sum(l => l.Buys));
        DrawPlanFoot("plans", lacks.Count == 0 ? "Nothing to buy right now." : small ? $"{count:N0} to buy" : "A bed, seed or soil belongs to one plan at a time. Free beds never take them.", buttons, foot, small);
    }

    /// <summary>The plans in their order, with buttons to pause them and to move them.</summary>
    private void DrawPlanRows(CrossShares shares, float width, DateTimeOffset now)
    {
        const float Tall = 62, Picture = 42, Moves = 26, Pause = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        var plans = shares.Plans;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var after = pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, "Your plans") + 11;
        pen.Stand(fonts.Note, after, pen.Foot(fonts.Stat, 22.5f), Theme.Muted, pen.Fit(fonts.Note, ["Plan 1 gets beds, seeds and soil first", "Plan 1 goes first"], width - after));
        var y = 30f;
        for (var i = 0; i < plans.Count; i++)
        {
            var (use, progress) = plans[i];
            Widgets.Rule(pen.At(0, y), width * scale);
            var middle = y + (Tall / 2);
            var end = width - Moves - 8 - Pause - 10;
            var (min, max) = (pen.At(0, y), pen.At(end, y + Tall));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##plan-row-{i}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"plans.{i + 1}", ref clicked);
#endif
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.LightRow(min, max);
            }

            Widgets.Outline(min, max, 8 * scale);
            if (Lantern.Any)
            {
                Lantern.Spot(PlanKey(use), min, max);
            }

            DrawPlanNumber(pen, 0, middle, i, PlanInk(use, i));
            Widgets.PiecePicture(Crops.Find(use.Target) is { } crop ? plugin.Crops.Icon(crop) : 0, pen.At(33, middle - (Picture / 2)), Picture * scale);
            const float From = 33 + Picture + 13;
            var (when, ink) = PlanDates(use, progress, clock);
            var dates = pen.Width(fonts.Strong, when);
            pen.Write(fonts.Strong, end - dates, middle - 10.5f, 21, ink, when);
            var room = end - dates - 12 - From;
            pen.Write(fonts.Strong, From, middle - 20.5f, 21, Theme.Text, pen.Fit(fonts.Strong, [CrossPage.TitleOf(use, plugin.Crops.Names), CrossPage.TitleOf(use, plugin.Crops.Names, number: true), CrossPage.Thing(new(use.Target, use.Wanted, use.Crops), plugin.Crops.Names)], room));
            pen.Write(fonts.Note, From, middle + 1, 18.9f, NeedsOk(use) ? Theme.Attention : Theme.Muted, pen.Fit(fonts.Note, StandsAmong(use, progress, plans.Any(p => p.Use is { Keeps: false, DoneAt: null, Away: false }), clock), room));
            if (clicked)
            {
                openPlan = use;
            }

            if (use is { DoneAt: null, Away: false })
            {
                ImGui.SetCursorScreenPos(pen.At(end + 10, middle - (Pause / 2)));
                using var low = new Widgets.Buttons(Pause);
                var turned = Widgets.IconButton($"##plan-pause-{i}", use.Paused ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, filled: true);
#if TEST_COMMANDS
                Qa.TestHook.Press($"plans.{i + 1}.pause", ref turned, use.Paused);
#endif
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(use.Paused ? "Resume plan" : "Pause plan");
                }

                if (turned)
                {
                    TurnPlan(use, now);
                }
            }

            Move(i, -1, pen.At(width - Moves, y + 6));
            Move(i, 1, pen.At(width - Moves, middle));
            y += Tall;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);

        void Move(int place, int by, Vector2 at)
        {
            var size = new Vector2(Moves, (Tall / 2) - 6) * scale;

            // Plans for a set number go before those that keep growing.
            var can = place + by >= 0 && place + by < plans.Count && plans[place].Use.Keeps == plans[place + by].Use.Keeps;
            ImGui.SetCursorScreenPos(at);
            var clicked = ImGui.InvisibleButton($"##plan-move-{place}-{by}", size) && can;
#if TEST_COMMANDS
            Qa.TestHook.Press($"plans.{place + 1}.{(by < 0 ? "up" : "down")}", ref clicked);
#endif
            var hovered = can && ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(by < 0 ? "Move up" : "Move down");
            }

            Widgets.Outline(at, at + size, 6 * scale);
            pen.Icon(by < 0 ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown, width - (Moves / 2), ((at.Y - pen.At(0, 0).Y) / scale) + (((Tall / 2) - 6) / 2), 10.5f, !can ? Theme.WithAlpha(Theme.Muted, 0.35f) : hovered ? Theme.Text : Theme.Muted);
            if (clicked)
            {
                AskToMove(place, by, now);
            }
        }
    }

    // How far it is, and what a pause means for its beds.
    private static string[] StandsAmong(CrossUse use, CrossProgress progress, bool first, GardenClock clock)
    {
        var stands = use.Keeps ? KeepPage.Now(use, progress, after: first, clock) : CrossPage.Now(use, progress, clock);
        return use is { Paused: true, DoneAt: null, Away: false } ? [$"{stands} · {(use.KeepsBeds ? "Beds stay empty" : "Beds free for other plans")}", stands] : use is { Keeps: true, Rests: false } ? [stands, stands.Split(" · ")[0]] : [stands, stands.Split(" · ")[^1]];
    }

    // When it's likely done, or why nobody can say.
    private static (string Words, Vector4 Ink) PlanDates(CrossUse use, CrossProgress progress, GardenClock clock) =>
        use.DoneAt is not null ? (use.Keeps ? "Finished" : "Completed", Theme.Good)
        : use.Paused ? ("Paused", Theme.Muted)
        : use.Keeps ? use is { Rests: false, Late: not null, Weekly: > 0 } ? (KeepPage.Pace(use.Weekly), Theme.Estimate) : (string.Empty, Theme.Muted)
        : use is { Early: { } early, Late: { } late } ? (CrossPage.Range(early + progress.Behind, late + progress.Behind, clock), Theme.Estimate)
        : ("No date yet", Theme.Muted);

    /// <summary>Says who goes first when two plans need the same seeds or soil and there isn't enough for both.</summary>
    private void DrawContest(CrossShares shares, float width)
    {
        const float Pad = 14, Sign = 34;
        var contests = shares.Kept.Where(k => k.Contested).ToList();
        if (contests.Count == 0)
        {
            return;
        }

        Space(12);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var room = width - Pad - Sign - Pad;
        var (title, line) = CrossPage.Contest(contests, plugin.Crops.Name);
        var titles = pen.Wrap(fonts.Strong, title, room);
        var lines = pen.Wrap(fonts.Note, line, room);
        var tall = (2 * (Pad - 3)) + (titles.Count * 21) + (lines.Count * 18.9f);
        ImGui.GetWindowDrawList().AddRectFilled(pen.At(0, 0), pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 14 * scale);
        pen.Icon(FontAwesomeIcon.BalanceScale, Pad + 10, tall / 2, 16, Theme.Pending);
        var y = Pad - 3;
        foreach (var words in titles)
        {
            pen.Write(fonts.Strong, Pad + Sign, y, 21, Theme.Text, words);
            y += 21;
        }

        foreach (var words in lines)
        {
            pen.Write(fonts.Note, Pad + Sign, y, 18.9f, Theme.Muted, words);
            y += 18.9f;
        }

        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    /// <summary>What's kept for each plan of the seeds and soils the player has.</summary>
    private void DrawReserved(CrossShares shares, float width)
    {
        const float Row = 37, Picture = 28, Least = 130;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, "Reserved for plans");
        var kept = shares.Kept.Where(k => k.Held > 0 || k.Missing > 0).ToList();
        if (kept.Count == 0)
        {
            Widgets.Rule(pen.At(0, 30), width * scale);
            pen.Write(fonts.Note, 0, 30, Row, Theme.Muted, "These plans take nothing more.");
            ImGui.Dummy(new Vector2(width, 30 + Row) * scale);
            return;
        }

        // Every plan that still takes something has a column, as long as the names keep their room.
        var places = Enumerable.Range(0, shares.Plans.Count).Where(n => kept.Exists(k => k.Plans[n].Takes > 0)).ToList();
        var column = MathF.Max(58, kept.SelectMany(k => places.Select(n => pen.Width(fonts.Body, Says(k.Plans[n])))).DefaultIfEmpty(0).Max() + 18);
        var small = width < 460;
        var (yours, free) = (small ? 48f : 62f, 48f);
        var inset = small ? 0 : Picture + 12;
        var shows = width - inset - Least - yours - (places.Count * column) >= free;
        places = [.. places.Take(Math.Max(1, (int)((width - inset - Least - yours - (shows ? free : 0)) / column)))];
        var from = width - (shows ? free : 0) - (places.Count * column);
        const float Head = 30, Line = 26;
        pen.Right(fonts.Note, from, Head, Line, Theme.Muted, "Yours");
        for (var i = 0; i < places.Count; i++)
        {
            DrawPlanNumber(pen, from + ((i + 1) * column) - 22, Head + (Line / 2) - 1, places[i], PlanInk(shares.Plans[places[i]].Use, places[i]));
        }

        if (shows)
        {
            pen.Right(fonts.Note, width, Head, Line, Theme.Muted, "Free");
        }

        var y = Head + Line + 3;
        foreach (var item in kept)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            if (!small)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(item.Item), pen.At(0, y + ((Row - Picture) / 2)), Picture * scale);
            }

            pen.Write(fonts.Body, inset, y, Row, Theme.Text, pen.Fit(fonts.Body, plugin.Crops.Name(item.Item), from - yours - inset));
            pen.Right(fonts.Strong, from, y, Row, Theme.Text, Figure(item.Held));
            for (var i = 0; i < places.Count; i++)
            {
                var plan = item.Plans[places[i]];
                pen.Right(fonts.Body, from + ((i + 1) * column), y, Row, plan.Takes == 0 ? Theme.Muted : plan.Kept >= plan.Takes ? Theme.Good : Theme.Text, Says(plan));
            }

            if (shows)
            {
                pen.Right(fonts.Body, width, y, Row, Theme.Muted, Figure(item.Free));
            }

            y += Row;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);

        static string Says((int Kept, int Takes) plan) => plan.Takes == 0 ? "–" : $"{Figure(plan.Kept)} of {Figure(plan.Takes)}";
    }

    /// <summary>What the strip has on the page itself, where the player wants no pictures and there's no strip.</summary>
    private void DrawGardenActionsHere()
    {
        if (Theme.Display != DisplayOption.Minimal)
        {
            return;
        }

        const float Tall = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        DrawGardenActions(pen, 0, width, 14, strip: false);
        ImGui.SetCursorScreenPos(pen.At(0, Tall));
    }

    /// <summary>What Gardening's own pages have at the right end of the strip under the picture.</summary>
    /// <param name="strip">Whether it's on that strip, and not on the page.</param>
    private void DrawGardenActions(Lettering pen, float from, float end, float middle, bool strip = true)
    {
        const float Tall = 28, Gap = 9;
        var scale = ImGuiHelpers.GlobalScale;
        var small = SmallWindow;
        using var low = new Widgets.Buttons(Tall);
        if (page != MainTab.GrowNew && plugin.Crops.Crosses.Crossed.Any())
        {
            const string Grow = "Create growing plan";
            var wide = Widgets.IconTextButtonWidth(FontAwesomeIcon.Plus, Grow) / scale;
            var brief = (small && strip) || end - wide < from + 20;
            end -= brief ? Tall : wide;
            ImGui.SetCursorScreenPos(pen.At(end, middle - (Tall / 2)));
            using var stands = Theme.OnPanel(strip);
            var clicked = brief ? Widgets.IconButton("##grow-new", FontAwesomeIcon.Plus) : Widgets.IconTextButton(FontAwesomeIcon.Plus, $"{Grow}##grow-new");
            LightAct("new-plan");
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.grow", ref clicked);
#endif
            if (brief && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(Grow);
            }

            if (clicked)
            {
                OpenPage(MainTab.GrowNew);
            }

            end -= Gap;
        }

        if (page == MainTab.Gardens && !small && GardensNow() is var all && AsSections(all.Homes))
        {
            var words = all.Homes.Any(h => SectionOpen(all, h)) ? "Fold all" : "Open all";
            end -= Widgets.LinkWidth(words) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, middle - 10.5f));
            var folds = Widgets.LinkText(words);
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.fold", ref folds);
#endif
            if (folds)
            {
                FoldGardens(all);
            }
        }
    }
}
