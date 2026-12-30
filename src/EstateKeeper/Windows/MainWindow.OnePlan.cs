using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// One plan (Renomaly approved the mock-ups, 2026-12-25): how far it is, what the last harvest changed, which patch grows
/// what and when, what's still missing, and how the next patch is planted.
/// </summary>
internal sealed partial class MainWindow
{
    private const string PlanMenu = "##plan-menu";

    // Shorter than the way to say it in full, for a bar's name.
    private const float PlanHeadTall = 62;

    // Whether the parts behind "View details" are shown.
    private bool planDetails;

    private void DrawOnePlan(CrossUse use, CrossShares shares, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var small = SmallWindow || width < CalendarFrom;
        var foot = small ? TendFoot : 58f;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (foot * scale);
        var place = shares.Plans.ToList().FindIndex(p => p.Use == use);
        if (place < 0)
        {
            return;
        }

        var progress = shares.Plans[place].Progress;
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        var view = PlanViewOf(use, shares, now);
        DrawScroll("##plan", bottom, () =>
        {
            DrawGardenActionsHere();
            if (shares.Plans.Count > 1)
            {
                if (Widgets.BackLink("All plans"))
                {
                    openPlan = null;
                }

                Space(8);
            }

            var head = ImGui.GetCursorScreenPos();
            DrawPlanHead(view, progress, clock, width);
            if (Lantern.Any)
            {
                Lantern.Spot(PlanKey(use), head, new Vector2(head.X + (width * scale), ImGui.GetItemRectMax().Y));
            }

            if (use.Away)
            {
                DrawPlanTheirs(use, width);
            }
            else
            {
                DrawPlanNews(use, clock, width);
                DrawPlanElsewhere(view, width, now);
                DrawPlanStored(use, progress, clock, width);
            }

            Space(16);
            if (use.DoneAt is not null || use.Away)
            {
                // What it grew is all there's left to show, and another character's plan is only shown.
                DrawPlanSchedule(use, progress, shares, clock, width);
                Space(16);
                return;
            }

            DrawPlanCards(view, clock, width);
            Space(16);
            if (DrawDetailsFold("plan", "View details", use.Keeps ? ["Patch schedule, planting order and odds", "Schedule and odds"] : ["Patch schedule, planting order, odds and all materials", "Schedule, odds and materials"], ref planDetails, width))
            {
                Space(10);
                DrawPlanDetails(use, progress, shares, place, clock, width);
            }

            Space(16);
        });
        DrawOnePlanFoot(view, foot, small, now);
    }

    /// <summary>Draws a row that opens to show more, with a line under it while it's closed. Returns whether it's open.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="title">Its name.</param>
    /// <param name="about">What's in it, the longest way to say it in front.</param>
    /// <param name="open">Whether it's open.</param>
    private bool DrawDetailsFold(string id, string title, IReadOnlyList<string> about, ref bool open, float width)
    {
        const float Tall = 41;
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var room = width - pen.Width(plugin.Fonts.Medium, title) - 36;
        var clicked = Widgets.FoldRow($"details-{id}", title, about.FirstOrDefault(a => pen.Width(plugin.Fonts.Note, a) <= room), open, Tall * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"{id}.details", ref clicked, open ? "open" : null);
#endif
        if (clicked)
        {
            open = !open;
        }

        if (!open)
        {
            Widgets.Rule(pen.At(0, Tall), width * scale);
        }

        return open;
    }

    /// <summary>What it's for and how it goes, with how much of it is harvested, growing and still to come.</summary>
    private void DrawPlanHead(PlanView view, CrossProgress progress, GardenClock clock, float width)
    {
        const float Between = 26, Dot = 4.5f;
        const string Label = "Estimated completion";
        var use = view.Use;
        if (view.Keep is { } keep)
        {
            DrawKeptHead(view, keep, clock, width);
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var target = Crops.Find(use.Target);
        var title = CrossPage.TitleOf(use, plugin.Crops.Names);
        var stands = view.Says.Stands;
        var (when, tone) = PlanDates(use, progress, clock);
        var dated = use is { DoneAt: null, Paused: false, Late: not null };
        var pill = 25 + pen.Width(fonts.NoteStrong, stands.Words) + 11;

        // All of it stands beside each other, or below each other where that would cut the title off.
        var beside = 69 + 17 + pen.Width(fonts.Heading, title) + 15 + pill + (dated ? Between + Math.Max(pen.Width(fonts.Note, Label), pen.Width(fonts.Heading, when)) : 0);
        var small = width < 620 || beside > width;
        var picture = small ? 56f : 69f;
        Widgets.PiecePicture(target is null ? 0 : plugin.Crops.Icon(target), pen.At(0, 0), picture * scale);
        var from = picture + (small ? 15 : 17);
        var ink = stands.Tone == Tone.Plain ? Theme.Muted : Theme.Of(stands.Tone);
        var sign = SignOf(use, stands.Tone);
        var end = width;
        float bar;
        if (small)
        {
            pen.Write(fonts.Stat, from, 2, 24, Theme.Pale, pen.Fit(fonts.Stat, title, width - from));
            pen.Icon(sign, from + 6, 41, 10, ink);
            var after = pen.Write(fonts.NoteStrong, from + 18, 31, 18.9f, ink, stands.Words);
            if (dated)
            {
                after = pen.Write(fonts.Note, after, 31, 18.9f, Theme.Muted, " · ready ");
                pen.Write(fonts.NoteStrong, after, 31, 18.9f, tone, pen.Fit(fonts.NoteStrong, when, width - after));
            }

            (from, bar) = (0, picture + 13);
        }
        else
        {
            // When it's done, at the right.
            if (dated)
            {
                pen.Right(fonts.Note, width, 3, 18.9f, Theme.Muted, Label);
                end = Math.Min(width - pen.Width(fonts.Note, Label), pen.Right(fonts.Heading, width, 24, 30, tone, when)) - Between;
            }
            else if (use.DoneAt is { } over)
            {
                end = pen.Right(fonts.Note, width, 3, 18.9f, Theme.Muted, clock.ShortDate(over)) - Between;
            }

            var after = pen.Write(fonts.Heading, from, 0, 30, Theme.Pale, pen.Fit(fonts.Heading, title, end - from - 15 - pill)) + 14;
            draw.AddRectFilled(pen.At(after, 4), pen.At(after + pill, 27), ImGui.GetColorU32(Theme.Surface2), 11.5f * scale);
            pen.Icon(sign, after + 15, 15.5f, 10, ink);
            pen.Write(fonts.NoteStrong, after + 25, 4, 23, ink, stands.Words);
            bar = 37;
            end = Math.Min(end, from + 851);
        }

        // One piece for each that's wanted, while there's room for that.
        var (harvested, growing, coming) = view.Says.Parts(target is null ? 0 : plugin.CrossPlans.Owned(target.Seed));
        var room = end - from;
        const float Tall = 10, Gap = 3;
        var each = (room + Gap) / use.Wanted;
        var dim = Theme.WithAlpha(Theme.Good, 0.5f);

        // A plan that's done has nothing to come: the rest was bought at its end.
        (int Count, Vector4 Ink, string Words)[] parts =
        [
            (harvested, Theme.Good, !use.Crops ? "in your bags" : use.Counted > 0 ? $"ready, {HeaderWords.Spelled(use.Counted)} from elsewhere" : "harvested"),
            (growing, dim, "growing"),
            use.DoneAt is null ? (coming, Theme.Surface2, "to come") : (coming, Theme.Plain, "bought"),
        ];
        var x = from;
        foreach (var (count, fill, _) in parts)
        {
            if (each - Gap >= 6)
            {
                for (var i = 0; i < count; i++)
                {
                    draw.AddRectFilled(pen.At(x, bar), pen.At(x + each - Gap, bar + Tall), ImGui.GetColorU32(fill), 4 * scale);
                    x += each;
                }
            }
            else if (count > 0)
            {
                draw.AddRectFilled(pen.At(x, bar), pen.At(x + (count * each) - Gap, bar + Tall), ImGui.GetColorU32(fill), 4 * scale);
                x += count * each;
            }
        }

        x = from;
        var line = bar + 18;
        foreach (var (count, fill, words) in parts.Where(p => p.Count > 0 || (use.DoneAt is null && (use.Crops || p.Words != "growing"))))
        {
            draw.AddCircleFilled(pen.At(x + Dot, line + 9.5f), Dot * scale, ImGui.GetColorU32(fill));
            x = pen.Write(fonts.NoteStrong, x + 15, line, 18.9f, Theme.Text, Figure(count)) + 5;
            x = pen.Write(fonts.Note, x, line, 18.9f, Theme.Muted, words) + 19;
        }

        // Before anything of it grows, only its steps say how far it is.
        var step = HeaderWords.Capital(CrossPage.StepOf(progress));
        if (harvested + growing == 0 && dated && x + pen.Width(fonts.Note, step) <= end)
        {
            pen.Right(fonts.Note, end, line, 18.9f, Theme.Muted, step);
        }

        ImGui.Dummy(new Vector2(width, Math.Max(picture, line + 18.9f)) * scale);
    }

    private static FontAwesomeIcon SignOf(CrossUse use, Tone tone) =>
        use is { Away: true, DoneAt: null } ? FontAwesomeIcon.User
        : use is { Paused: true, DoneAt: null, Asks: null } or { Full: true, DoneAt: null } ? FontAwesomeIcon.Pause
        : tone switch
        {
            Tone.Good => use is { Keeps: true, DoneAt: null } ? FontAwesomeIcon.SyncAlt : FontAwesomeIcon.Check,
            Tone.Attention => NeedsOk(use) ? FontAwesomeIcon.HandPaper : FontAwesomeIcon.Clock,
            _ => FontAwesomeIcon.Hourglass,
        };

    /// <summary>What the last harvest changed, or what the plan asks for before it goes on.</summary>
    private void DrawPlanNews(CrossUse use, GardenClock clock, float width)
    {
        const float Pad = 13, Sign = 34, Cross = 26;
        var asks = CrossPage.AsksFirst(use);
        var fork = !asks && use.Fork is { Stops: true } or { Seen: false } ? use.Fork : null;
        if (use.DoneAt is not null || (!asks && fork is null && use.News is null or { Seen: true }))
        {
            return;
        }

        Space(14);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var (title, line) = fork is not null ? (CrossPage.Fork(use, plugin.Crops.Names).Title, CrossPage.Fork(use, plugin.Crops.Names).Line)
            : asks
            ? ("This plan needs your OK", $"{GoalWords.Listed([.. PlanAsks(use, clock).Where(a => a.Tone == Tone.Attention).Select((a, n) => n == 0 ? a.Title : $"{char.ToLowerInvariant(a.Title[0])}{a.Title[1..]}")])}. Until then nothing new is planted.")
            : CrossPage.News(use, NameOfHome, plugin.Crops.Names, clock);
        var (link, question) = fork is not null ? ("Review", PlanFork) : asks ? ("Review", PlanOk) : ("What changed", PlanChanged);
        var closes = question == PlanChanged || fork is { Stops: false };
        var stops = asks || fork is { Stops: true };
        var linkWide = Widgets.LinkWidth(link) / scale;
        var end = width - Pad - linkWide - (closes ? Cross + 4 : 0);
        var beside = end - Pad - Sign >= 240;
        var room = beside ? width - (2 * Pad) - Sign : width - (2 * Pad) - Sign;
        var lines = pen.Wrap(fonts.Note, line, beside ? end - 14 - Pad - Sign > 420 ? end - 14 - Pad - Sign : room : room);
        var tall = (2 * Pad) - 4 + 21 + (lines.Count * 18.9f) + (beside ? 0 : 26);
        draw.AddRectFilled(pen.At(0, 0), pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 14 * scale);
        pen.Icon(stops ? FontAwesomeIcon.HandPaper : FontAwesomeIcon.SyncAlt, Pad + 11, Pad + 9, 15, stops ? Theme.Attention : Theme.Pending);
        pen.Write(fonts.Strong, Pad + Sign, Pad - 2, 21, Theme.Text, title);
        var y = Pad + 19;
        foreach (var words in lines)
        {
            pen.Write(fonts.Note, Pad + Sign, y, 18.9f, Theme.Muted, words);
            y += 18.9f;
        }

        using (Theme.OnPanel())
        {
            ImGui.SetCursorScreenPos(beside ? pen.At(end, Pad - 2) : pen.At(Pad + Sign, y + 4));
            var clicked = Widgets.LinkText($"{link}##plan-news");
#if TEST_COMMANDS
            Qa.TestHook.Press("plan.news", ref clicked);
#endif
            if (clicked)
            {
                AskPlan(question, use);
            }

            if (closes)
            {
                using var low = new Widgets.Buttons(Cross);
                ImGui.SetCursorScreenPos(pen.At(width - Pad - Cross + 5, Pad - 5));
                if (Widgets.IconButton("##plan-news-close", FontAwesomeIcon.Times))
                {
                    if (fork is not null)
                    {
                        fork.Seen = true;
                    }
                    else
                    {
                        use.News!.Seen = true;
                    }

                    plugin.Store.Save();
                }
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    /// <summary>Asks whether crops the player got in another way count towards the plan.</summary>
    private void DrawPlanElsewhere(PlanView view, float width, DateTimeOffset now)
    {
        if (view.More == 0)
        {
            return;
        }

        Space(14);
        var (title, text) = view.Says.Elsewhere(view.More);
        DrawPlanNote(FontAwesomeIcon.Question, title, text, width,
        [
            (view.More == 1 ? "Count it" : "Count them", "plan.count", false, () => Count(m => view.Use.Counted += m)),
            ("Don't count", "plan.leave", true, () => Count(m => view.Use.NotCounted += m)),
        ]);

        void Count(Action<int> add)
        {
            add(view.More);
            plugin.CrossPlans.Changed(now);
            GardenChanged();
        }
    }

    /// <summary>A line on a plan's page that isn't urgent, with what can be done about it beside it, or under it where that's too narrow.</summary>
    private void DrawPlanNote(FontAwesomeIcon icon, string title, string text, float width, IReadOnlyList<(string Words, string Mark, bool Quiet, Action Does)> answers)
    {
        const float Pad = 13, Sign = 34, Between = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var links = answers.Sum(a => Widgets.LinkWidth(a.Words) / scale) + ((answers.Count - 1) * Between);
        var beside = answers.Count == 0 || width - (2 * Pad) - Sign - links - 14 >= 420;
        var room = width - (2 * Pad) - Sign - (beside && answers.Count > 0 ? links + 14 : 0);
        var names = pen.Wrap(fonts.Strong, title, room);
        var lines = pen.Wrap(fonts.Note, text, room);
        var tall = (2 * Pad) - 4 + (names.Count * 21) + (lines.Count * 18.9f) + (beside ? 0 : 26);
        draw.AddRectFilled(pen.At(0, 0), pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 14 * scale);
        pen.Icon(icon, Pad + 11, Pad + 9, 15, Theme.Pending);
        var y = Pad - 2;
        foreach (var line in names)
        {
            pen.Write(fonts.Strong, Pad + Sign, y, 21, Theme.Text, line);
            y += 21;
        }

        foreach (var line in lines)
        {
            pen.Write(fonts.Note, Pad + Sign, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        Action? press = null;
        using (Theme.OnPanel())
        using (ImRaii.Disabled(plugin.Gardener.Working))
        {
            var x = beside ? width - Pad - links : Pad + Sign;
            foreach (var (words, mark, quiet, does) in answers)
            {
                ImGui.SetCursorScreenPos(pen.At(x, beside ? Pad - 2 : y + 4));
                var clicked = Widgets.LinkText($"{words}##{mark}", quiet: quiet);
#if TEST_COMMANDS
                Qa.TestHook.Press(mark, ref clicked);
#endif
                press = clicked ? does : press;
                x += (Widgets.LinkWidth(words) / scale) + Between;
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
        press?.Invoke();
    }

    /// <summary>Says whose plan it is, and that nothing happens to it until they're back.</summary>
    private void DrawPlanTheirs(CrossUse use, float width)
    {
        if (use.DoneAt is not null)
        {
            return;
        }

        Space(14);
        var name = plugin.Store.Characters.Find(use.Character)?.Name;
        var who = string.IsNullOrEmpty(name) ? null : name;
        DrawPlanNote(FontAwesomeIcon.User, who is null ? "This plan belongs to another character" : $"This plan belongs to {who}", $"EstateKeeper leaves its beds and supplies alone until you log in with {who ?? "them"}. Its crops still need their water.", width, []);
    }

    // Whether it waits for the player before it goes on.
    private static bool NeedsOk(CrossUse use) => !use.Away && (use.Asks is not null || use.Fork is { Stops: true });

    private string? NameOfHome(Guid id) => plugin.CrossPlans.Homes.FirstOrDefault(h => h.Id == id) is { } home ? HomeText.Name(home) : null;

    private IReadOnlyList<TendDeed> PlanAsks(CrossUse use, GardenClock clock) => CrossPage.Asks(use, NameOfHome, plugin.Crops.Names, plugin.Crops.Name, clock, BehindOf(use, clock));

    // How much later than expected a plan goes on by now.
    private TimeSpan BehindOf(CrossUse use, GardenClock clock) => new CrossProgress(use, plugin.CrossPlans.Homes, clock.Now).Behind;

    // Whether a round can start from the plan's page.
    private bool RoundStarts(PlanView view, AllGardens all) =>
        plugin.Gardener.On && view.Any && all.Stops.Count > 0 && !plugin.Rounds.Going && !plugin.Gardener.Working && !plugin.Gathering.Going && !view.Use.Paused;

    private void DrawOnePlanFoot(PlanView view, float tall, bool small, DateTimeOffset now)
    {
        var use = view.Use;
        var scale = ImGuiHelpers.GlobalScale;
        if (use.DoneAt is not null)
        {
            DrawPlanFoot("plan", small ? string.Empty : $"This plan is {(use.Keeps ? "finished" : "completed")}, and its patches are free.",
            [
                new("repeat", "Repeat plan", () => RepeatPlan(use, now), "Works out the same goal again with today's prices and supplies.", FontAwesomeIcon.Redo, Main: true),
                new("remove", "Remove plan", () => StopPlan(use, now)),
            ], tall, small);
            return;
        }

        if (use.Away)
        {
            DrawPlanFoot("plan", string.Empty, [new("stop", "Stop plan", () => StopPlan(use, now), "Its crops stay in their beds.")], tall, small);
            return;
        }

        var all = GardensNow();
        var on = plugin.Gardener.On;
        List<WindowFrame.Button> buttons = [];
        if (RoundStarts(view, all))
        {
            buttons.Add(new("round", small ? "Start" : $"Start {(view.Says.Tonight ? "tonight" : "today")}'s round", () => StartRound(), $"{HeaderWords.Capital(TendPlan.Does(plugin.Configuration.GardeningChoices()))} in all gardens that need it.", FontAwesomeIcon.Seedling, Main: true));
        }

        if (use.Ends)
        {
            buttons.Add(new("go-on", "Keep growing", () => EndPlan(use, ends: false, now), "Plants its next steps again.", FontAwesomeIcon.SyncAlt));
        }
        else
        {
            buttons.Add(new("pause", use.Paused ? small ? "Resume" : "Resume plan" : small ? "Pause" : "Pause plan", () => TurnPlan(use, now), use.Paused ? "Plants its next steps again." : "Its crops still need their water and their harvest, but nothing new is planted.", use.Paused ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, Main: use.Paused));
            if (use.Keeps)
            {
                buttons.Add(new("finish", small ? "Finish" : "Finish plan", () => AskPlan(PlanFinish, use), "Nothing new is planted, and the plan ends once everything is harvested.", FontAwesomeIcon.FlagCheckered));
            }
        }

        var says = use.Keeps && KeepPage.RestsBecause(use, plugin.Crops.Names) is { Length: > 0 } why ? small ? string.Empty : why
            : use.Paused ? small ? "Nothing new is planted." : "Paused: its crops still need their water and their harvest, but nothing new is planted."
            : small ? string.Empty
            : !view.Any ? view.Coming is [var next, ..] ? $"Next: {char.ToLowerInvariant(next.Title[0])}{next.Title[1..]} {(next.Later ? "at" : "on")} {next.When.Words}." : string.Empty
            : on ? $"The round {TendPlan.Does(plugin.Configuration.GardeningChoices())} for this plan and your other gardens."
            : "A task is ticked off when EstateKeeper sees that you've done it.";
        DrawPlanFoot("plan", says, buttons, tall, small, (pen, end) =>
        {
            var side = small ? 28f : 36f;
            using var low = new Widgets.Buttons(side);
            using var stands = Theme.OnPanel();
            ImGui.SetCursorScreenPos(pen.At(end - side, (tall - side) / 2));
            var clicked = Widgets.IconButton("##plan-more", FontAwesomeIcon.EllipsisH, filled: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("plan.more", ref clicked);
#endif
            if (clicked)
            {
                ImGui.OpenPopup(PlanMenu);
            }

            using (var menu = Widgets.Popup(PlanMenu))
            {
                if (menu)
                {
                    if (ImGui.Selectable("Plan limits"))
                    {
                        AskPlan(PlanLimits, use);
                    }

                    if (ImGui.Selectable("Stop plan"))
                    {
                        StopPlan(use, now);
                    }
                }
            }

            end -= side + 10;

            // By hand the way to the next garden with something to do for it comes first.
            if (!on && NextFor(view) is var (home, trip, here))
            {
                var words = small ? "Travel" : $"Travel to {HomeText.Name(home)}";
                end -= Widgets.TravelButtonWidth(TravelIcon, words) / scale;
                ImGui.SetCursorScreenPos(pen.At(end, (tall - side) / 2));
                DrawTravel(trip.Place, "##plan-travel", here || use.Paused ? TravelLook.Plain : TravelLook.Filled, words: words);
                end -= 10;
            }

            return end;
        });
    }

    // The next garden with something to do for the plan where the player doesn't stand, the way there, and whether they still have something to do where they are.
    private (Estate Home, Trip Trip, bool Here)? NextFor(PlanView view)
    {
        var at = GardenStanding()?.Home.Id;

        // Without the seeds for it there's no use in going there.
        List<Estate> homes = [.. view.Tasks.Where(t => !t.Done && !(t.Job == TendJob.Plant && t.When.Tone == Tone.Attention)).SelectMany(t => t.Homes).Distinct()];
        foreach (var home in homes.Where(h => h.Id != at))
        {
            if (Trip.For(home) is { } trip)
            {
                return (home, trip, homes.Exists(h => h.Id == at));
            }
        }

        return null;
    }
}
