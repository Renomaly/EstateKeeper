using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The round through all gardens that need the player (Renomaly approved the mock-ups, 2026-12-25): its stops, where it is
/// while it goes on, how each garden went, and what to do about one that broke off.
/// </summary>
internal sealed partial class MainWindow
{
    // The most stops on the card before "and 2 more".
    private const int StopsShown = 6;

    // The work whose report the player closed, and the rounds that broke off whose cards they closed.
    private TendRun? closedReport;
    private readonly HashSet<Guid> closedRounds = [];

    /// <summary>One line of a card: its sign, what it says, and a button at its end.</summary>
    private readonly record struct CardRow(FontAwesomeIcon Sign, Vector4 Ink, string Title, string About, (string Words, string Mark, Action Do)? Act = null);

    /// <summary>One of the wide buttons at the foot of a card.</summary>
    private readonly record struct CardButton(string Words, string Mark, FontAwesomeIcon? Icon, bool Main, Action Do);

    /// <summary>What stands over today's part of the page: a round that broke off, the one that goes on or how it went, else what the next one has to do.</summary>
    private void DrawRound(AllGardens all, float width)
    {
        if (!DrawRoundNews(all, width))
        {
            DrawRoundAhead(all, width);
        }

        ImGui.Dummy(new Vector2(0, 14 * ImGuiHelpers.GlobalScale));
    }

    /// <summary>Draws the card about a round that goes on, broke off or just ended. Returns whether there was one.</summary>
    /// <param name="only">The one garden the page is about, or null for all of them.</param>
    private bool DrawRoundNews(AllGardens all, float width, Estate? only = null)
    {
        if (DrawRoundCard(all, width, only))
        {
            return true;
        }

        var (rounds, gardener) = (plugin.Rounds, plugin.Gardener);
        if (!gardener.Possible)
        {
            return false;
        }

        if (rounds.Going)
        {
            DrawRoundUnderWay(all, rounds.Tour!, width);
            return true;
        }

        if (gardener.Working && all.Homes.FirstOrDefault(h => h.Home.Id == gardener.Last!.Value.Home) is { } busy)
        {
            DrawRoundUnderWay(all, null, width, busy);
            return true;
        }

        return false;
    }

    /// <summary>Draws the card about a round that broke off, or about how a garden went. Returns whether there was one.</summary>
    /// <param name="only">The one garden it may be about, or null for all of them.</param>
    private bool DrawRoundCard(AllGardens all, float width, Estate? only = null)
    {
        var now = plugin.GardenTime.Now;
        var (rounds, gardener) = (plugin.Rounds, plugin.Gardener);
        if (!gardener.Possible)
        {
            return false;
        }

        if (!gardener.Working && all.Homes.FirstOrDefault(h => (only is null || h.Home == only) && Interrupted(h.Home)) is { } broken)
        {
            DrawBrokenRound(all, broken, width);
            return true;
        }

        if (gardener.Last is { } last && !gardener.Working && last.Run != closedReport && (only is null || rounds.Going || last.Home == only.Id) && gardener.Broken(HomeOf(all, last.Home) ?? all.Homes[0].Home) is null
            && all.Homes.FirstOrDefault(h => h.Home.Id == last.Home) is { } done && gardener.At(done.Home, now) is { } run
            && !(rounds.Tour is { Phase: TourPhase.Travels or TourPhase.Inside or TourPhase.Outside }) && run.Items.Any(i => i.Stand is TendStand.Done or TendStand.LeftAlone))
        {
            DrawReport(all, done, run, width);
            return true;
        }

        return false;
    }

    // Whether a round broke off here and there's something to say about it: the player didn't end it, or a bed waits for them.
    private bool Interrupted(Estate home) =>
        plugin.Gardener.Broken(home) is { } check && plugin.Gardener.RoundAt(home) is { } round && (check.Asks.Count > 0 || !(round.Ended || closedRounds.Contains(home.Id)));

    /// <summary>A round that broke off: what was done, what isn't certain, what looking at the beds showed, or a bed the player has to decide about.</summary>
    private void DrawBrokenRound(AllGardens all, HomeGarden garden, float width)
    {
        var (home, page) = garden;
        var now = plugin.GardenTime.Now;
        var gardener = plugin.Gardener;
        var (check, round) = (gardener.Broken(home)!, gardener.RoundAt(home)!);
        var says = new RoundPage(check, page);
        var name = HomeText.Name(home);
        var tour = plugin.Rounds.Tour is { Phase: not TourPhase.Over } going && going.Now == home.Id ? going : null;
        var next = tour?.Next is { } id && HomeOf(all, id) is { } other ? HomeText.Name(other) : null;
        var way = TendWayOf(home, now);
        void GoOn()
        {
            if (tour is not null)
            {
                plugin.Rounds.Again(now);
            }
            else if (TendWayOf(home, now) is { } goes)
            {
                PressTend(home, goes, TendQuestion);
            }
        }

        if (check.Asks is [var ask, ..])
        {
            var where = page.Where([new BedSpot(ask.Planter, ask.Bed, BedReading.Of(ask.Bed, now))]);
            DrawGardenCard(
                width,
                (FontAwesomeIcon.Question, Theme.Attention, Theme.Background),
                $"{HeaderWords.Capital(where)} needs your choice",
                name,
                [.. says.Choice(ask, gardener.Held, plugin.Crops.Name).Select((d, i) => new CardRow(i == 0 ? FontAwesomeIcon.Seedling : FontAwesomeIcon.BoxOpen, d.Tone == Tone.Plain ? Theme.Muted : Theme.Of(d.Tone), d.Title, d.About))],
                $"{(ask.Step.Job == TendJob.Fertilize ? "Fertilising" : "Planting")} it would use another one. EstateKeeper never does that by itself.",
                [
                    new(ask.Step.Job == TendJob.Fertilize ? $"Fertilise {where} again" : $"Plant {where} with another seed", "again", FontAwesomeIcon.Seedling, true, () => Decide(ask, again: true)),
                    new(ask.Step.Job == TendJob.Fertilize ? "Leave it as it is" : "Leave it empty", "leave", null, false, () => Decide(ask, again: false)),
                ],
                null);
            return;
        }

        List<CardButton> buttons = [];
        if (way is not null)
        {
            buttons.Add(new(way.Trip is null ? "Go on here" : $"Go back to {name}", "again", way.Trip is null ? FontAwesomeIcon.Seedling : TravelIcon, true, GoOn));
        }

        if (next is not null)
        {
            buttons.Add(new($"{(way is null ? "On" : "Leave it and go on")} to {next}", "next", TravelIcon, way is null, () =>
            {
                gardener.GiveUp(home);
                plugin.Rounds.GoOn(now);
            }));
        }

        buttons.Add(new(way is null && next is null ? "Done" : "End the round", "end", null, way is null && next is null, () =>
        {
            gardener.GiveUp(home);
            plugin.Rounds.End(now);
            tendWays.Clear();
        }));
        if (!check.Looked)
        {
            DrawGardenCard(
                width,
                (FontAwesomeIcon.Plug, Theme.Attention, Theme.Background),
                RoundPage.Title,
                $"{name}, {says.BrokeOff(round)}",
                [.. says.Before(round).Select(d => new CardRow(d.Tone switch { Tone.Good => FontAwesomeIcon.Check, Tone.Attention => FontAwesomeIcon.Question, _ => FontAwesomeIcon.Minus }, d.Tone == Tone.Plain ? Theme.Muted : Theme.Of(d.Tone), d.Title, d.About))],
                RoundPage.Promise,
                buttons,
                () => closedRounds.Add(home.Id));
            return;
        }

        var changed = check.Beds.Any(b => b.Fate == RoundFate.Changed);
        DrawGardenCard(
            width,
            (FontAwesomeIcon.Redo, Theme.Pending, Theme.Background),
            changed ? $"{name} has changed" : $"{name} is as you left it",
            $"Compared with {says.BrokeOff(round)}",
            [.. says.Found.Select(d => new CardRow(d.Tone switch { Tone.Good => FontAwesomeIcon.Check, Tone.Attention => FontAwesomeIcon.Question, _ => FontAwesomeIcon.Seedling }, d.Tone == Tone.Plain ? Theme.Muted : Theme.Of(d.Tone), d.Title, d.About))],
            way is null ? check.Beds.Any(b => b.Fate == RoundFate.Open) ? "None of it can be done right now. The next round looks at it again." : "Nothing is left to do here, so nothing more is used." : "It's planned afresh from what the beds need now and what's in your bags.",
            buttons,
            () => closedRounds.Add(home.Id));

        void Decide(RoundBed bed, bool again)
        {
            gardener.Decide(home, bed, again);
            tendWays.Clear();
            GardenChanged();
            if (again)
            {
                GoOn();
            }
        }
    }

    private static Estate? HomeOf(AllGardens all, Guid id) => all.Homes.FirstOrDefault(h => h.Home.Id == id)?.Home;

    /// <summary>
    /// What the next round has to do, and the button that starts it. While the player gardens by hand it's their tasks, garden
    /// by garden, and the way to the next one (Renomaly approved the mock-up, 2026-12-26).
    /// </summary>
    private void DrawRoundAhead(AllGardens all, float width)
    {
        const float Pad = 17, Row = 55, Circle = 13;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var clock = all.Homes[0].Page.Clock;
        var stops = all.Stops;
        var on = plugin.Gardener.On;
        var room = width - (2 * Pad);
        var done = all.Done;
        List<Guid> homes = [.. stops.Select(s => s.Home.Id)];
        var note = stops.Count == 0 ? NothingToDo(all)
            : !on ? pen.Fit(fonts.Note, ["Each task is ticked off when you've done it.", "Ticked off when you've done them."], room)
            : plugin.Gathering.Missing is null && plugin.Gathering.ForRound(homes).Count > 0 ? $"{GatherPage.Name} gathers {(plugin.Rounds.GathersFirst(homes, clock.Now) ? "first" : "after the last garden")}. You can stop at any time."
            : plugin.Supplies.ForRound(homes).Count > 0 ? "Shopping's review opens first. You can stop at any time."
            : plugin.Supplies.AfterHarvest(homes) ? "Shopping's review opens after the harvest. You can stop at any time."
            : stops.Count == 1 ? "Travels there and tends it. You can stop at any time." : "Travels to each garden and tends it. You can stop at any time.";
        var lines = pen.Wrap(fonts.Note, note, room);
        var shown = Math.Min(stops.Count, stops.Count == StopsShown + 1 ? stops.Count : StopsShown);
        var more = stops.Count - shown;
        var (skipped, left) = (all.Skipped, all.Left);
        var skips = skipped.Count == 0 ? 0 : SkipHead + (skipped.Count * SkipRow) + 10;
        var lefts = left.Count == 0 ? 0 : SkipHead + (left.Count * SkipRow) + 10;
        var button = on ? stops.Count > 0 : NextByHand(all) is not null;
        var link = !on && plugin.Gardener.Possible;
        var tall = Pad + 26.4f + 12 + ((done.Count + shown) * Row) + (more > 0 ? 24 : 0) + skips + lefts + (button ? 4 + 36 + 9 : 0) + (lines.Count * 18.9f) + (link ? 24 : 0) + Pad - 2;
        CardGround(pen, width, tall);

        var title = GardenRound.Title(clock, byHand: !on);
        var end = pen.Right(fonts.Note, width - Pad, Pad + 5, 18.9f, Theme.Muted, stops.Count == 0 ? string.Empty : HeaderWords.Counted(stops.Count, on ? "stop" : "garden"));
        pen.Write(fonts.Heading, Pad, Pad, 26.4f, Theme.Pale, pen.Fit(fonts.Heading, title, end - Pad - 10));
        var y = Pad + 26.4f + 12;
        for (var i = 0; i < done.Count; i++)
        {
            DrawStopNumber(pen, Pad + Circle, y + 12, i + 1, first: false, joins: i < done.Count + shown - 1 ? Row : 0, FontAwesomeIcon.Check, Theme.Good);
            var x = Pad + (2 * Circle) + 13;
            var to = pen.Right(fonts.NoteStrong, width - Pad, y + 1, 21, Theme.Good, "done") - 10;
            pen.Write(fonts.Strong, x, y, 21, Theme.Muted, pen.Fit(fonts.Strong, HomeText.Name(done[i].Home), to - x));
            pen.Write(fonts.Note, x, y + 21, 18.9f, Theme.Muted, pen.Fit(fonts.Note, done[i].Words, width - Pad - x));
            y += Row;
        }

        for (var i = 0; i < shown; i++)
        {
            var stop = stops[i];
            var (min, max) = (pen.At(Pad - 6, y - 4), pen.At(width - Pad + 6, y + Row - 8));

            // The row opens the garden, and its end leaves it out.
            var skip = width - Pad - (Widgets.LinkWidth(Skip) / scale);
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##stop-{stop.Home.Id}", max - min - new Vector2((width - Pad + 6 - skip + 6) * scale, 0));
#if TEST_COMMANDS
            Qa.TestHook.Press($"gardens.stop.{HomeText.Name(stop.Home)}", ref clicked, stop.Jobs);
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface2), 9 * scale);
            }

            Widgets.Outline(min, max, 9 * scale);
            DrawStopNumber(pen, Pad + Circle, y + 12, done.Count + i + 1, first: i == 0, joins: i < shown - 1 ? Row : 0);
            var x = Pad + (2 * Circle) + 13;
            var font = stop.When.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong;
            var to = pen.Right(font, width - Pad, y + 1, 21, Theme.Quiet(stop.When.Tone), stop.When.Words) - 10;
            pen.Write(fonts.Strong, x, y, 21, Theme.Text, pen.Fit(fonts.Strong, HomeText.Name(stop.Home), to - x));
            pen.Write(fonts.Note, x, y + 21, 18.9f, Theme.Muted, pen.Fit(fonts.Note, stop.Jobs, skip - 12 - x));
            if (SkipLink(pen, skip, y + 19.5f, stop, Skip))
            {
                SkipToday(stop.Home, true);
            }

            if (clicked)
            {
                OpenGarden(stop.Home);
            }

            y += Row;
        }

        if (more > 0)
        {
            pen.Write(fonts.Note, Pad + (2 * Circle) + 13, y - 6, 18.9f, Theme.Muted, $"and {more} more");
            y += 24;
        }

        if (skipped.Count > 0)
        {
            DrawSkipped(skipped, pen, Pad, y, room);
            y += skips;
        }

        if (left.Count > 0)
        {
            DrawLeftToYou(left, pen, Pad, y, room);
            y += lefts;
        }

        if (button)
        {
            y += 4;
            using var high = new Widgets.Buttons(36);
            using var stands = Theme.OnPanel();
            ImGui.SetCursorScreenPos(pen.At(Pad, y));
            DrawStartRound(all, room);
            y += 36 + 9;
        }

        foreach (var line in lines)
        {
            pen.Write(fonts.Note, button ? (width - pen.Width(fonts.Note, line)) / 2 : Pad, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        if (link)
        {
            const string Automate = "Automate gardening";
            var wide = Widgets.LinkWidth(Automate) / scale;
            ImGui.SetCursorScreenPos(pen.At(button ? (width - wide) / 2 : Pad, y + 3));
            var asks = Widgets.LinkText(Automate, "EstateKeeper then walks to your beds and does the tasks. You read what that means before it's turned on.", quiet: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.automate", ref asks);
#endif
            if (asks)
            {
                AutomationNotice.Open(TurnsOnHere);
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    private const string TurnsOnHere = "gardens-automate";

    /// <summary>The notice before automatic gardening is turned on from Gardening's pages.</summary>
    private void DrawAutomationNotice()
    {
        if (AutomationNotice.Draw(plugin, TurnsOnHere))
        {
            allGardens = null;
            tendWays.Clear();
        }
    }

    /// <summary>Gets the way to the next garden of the player's own tasks, or null when they're at the only one. While they still have something to do where they are, it isn't the page's main button.</summary>
    private (GardenStop Stop, Trip Trip, bool Here)? NextByHand(AllGardens all)
    {
        var at = GardenStanding()?.Home.Id;
        var here = all.Stops.Any(s => s.Home.Id == at);
        foreach (var stop in all.Stops)
        {
            if (stop.Home.Id != at && Trip.For(stop.Home) is { } trip)
            {
                return (stop, trip, here);
            }
        }

        return null;
    }

    private string ReviewWords => plugin.Rounds.FellShort ? "Buy the rest" : "Open the review";

    private const string Skip = "Skip";
    private const string Include = "Include";
    private const float SkipHead = 24;
    private const float SkipRow = 28;

    /// <summary>The gardens the player left out of today's round, with what they need and the way back into it.</summary>
    private void DrawSkipped(IReadOnlyList<GardenStop> skipped, Lettering pen, float x, float y, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        Widgets.Rule(pen.At(x, y - 6), width * scale);
        pen.Write(fonts.NoteStrong, x, y + 1, 18.9f, Theme.Muted, "Skipped today");
        y += SkipHead;
        foreach (var stop in skipped)
        {
            var link = x + width - (Widgets.LinkWidth(Include) / scale);
            var font = stop.When.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong;
            var when = link - 14 - pen.Width(font, stop.When.Words);
            pen.Write(font, when, y, SkipRow - 6, Theme.Quiet(stop.When.Tone), stop.When.Words);
            pen.Write(fonts.Body, x, y, SkipRow - 6, Theme.Text, pen.Fit(fonts.Body, HomeText.Name(stop.Home), when - 10 - x));
            if (SkipLink(pen, link, y + 0.5f, stop, Include))
            {
                SkipToday(stop.Home, false);
            }

            y += SkipRow;
        }
    }

    /// <summary>What automatic gardening doesn't do, because the player switched it off.</summary>
    private void DrawLeftToYou(IReadOnlyList<GardenStop> left, Lettering pen, float x, float y, float width)
    {
        var fonts = plugin.Fonts;
        Widgets.Rule(pen.At(x, y - 6), width * ImGuiHelpers.GlobalScale);
        pen.Write(fonts.NoteStrong, x, y + 1, 18.9f, Theme.Muted, "Left for you");
        y += SkipHead;
        foreach (var stop in left)
        {
            var from = pen.Right(fonts.Note, x + width, y, SkipRow - 6, Theme.Muted, stop.Jobs) - 10;
            pen.Write(fonts.Body, x, y, SkipRow - 6, Theme.Text, pen.Fit(fonts.Body, HomeText.Name(stop.Home), from - x));
            y += SkipRow;
        }
    }

    // The link that leaves a garden out of today's round, or takes it back in.
    private static bool SkipLink(Lettering pen, float x, float y, GardenStop stop, string words)
    {
        ImGui.SetCursorScreenPos(pen.At(x, y));
        var name = HomeText.Name(stop.Home);
        var clicked = Widgets.LinkText($"{words}##skip-{stop.Home.Id}", words == Skip ? $"Leave {name} out of {stop.Page.Clock.Today}'s round. Tomorrow's round has it again, and its reminders stay on." : $"Take {name} back into {stop.Page.Clock.Today}'s round.", quiet: words == Skip);
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.{(words == Skip ? "skip" : "include")}.{name}", ref clicked);
#endif
        return clicked;
    }

    /// <summary>Leaves a garden out of today's round, or takes it back in. Whether it's part of the player's rounds stays as it is.</summary>
    private void SkipToday(Estate home, bool skip)
    {
        home.Garden!.SkippedAt = skip ? plugin.GardenTime.Now : null;
        GardenChanged();
    }

    // What EstateKeeper can't see by itself.
    private const string ClickThem = "Click each crop once, so that EstateKeeper knows how it's doing.";

    private static string NothingToDo(AllGardens all)
    {
        var clock = all.Homes[0].Page.Clock;
        return all.Skipped.Count > 0 ? $"Every garden that needs you is skipped {clock.Today}."
            : all.Homes.All(h => h.Page.Garden.NotInRounds) ? "No garden is part of your rounds. You can change that on a garden's page."
            : all.Homes.Any(h => h.Page.Counts.Unknown > 0) && all.Homes.All(h => h.Page.Learning) ? ClickThem
            : GardenWeek.After(all.Week, all.Stops, 1) is [var next] ? $"Nothing to do {clock.Today}. {HomeText.Name(next.Home)} is next, {clock.When(clock.Due(next.At))}."
            : $"Nothing to do {clock.Today}.";
    }

    // A stop's number, and the line down to the next one. The first one stands out; gold is for the button alone.
    private void DrawStopNumber(Lettering pen, float x, float y, int number, bool first, float joins, FontAwesomeIcon? sign = null, Vector4? fill = null)
    {
        const float Half = 13;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        if (joins > 0)
        {
            draw.AddLine(pen.At(x, y + Half + 3), pen.At(x, y + joins - Half - 3), ImGui.GetColorU32(Theme.Middle), 1.5f * scale);
        }

        draw.AddCircleFilled(pen.At(x, y), Half * scale, ImGui.GetColorU32(fill ?? (first ? Theme.Plain : Theme.Surface2)));
        var ink = first || fill is not null ? Theme.Background : Theme.Text;
        if (sign is { } icon)
        {
            pen.Icon(icon, x, y, 11, ink);
            return;
        }

        var words = Figure(number);
        pen.Write(plugin.Fonts.NoteStrong, x - (pen.Width(plugin.Fonts.NoteStrong, words) / 2), y - 9.5f, 18.9f, ink, words);
    }

    /// <summary>Draws the page's main button at the cursor: it starts the round, or travels to its first garden while the player does the rest.</summary>
    private void DrawStartRound(AllGardens all, float width, bool brief = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (!plugin.Gardener.On)
        {
            if (NextByHand(all) is { } next)
            {
                DrawTravel(next.Trip.Place, "##round-travel", next.Here ? TravelLook.Plain : TravelLook.Filled, words: TravelWords(next.Stop, brief), size: new Vector2(brief ? 0 : width * scale, 0));
            }

            return;
        }

        var busy = plugin.Gathering.Going;
        bool clicked;
        using (ImRaii.Disabled(busy))
        {
            clicked = Widgets.PrimaryButton($"{RoundWords(all, brief)}##round-start", new Vector2(width * scale, 0), FontAwesomeIcon.Seedling);
        }

        if (busy && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip($"{GatherPage.Name} is gathering for a plan. You can stop that on the plan's page.");
        }

#if TEST_COMMANDS
        Qa.TestHook.Press(quickDraws ? "garden-button.round" : "gardens.start", ref clicked);
#endif
        if (clicked && !busy)
        {
            StartRound();
        }
    }

    private static string TravelWords(GardenStop next, bool brief) => brief ? "Travel" : $"Travel to {HomeText.Name(next.Home)}";

    private static string RoundWords(AllGardens all, bool brief) => brief ? "Start" : all.Stops.Count == 1 ? $"Tend {HomeText.Name(all.Stops[0].Home)}" : "Start the round";

    /// <summary>Starts the round, once what isn't settled yet is.</summary>
    /// <param name="first">The home the player stands at, when it's to begin there.</param>
    private void StartRound(Estate? first = null)
    {
        var stops = GardensNow().Stops;
        AskToTend([.. stops.Select(s => s.Home)], () =>
        {
            // The player may have left a garden out just now.
            (allGardens, closedReport) = (null, plugin.Gardener.Last?.Run);
            tendWays.Clear();
            plugin.Rounds.Start([.. GardensNow().Stops.OrderBy(s => s.Home != first).Select(s => s.Home.Id)], plugin.GardenTime.Now);
        }, TendQuestion);
    }

    /// <summary>Where the round is, with Stop and Pause.</summary>
    /// <param name="tour">The round, or null when only one garden is tended.</param>
    /// <param name="alone">That garden.</param>
    private void DrawRoundUnderWay(AllGardens all, GardenTour? tour, float width, HomeGarden? alone = null)
    {
        const float Pad = 17, Row = 55, Circle = 13;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var now = plugin.GardenTime.Now;
        List<HomeGarden> homes = tour is null ? [alone!] : [.. tour.Homes.Select(id => all.Homes.FirstOrDefault(h => h.Home.Id == id)).OfType<HomeGarden>()];
        var shops = tour is { Supplies: true };
        var at = tour is null ? 0 : shops ? tour.Behind : tour.Stop - 1;

        // Gathering or shopping is a stop of its own, before the garden it goes to next.
        List<HomeGarden?> stops = [.. homes];
        if (shops)
        {
            stops.Insert(at, null);
        }

        var from = Math.Clamp(at - 1, 0, Math.Max(0, stops.Count - StopsShown));
        var shown = stops.Skip(from).Take(StopsShown).ToList();
        var here = homes[Math.Min(at, homes.Count - 1)];
        var work = shops ? null : TendingAt(here.Home, here.Page, now);
        var lost = tour is { Phase: TourPhase.Travels } && plugin.Rounds.Lost;
        var room = width - (2 * Pad);
        var note = work is not null ? "Move your character to take over." : tour is not null ? TourNote(all, tour) : string.Empty;
        var lines = pen.Wrap(fonts.Note, note, room);
        const float Bar = 7;
        var controls = tour is null ? 36 : TourControlsTall(tour);
        var tall = Pad + 26.4f + 12 + (shown.Count * Row) + (work is null ? 0 : Bar + 10) + controls + 9 + (lines.Count * 18.9f) + Pad - 2;
        CardGround(pen, width, tall);

        var end = homes.Count == 1 || shops ? width - Pad : pen.Right(fonts.Note, width - Pad, Pad + 5, 18.9f, Theme.Muted, $"stop {at + 1} of {homes.Count}");
        pen.Write(fonts.Heading, Pad, Pad, 26.4f, Theme.Pale, pen.Fit(fonts.Heading, tour is null ? "At work" : GardenRound.Title(here.Page.Clock), end - Pad - 10));
        var y = Pad + 26.4f + 12;
        for (var i = 0; i < shown.Count; i++)
        {
            var x = Pad + (2 * Circle) + 13;
            if (shown[i] is not { Home: var home })
            {
                var (sign, trip, stands, tone) = SuppliesStop();
                DrawStopNumber(pen, Pad + Circle, y + 12, 0, first: true, joins: i < shown.Count - 1 ? Row : 0, sign);
                pen.Write(fonts.Strong, x, y, 21, Theme.Text, pen.Fit(fonts.Strong, trip, width - Pad - x));
                pen.Write(fonts.NoteStrong, x, y + 21, 18.9f, tone, pen.Fit(fonts.Note, stands, width - Pad - x));
                y += Row;
                continue;
            }

            var number = from + i - (shops && from + i > at ? 1 : 0);
            var (past, current) = (number < at, number == at && !shops);
            DrawStopNumber(pen, Pad + Circle, y + 12, number + 1, first: current, joins: i < shown.Count - 1 ? Row : 0, past ? FontAwesomeIcon.Check : tour is null ? FontAwesomeIcon.Seedling : null, past ? Theme.Good : null);
            var says = past ? "Tended"
                : !current ? all.Stops.FirstOrDefault(s => s.Home == home)?.Jobs ?? string.Empty
                : lost ? "Not there yet"
                : work is { } busy ? $"{busy.Page.Title}, {busy.Run.Number} of {busy.Run.Items.Count}"
                : tour?.Phase == TourPhase.Inside ? "Waits for you to go inside"
                : tour?.Phase == TourPhase.Outside ? "Waits for you to go outside" : $"On the way{LifestreamTravel.How}";
            pen.Write(fonts.Strong, x, y, 21, past ? Theme.Muted : Theme.Text, pen.Fit(fonts.Strong, HomeText.Name(home), width - Pad - x));
            pen.Write(current ? fonts.NoteStrong : fonts.Note, x, y + 21, 18.9f, current ? lost ? Theme.Attention : Theme.Accent : Theme.Muted, pen.Fit(fonts.Note, says, width - Pad - x));
            y += Row;
        }

        if (work is { } doing)
        {
            DrawStepsBar(new Lettering(ImGui.GetWindowDrawList(), pen.At(Pad, y - 4)), TendParts(doing.Page), room, Bar);
            y += Bar + 10;
        }

        using (Theme.OnPanel())
        using (new Widgets.Buttons(36))
        {
            if (work is { } run && tour is null)
            {
                DrawTendControls(run.Run, pen, width - Pad, y, "card");
            }
            else
            {
                DrawTourControls(pen, Pad, y, room, work?.Run);
            }
        }

        y += controls + 9;
        foreach (var line in lines)
        {
            pen.Write(fonts.Note, (width - pen.Width(fonts.Note, line)) / 2, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    // What a round that isn't at work waits for.
    private string TourNote(AllGardens all, GardenTour tour) =>
        tour.Phase == TourPhase.Travels && plugin.Rounds.Lost && HomeOf(all, tour.Now!.Value) is { } to ? $"The way there broke off. Go to {HomeText.Name(to)} yourself, and it goes on once you're there."
        : tour.Phase == TourPhase.Inside ? "The flowerpots are inside. Go into the house, and it goes on there."
        : tour.Phase == TourPhase.Outside ? "The rest is in the yard. Go outside, and it goes on there."
        : tour.Phase == TourPhase.Gathers ? "It goes on by itself once everything is there. Rare spots can take more than an hour."
        : tour.Phase == TourPhase.Shops ? plugin.Shopping.Running ? "It goes on by itself after the trip."
            : plugin.Rounds.FellShort ? "It can plant what's there, and get the rest next time."
            : "Nothing is bought until you start it. Then it goes on by itself."
        : "It goes on once you're there.";

    // What a round is waiting for: its sign, what it's for, how it stands, and in which colour.
    private (FontAwesomeIcon Sign, string Trip, string Stands, Vector4 Ink) SuppliesStop()
    {
        if (plugin.Rounds.Tour is { Phase: TourPhase.Gathers })
        {
            var plans = plugin.CrossPlans.All.Count(plugin.Gathering.IsFor);
            return (FontAwesomeIcon.MapMarkerAlt, GatherPage.For(plans), plugin.Gathering.Order is { } order ? GatherPage.Stands(order) : "Under way", Theme.Accent);
        }

        const FontAwesomeIcon Sign = FontAwesomeIcon.ShoppingCart;
        var wanted = plugin.Rounds.Tour is { } tour ? plugin.Supplies.ForRound(tour.Homes) : [];
        var trip = wanted switch
        {
            [_] => "Shopping for your plan",
            { Count: > 1 } => $"Shopping for {HeaderWords.Spelled(wanted.Count)} plans",
            _ => "Shopping",
        };
        return plugin.Shopping.Running ? (Sign, trip, "Under way", Theme.Accent)
            : plugin.Rounds.FellShort ? (Sign, trip, "Supplies still missing", Theme.Attention)
            : (Sign, trip, "Waits for your OK", Theme.Attention);
    }

    // While it waits for a trip, the way to Shopping's review stands over the others.
    private float TourControlsTall(GardenTour tour) => tour.Phase == TourPhase.Shops && !plugin.Shopping.Running ? 36 + 9 + 36 : 36;

    // End the round, and Pause while it's at work.
    private void DrawTourControls(Lettering pen, float x, float y, float width, TendRun? run)
    {
        const float Gap = 9;
        var scale = ImGuiHelpers.GlobalScale;
        var waits = run is null && plugin.Rounds.Tour is { Phase: TourPhase.Shops } && !plugin.Shopping.Running;
        var gathers = run is null && plugin.Rounds.Tour is { Phase: TourPhase.Gathers };
        var wide = run is null && !waits && !gathers ? width : (width - Gap) / 2;
        if (waits)
        {
            ImGui.SetCursorScreenPos(pen.At(x, y));
            var reviews = Widgets.PrimaryButton($"{ReviewWords}##round-review", new Vector2(width * scale, 0), FontAwesomeIcon.ShoppingCart);
            y += 36 + 9;
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.review", ref reviews);
#endif
            if (reviews)
            {
                plugin.Rounds.Review();
            }
        }

        if (waits || gathers)
        {
            ImGui.SetCursorScreenPos(pen.At(x + wide + Gap, y));
            var without = Widgets.Button("Go on without##round-without", new Vector2(wide * scale, 0));
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.without", ref without);
#endif
            if (without)
            {
                plugin.Rounds.GoOn(plugin.GardenTime.Now);
            }
        }

        ImGui.SetCursorScreenPos(pen.At(x, y));
        var ends = Widgets.Button("End the round##round-end", new Vector2(wide * scale, 0));
#if TEST_COMMANDS
        Qa.TestHook.Press("gardens.end", ref ends);
#endif
        if (ends)
        {
            plugin.Rounds.End(plugin.GardenTime.Now);
        }

        if (run is null)
        {
            return;
        }

        ImGui.SetCursorScreenPos(pen.At(x + wide + Gap, y));
        var pause = Widgets.PrimaryButton($"{(run.Pausing ? "Resume" : "Pause")}##round-pause", new Vector2(wide * scale, 0), run.Pausing ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.tend-pause", ref pause, run.Pausing);
#endif
        if (pause && run.Pausing)
        {
            run.Resume();
        }
        else if (pause)
        {
            run.Pause();
        }
    }

    /// <summary>How a garden went: what was done, what wasn't, and the way on to the next one.</summary>
    private void DrawReport(AllGardens all, HomeGarden garden, TendRun run, float width)
    {
        var (home, page) = garden;
        var now = plugin.GardenTime.Now;
        var tour = plugin.Rounds.Tour is { } round && round.Homes.Contains(home.Id) ? round : null;
        var report = new TendReport(run, page, plugin.Crops.Name);
        var next = tour?.Next is { } id && HomeOf(all, id) is { } other && tour.Phase != TourPhase.Over ? HomeText.Name(other) : null;
        var badge = report.Fate switch
        {
            TendFate.Fine => (FontAwesomeIcon.Check, Theme.Good, Theme.Background),
            TendFate.Partly => (FontAwesomeIcon.Exclamation, Theme.Attention, Theme.Background),
            _ => (FontAwesomeIcon.ExclamationTriangle, Theme.StopFill, Theme.Text),
        };
        var way = TendWayOf(home, now);
        void Again()
        {
            closedReport = run;
            if (tour is { Phase: not TourPhase.Over })
            {
                plugin.Rounds.Again(now);
            }
            else if (way is not null)
            {
                Tend(home, way);
            }
        }

        List<CardRow> rows = [.. report.Rows.Select(r => new CardRow(r.Tone switch { Tone.Good => FontAwesomeIcon.Check, Tone.Lost => FontAwesomeIcon.Skull, _ => FontAwesomeIcon.TintSlash }, Theme.Of(r.Tone), r.Title, r.About, null))];
        List<CardButton> buttons = [];
        if (report.Fate == TendFate.NeedsYou && report.Dying is { } dying)
        {
            buttons.Add(new($"Water {char.ToLowerInvariant(page.NameOf(dying)[0])}{page.NameOf(dying)[1..]} again", "again", FontAwesomeIcon.Tint, true, Again));
        }
        else if (report.Fate == TendFate.Partly && way is not null)
        {
            buttons.Add(new("Try again", "again", FontAwesomeIcon.Seedling, next is null, Again));
        }

        if (next is not null)
        {
            buttons.Insert(report.Fate == TendFate.Partly ? 0 : buttons.Count, new(report.Fate == TendFate.NeedsYou ? $"Leave it and go on to {next}" : $"On to {next}", "next", TravelIcon, report.Fate != TendFate.NeedsYou, () => plugin.Rounds.GoOn(now)));
            buttons.Add(new("End the round", "end", null, false, () => plugin.Rounds.End(now)));
        }

        DrawGardenCard(width, badge, report.Title, report.About(HomeText.Name(home), tour), rows, report.Note, buttons, next is null ? () => closedReport = run : null);
    }

    /// <summary>A card about a garden: a sign, what it's about, its lines, a note and its buttons.</summary>
    /// <param name="close">What its cross does, or null for a card without one.</param>
    private void DrawGardenCard(float width, (FontAwesomeIcon Sign, Vector4 Fill, Vector4 Ink) badge, string title, string about, IReadOnlyList<CardRow> rows, string note, IReadOnlyList<CardButton> buttons, Action? close)
    {
        const float Pad = 17, Row = 43, Tall = 34, Between = 8;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var room = width - (2 * Pad);
        var lines = note.Length == 0 ? [] : pen.Wrap(fonts.Note, note, room);
        var tall = Pad + 46 + 9 + (rows.Count * Row) + (lines.Count == 0 ? 0 : 11 + (lines.Count * 18.9f)) + (buttons.Count == 0 ? 0 : 12 + (buttons.Count * (Tall + Between)) - Between) + Pad;
        CardGround(pen, width, tall);
        draw.AddCircleFilled(pen.At(Pad + 16, Pad + 23), 16 * scale, ImGui.GetColorU32(badge.Fill));
        pen.Icon(badge.Sign, Pad + 16, Pad + 23, 14, badge.Ink);
        var x = Pad + 32 + 12;
        var end = width - Pad - (close is null ? 0 : 24);
        pen.Write(fonts.Stat, x, Pad + 1, 24, Theme.Text, pen.Fit(fonts.Stat, title, end - x));
        pen.Write(fonts.Note, x, Pad + 26, 18.9f, Theme.Muted, pen.Fit(fonts.Note, about, end - x));
        if (close is not null)
        {
            using var low = new Widgets.Buttons(24);
            ImGui.SetCursorScreenPos(pen.At(width - Pad - 20, Pad + 4));
            var closes = Widgets.IconButton("##card-close", FontAwesomeIcon.Times);
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.card.close", ref closes);
#endif
            if (closes)
            {
                close();
            }
        }

        var y = Pad + 46 + 9;
        using var panel = Theme.OnPanel();
        foreach (var row in rows)
        {
            Widgets.Rule(pen.At(Pad, y), room * scale);
            pen.Icon(row.Sign, Pad + 8, y + (Row / 2), 13, row.Ink);
            var (from, to) = (Pad + 28, width - Pad);
            if (row.Act is var (words, mark, act))
            {
                using var low = new Widgets.Buttons(26);
                to -= Widgets.ButtonWidth(words) / scale;
                ImGui.SetCursorScreenPos(pen.At(to, y + ((Row - 26) / 2)));
                var pressed = Widgets.Button($"{words}##row-{mark}");
#if TEST_COMMANDS
                Qa.TestHook.Press($"gardens.card.{mark}", ref pressed);
#endif
                if (pressed)
                {
                    act();
                }

                to -= 10;
            }

            var (said, detail) = (pen.Fit(fonts.Strong, row.Title, to - from), pen.Fit(fonts.Note, row.About, to - from));
            pen.Write(fonts.Strong, from, y + 3, 20, Theme.Text, said);
            pen.Write(fonts.Note, from, y + 21.5f, 18, Theme.Muted, detail);
            if ((said != row.Title || detail != row.About) && OnRow(pen.At(Pad, y), pen.At(to, y + Row)))
            {
                Widgets.Tooltip($"{row.Title}\n{row.About}");
            }

            y += Row;
        }

        if (lines.Count > 0)
        {
            Widgets.Rule(pen.At(Pad, y), room * scale);
            y += 11;
            foreach (var line in lines)
            {
                pen.Write(fonts.Note, Pad, y, 18.9f, Theme.Muted, line);
                y += 18.9f;
            }
        }

        y += 12;
        using (new Widgets.Buttons(Tall))
        {
            foreach (var button in buttons)
            {
                ImGui.SetCursorScreenPos(pen.At(Pad, y));
                var size = new Vector2(room * scale, 0);
                var words = $"{pen.Fit(fonts.Strong, button.Words, room - 50)}##card-{button.Mark}";
                var pressed = button.Main ? Widgets.PrimaryButton(words, size, button.Icon) : button.Icon is { } icon ? Widgets.IconTextButton(icon, words, size) : Widgets.Button(words, size);
#if TEST_COMMANDS
                Qa.TestHook.Press($"gardens.card.{button.Mark}", ref pressed);
#endif
                if (pressed)
                {
                    button.Do();
                }

                y += Tall + Between;
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    // Whether a small window has the bar with the round at its foot.
    private bool GardenFootShown(AllGardens all) => gardenDay == 0 && (plugin.Rounds.Going || plugin.Gardener.Working || all.Stops.Count > 0);

    /// <summary>The bar at the foot of a small window: the round and the button that starts it, or where it is.</summary>
    private void DrawRoundFoot(AllGardens all, DateTimeOffset now)
    {
        const float Side = 18, Top = (TendFoot - 28) / 2;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var width = ImGui.GetWindowWidth() / scale;
        var pen = DrawFootGround(width);
        using var low = new Widgets.Buttons(28);
        var end = width - Side;
        string first, second;
        var ink = Theme.Muted;
        if (plugin.Gardener.Working && all.Homes.FirstOrDefault(h => h.Home.Id == plugin.Gardener.Last!.Value.Home) is { } busy && TendingAt(busy.Home, busy.Page, now) is { } work)
        {
            end = DrawTendControls(work.Run, pen, end, Top, "round-foot");
            (first, second) = (HomeText.Name(busy.Home), work.Page.Short);
        }
        else if (plugin.Rounds.Tour is { Phase: not TourPhase.Over } tour)
        {
            if (tour.Phase == TourPhase.Shops && !plugin.Shopping.Running)
            {
                end -= Widgets.IconTextButtonWidth(FontAwesomeIcon.ShoppingCart, ReviewWords) / scale;
                ImGui.SetCursorScreenPos(pen.At(end, Top));
                var reviews = Widgets.PrimaryButton($"{ReviewWords}##foot", icon: FontAwesomeIcon.ShoppingCart);
#if TEST_COMMANDS
                Qa.TestHook.Press("gardens.review", ref reviews);
#endif
                if (reviews)
                {
                    plugin.Rounds.Review();
                }

                end -= 9;
            }

            if (tour.Supplies && !plugin.Shopping.Running)
            {
                // Where there's no room for it, it's in the garden button's window.
                var without = Widgets.ButtonWidth("Go on without") / scale;
                if (end - without - (Widgets.ButtonWidth("End the round") / scale) - Side > 175)
                {
                    end -= without;
                    ImGui.SetCursorScreenPos(pen.At(end, Top));
                    var goes = Widgets.Button("Go on without##foot");
#if TEST_COMMANDS
                    Qa.TestHook.Press("gardens.without", ref goes);
#endif
                    if (goes)
                    {
                        plugin.Rounds.GoOn(now);
                    }

                    end -= 9;
                }
            }

            end -= Widgets.ButtonWidth("End the round") / scale;
            ImGui.SetCursorScreenPos(pen.At(end, Top));
            var ends = Widgets.Button("End the round##foot");
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.end", ref ends);
#endif
            if (ends)
            {
                plugin.Rounds.End(now);
            }

            if (tour.Now is not { } next)
            {
                (_, first, second, ink) = SuppliesStop();
            }
            else
            {
                (first, second) = (HomeOf(all, next) is { } to ? HomeText.Name(to) : "Your round", $"stop {tour.Stop} of {tour.Homes.Count}");
            }
        }
        else
        {
            var stop = all.Stops[0];
            var brief = width < 540;
            var on = plugin.Gardener.On;
            var next = on ? null : NextByHand(all);
            if (on || next is not null)
            {
                end -= (on ? Widgets.IconTextButtonWidth(FontAwesomeIcon.Seedling, RoundWords(all, brief)) : Widgets.TravelButtonWidth(TravelIcon, TravelWords(next!.Value.Stop, brief))) / scale;
                ImGui.SetCursorScreenPos(pen.At(end, Top));
                DrawStartRound(all, (width - Side) - end, brief);
            }

            first = $"{GardenRound.Title(all.Homes[0].Page.Clock, byHand: !on)}, {HeaderWords.Counted(all.Stops.Count, on ? "stop" : "garden")}";
            second = $"{HomeText.Name(stop.Home)}{(all.Stops.Count > 1 ? " first" : string.Empty)}, {stop.When.Words}";
            ink = Theme.Quiet(stop.When.Tone);
        }

        pen.Write(fonts.NoteStrong, Side, 7, 19, Theme.Text, pen.Fit(fonts.NoteStrong, first, end - Side - 12));
        pen.Write(fonts.Note, Side, 26, 18.9f, ink, pen.Fit(fonts.Note, second, end - Side - 12));
    }

    /// <summary>The ground of the bar at a small window's foot. Returns the pen for its words, starting at its left.</summary>
    private Lettering DrawFootGround(float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var min = ImGui.GetWindowPos() + new Vector2(0, ImGui.GetWindowHeight() - (TendFoot * scale));
        var max = min + (new Vector2(width, TendFoot) * scale);
        draw.PushClipRect(min, max, false);
        draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottom);
        Widgets.Rule(min, width * scale);
        draw.PopClipRect();
        footFrame = ImGui.GetFrameCount();
        return new Lettering(draw, min);
    }
}
