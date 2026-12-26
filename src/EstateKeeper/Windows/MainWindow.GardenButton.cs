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
/// The garden button, beside the Address Book's (Renomaly, 2026-12-24: "Gardening should have a similar popup to the
/// address book that has three options"). At a home it opens that home's beds, and anywhere else a list of all gardens.
/// </summary>
internal sealed partial class MainWindow
{
    // How often it looks where the player stands.
    private const int StandingAgainMs = 500;

    // In the order they're offered, with Renomaly's words.
    internal static readonly (GardenButtonShown Choice, string Words)[] GardenButtonChoices =
    [
        (GardenButtonShown.Never, "Disable"),
        (GardenButtonShown.OnEstate, "Only show while on estate"),
        (GardenButtonShown.Always, "Always visible"),
    ];

    private Floating? gardenFloating;

    // The home the player stands at, and whether that's in its yard.
    private (Estate? Home, bool Outside, long At) standing = (null, false, long.MinValue);

    // How tall what's between the window's name and its last line was a frame ago.
    private float quickGardenTall;

    private Floating GardenFloating => gardenFloating ??= new Floating(
        "garden",
        FontAwesomeIcon.Seedling,
        () => plugin.Configuration.GardenButtonPosition,
        at => plugin.Configuration.GardenButtonPosition = at,
        () => plugin.Configuration.GardenButtonLocked,
        locked => plugin.Configuration.GardenButtonLocked = locked)
    {
        Counts = true,
    };

#if QA_BUILD
    /// <summary>Gets or sets the home a test has the player stand at and whether that's in its yard, or null for where they are.</summary>
    internal (Estate? Home, bool Outside)? QaStanding { get; set; }

    /// <summary>Shows the gardens anew after a test changed them.</summary>
    internal void QaGardenChanged()
    {
        standing.At = long.MinValue;
        gardenPages.Clear();
        allGardens = null;
    }

#endif
    /// <summary>Gets the home with a garden the player stands at, and whether that's in its yard.</summary>
    private (Estate Home, GardenPage Page, bool Outside)? GardenHere(DateTimeOffset now) =>
        GardenStanding() is { } at && GardenOf(at.Home, now) is { } page ? (at.Home, page, at.Outside) : null;

    /// <summary>Gets the home with a garden the player stands at, without what there is to say about it.</summary>
    internal (Estate Home, bool Outside)? GardenStanding()
    {
        var ticks = Environment.TickCount64;
        if (standing.At == long.MinValue || ticks - standing.At >= StandingAgainMs)
        {
            var inside = HomeStandingIn();
            var yard = inside is null && EstateTracker.PlotOutside() is { } outside ? plugin.Store.Estates.HomeAt(outside.World, outside.Address) : null;
            standing = (inside ?? yard, yard is not null, ticks);
#if QA_BUILD
            if (QaStanding is var (at, plot))
            {
                standing = (at, plot, ticks);
            }
#endif
        }

        return standing.Home is { Garden.Planters.Count: > 0 } home ? (home, standing.Outside) : null;
    }

    /// <summary>Draws the garden button and, when it's open, its window. Hooked to the UI draw every frame.</summary>
    internal void DrawGardenButton()
    {
        var button = GardenFloating;
        var shown = plugin.Configuration.GardenButton;
        if (shown == GardenButtonShown.Never || !RoomForButtons(hideInDuty: true))
        {
            button.Open = false;
            return;
        }

        var now = plugin.GardenTime.Now;
        var here = GardenHere(now);
        if (shown == GardenButtonShown.OnEstate && here is null)
        {
            button.Open = false;
            return;
        }

        using var theme = Theme.Push();
        var scale = ImGuiHelpers.GlobalScale;

        // Until it's moved it stands beside the Address Book's, wherever that is.
        var beside = plugin.Configuration.DirectoryButtonPosition ?? FloatingStart();
        var step = (FloatingSide + FloatingGap) * scale;
        var start = beside with { X = beside.X - step >= ImGui.GetMainViewport().WorkPos.X ? beside.X - step : beside.X + step };

        // A garden that was just seen for the first time is among them at once.
        if (here is { } seen && GardensNow().Homes.All(h => h.Home != seen.Home))
        {
            allGardens = null;
        }

        var all = GardensNow();
        if (all.Homes.Count == 0)
        {
            button.Open = false;
            return;
        }

        var done = WorkDone();
        FloatingBadge? badge = done is null && GardenBadge.Of(here is { } mine ? [mine.Page] : all.Homes.Select(h => h.Page), now) is var (words, tone)
            ? tone == Tone.Lost ? new(words, Theme.StopFill, Theme.Text) : new(words, Theme.Of(tone), Theme.OnAccent) : null;

        // The button is as blue as the Address Book's. Its window has the colours of the Gardening pages.
        var colours = plugin.Configuration.ColoursFollowHome ? Palette.For(GardensDistrict) : null;
        DrawFloating(button, start, badge, done, DrawGardenButtonMenu, () => new Vector2(366 * scale, QuickGardenHeight()), panel: false, colours, () =>
        {
            quickDraws = true;
            try
            {
                DrawQuickGarden(here, all);
            }
            finally
            {
                quickDraws = false;
            }
        });
    }

    // How much of the work that goes on is done, all gardens of a round together, or null.
    private float? WorkDone()
    {
        var part = plugin.Gardener is { Working: true, Last: { } last } ? last.Run.Items.Count(i => i.Stand is TendStand.Done or TendStand.LeftAlone) / (float)Math.Max(1, last.Run.Items.Count) : (float?)null;
        return plugin.Rounds.Going && plugin.Rounds.Tour is { } tour ? (tour.Stop - 1 + (part ?? 0)) / tour.Homes.Count : part;
    }

    private void DrawGardenButtonMenu()
    {
        var button = GardenFloating;
        var pen = new Lettering(ImGui.GetWindowDrawList(), default);
        var wide = (GardenButtonChoices.Max(c => pen.Width(plugin.Fonts.Strong, c.Words)) + MenuIndent + 6) * ImGuiHelpers.GlobalScale;
        if (MenuRow(OpenGardening, FontAwesomeIcon.Seedling, wide))
        {
            LeaveQuickGarden(() => OpenPage(MainTab.Gardens));
        }

        if (MenuRow(button.Locked() ? "Unlock position" : "Lock position", button.Locked() ? FontAwesomeIcon.LockOpen : FontAwesomeIcon.Lock, wide))
        {
            LockFloating(button);
        }

        Widgets.Divider();
        foreach (var (choice, words) in GardenButtonChoices)
        {
            var chosen = plugin.Configuration.GardenButton == choice;
            if (!MenuRow(words, chosen ? FontAwesomeIcon.Check : null, wide, chosen) || chosen)
            {
                continue;
            }

            ChooseGardenButton(choice);
            if (choice == GardenButtonShown.Never)
            {
                Plugin.ChatGui.Print("The garden button is hidden. Turn it back on in Settings, Gardening.", "EstateKeeper");
            }
        }
    }

    private const float MenuIndent = 28;

    /// <summary>One line of the button's menu: a sign or a tick, and what it does. Returns whether it was clicked.</summary>
    /// <param name="wide">How wide the menu is, in pixels.</param>
    /// <param name="chosen">Whether it's the choice that stands.</param>
    private bool MenuRow(string words, FontAwesomeIcon? sign, float wide, bool chosen = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var tall = ImGui.GetTextLineHeight() / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var clicked = ImGui.Selectable($"##{words}", false, ImGuiSelectableFlags.None, new Vector2(wide, tall * scale));
#if TEST_COMMANDS
        Qa.TestHook.Press($"garden-button.menu.{words}", ref clicked, chosen);
#endif
        if (sign is { } icon)
        {
            pen.Icon(icon, 9, tall / 2, 13, chosen ? Theme.Accent : Theme.Muted);
        }

        pen.Write(chosen ? plugin.Fonts.Strong : plugin.Fonts.Body, MenuIndent, 0, tall, Theme.Text, words);
        return clicked;
    }

    private void ChooseGardenButton(GardenButtonShown choice)
    {
        plugin.Configuration.GardenButton = choice;
        plugin.SaveConfiguration();
    }

    /// <summary>Goes from the button's window to EstateKeeper's own.</summary>
    private void LeaveQuickGarden(Action open)
    {
        GardenFloating.Open = false;
        OpenWhole();
        open();
    }

    // Whether the button's window is what's being drawn. What it shares with the pages opens EstateKeeper from there, and
    // asks its questions there.
    private bool quickDraws;

    private void GoTo(Action open)
    {
        if (quickDraws)
        {
            LeaveQuickGarden(open);
        }
        else
        {
            open();
        }
    }

    private string TendQuestion => quickDraws ? TendQuestionQuick : TendQuestionHere;

    private const string OpenGardening = "Open Gardening";

    // The window's last line, the line under its name, and a bed.
    private const float QuickFoot = 42, QuickAbout = 19, QuickBed = 72;

    private float QuickGardenHeight()
    {
        var scale = ImGuiHelpers.GlobalScale;
        return (22 * scale) + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y + ((QuickAbout + QuickFoot) * scale) + Math.Max(60 * scale, quickGardenTall);
    }

    private void DrawQuickGarden((Estate Home, GardenPage Page, bool Outside)? here, AllGardens all)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var now = plugin.GardenTime.Now;
        var tour = plugin.Rounds.Going ? plugin.Rounds.Tour : null;
        var tending = here is { } mine ? TendingAt(mine.Home, mine.Page, now) : null;
        var name = here is { } there ? HomeText.Card(there.Home, HouseSize(there.Home)).Name : string.Empty;
        DrawFloatingHead(GardenFloating, tending?.Page.Title ?? (here is not null ? name : GardenRound.Title(all.Homes[0].Page.Clock, byHand: !plugin.Gardener.On)));
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var foot = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (QuickFoot * scale);
        var stop = tour is null ? string.Empty : tour.Phase == TourPhase.Shops ? ShoppingStop().Trip : $"Stop {tour.Stop} of {tour.Homes.Count}";
        var about = tending is { } work ? tour is null ? work.Page.LineAt(name) : $"{stop} · {name}"
            : here is { Home: var at } ? at.Nickname is { Length: > 0 } ? HomeText.Address(at) : HomeText.About(at, HouseSize(at), NameOf)
            : tour is not null ? stop
            : all.Stops.Count == 0 ? $"Nothing to do {all.Homes[0].Page.Clock.Today}"
            : $"{all.Stops.Count} of {HeaderWords.Counted(all.Homes.Count, "garden")} to tend";
        pen.Write(fonts.Note, 0, -4, QuickAbout, Theme.Muted, pen.Fit(fonts.Note, about, width));
        ImGui.SetCursorScreenPos(pen.At(0, about.Length > 0 ? QuickAbout + 3 : 0));
        DrawScroll("##quick-garden", foot, () =>
        {
            var from = ImGui.GetCursorScreenPos().Y;
            var room = ImGui.GetContentRegionAvail().X / scale;
            if (here is { } at)
            {
                // How it went, or what broke off, is the news and stands over the beds.
                var card = tending is null && DrawRoundCard(all, room, only: at.Home);
                if (card)
                {
                    ImGui.Dummy(new Vector2(0, 10 * scale));
                }

                DrawQuickBeds(all, at.Home, at.Page, at.Outside, room);
                if (tending is { } busy)
                {
                    DrawQuickWork(busy.Run, busy.Page, room);
                }
                else if (!card)
                {
                    DrawQuickStart(all, at.Home, at.Page, at.Outside, tour, room, now);
                }
            }
            else
            {
                DrawQuickRound(all, tour, room);
            }

            ImGui.Dummy(new Vector2(0, 8 * scale));
            quickGardenTall = ImGui.GetCursorScreenPos().Y - from;
        });
        DrawTendQuestion(TendQuestionQuick);
        DrawQuickGardenFoot(here, all, tour, new Lettering(ImGui.GetWindowDrawList(), new Vector2(pen.At(0, 0).X, foot)), width);
    }

    // A few quiet words over the window's width.
    private void DrawQuickLines(string words, float width, float under = 10)
    {
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var y = 0f;
        foreach (var line in pen.Wrap(plugin.Fonts.Note, words, width))
        {
            pen.Write(plugin.Fonts.Note, 0, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + under) * ImGuiHelpers.GlobalScale);
    }

    /// <summary>The beds of the home the player stands at, as on Today: the patches in its yard, or the flowerpots inside.</summary>
    private void DrawQuickBeds(AllGardens all, Estate home, GardenPage page, bool outside, float width)
    {
        if (page.Learning)
        {
            DrawQuickLines("Click each bed once, so that EstateKeeper knows what grows there.", width, under: 8);
        }

        bool? pots = page.Spots.Any(s => s.Pot) && page.Spots.Any(s => !s.Pot) ? !outside : null;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var tall = DrawGardenBlock(all, new HomeGarden(home, page), all.Week[0], pen, 0, 0, width, QuickBed, pots);
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall + 12) * ImGuiHelpers.GlobalScale);
    }

    /// <summary>How far it is with the beds over it, with Stop and Pause.</summary>
    private void DrawQuickWork(TendRun run, TendPage page, float width)
    {
        const float Bar = 7, Tall = 30;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        using var low = new Widgets.Buttons(Tall);
        DrawStepsBar(pen, TendParts(page), width, Bar);
        var end = DrawTendControls(run, pen, width, Bar + 12, "quick");
        pen.Write(plugin.Fonts.Note, 0, Bar + 12, Tall, Theme.Muted, pen.Fit(plugin.Fonts.Note, page.Short, end - 12));
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, Bar + 12 + Tall) * ImGuiHelpers.GlobalScale);
    }

    /// <summary>What can be started at a home: the round, which begins here, or this garden alone.</summary>
    private void DrawQuickStart(AllGardens all, Estate home, GardenPage page, bool outside, GardenTour? tour, float width, DateTimeOffset now)
    {
        if (tour is not null)
        {
            DrawQuickTour(all, tour, width);
            return;
        }

        if (!plugin.Gardener.On)
        {
            return;
        }

        var way = TendWayOf(home, now);
        var others = all.Stops.Where(s => s.Home != home).Select(s => HomeText.Name(s.Home)).ToList();
        var joins = all.Stops.Count > others.Count;
        if (way is null && others.Count == 0)
        {
            DrawQuickLines(!joins ? NothingToDo(all) : outside ? "The rest is inside the house." : "The rest is in the yard.", width, under: 0);
            return;
        }

        const float Tall = 36, Gap = 9;
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        using (new Widgets.Buttons(Tall))
        {
            const string Round = "Start the round";
            var round = others.Count > 0 && (joins || way is null);
            ImGui.SetCursorScreenPos(pen.At(0, 0));
            var wide = Widgets.IconTextButtonWidth(FontAwesomeIcon.Seedling, round ? Round : TendPage.Press);
            if (round ? Pressed(Widgets.PrimaryButton($"{Round}##quick-round", icon: FontAwesomeIcon.Seedling), "round") : Pressed(Widgets.PrimaryButton($"{TendPage.Press}##quick-tend", icon: FontAwesomeIcon.Seedling), "tend"))
            {
                Begin(round);
            }

            if (others.Count > 0 && way is not null)
            {
                ImGui.SetCursorScreenPos(pen.At((wide / scale) + Gap, 0));
                if (round ? Pressed(Widgets.Button("Only here##quick-tend"), "tend") : Pressed(Widgets.Button($"{Round}##quick-round"), "round"))
                {
                    Begin(!round);
                }
            }
        }

        var says = others.Count > 0 && joins ? GardenRound.HereFirst(others)
            : way is null ? [$"Nothing to do here. {others[0]} is next."]
            : others.Count > 0 ? [$"This garden isn't part of {page.Clock.Today}'s round", "Not part of the round"]
            : [GardenRound.Say(page, way.Steps)];
        pen.Write(plugin.Fonts.Note, 0, Tall + 8, 18.9f, Theme.Muted, pen.Fit(plugin.Fonts.Note, [.. says], width));
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, Tall + 8 + 18.9f) * scale);

        void Begin(bool round)
        {
            if (round)
            {
                StartRound(home);
            }
            else if (way is not null)
            {
                PressTend(home, way, TendQuestionQuick);
            }
        }

        static bool Pressed(bool clicked, string mark)
        {
#if TEST_COMMANDS
            Qa.TestHook.Press($"garden-button.{mark}", ref clicked);
#endif
            return clicked;
        }
    }

    /// <summary>What a round that goes on waits for, and the button that ends it.</summary>
    private void DrawQuickTour(AllGardens all, GardenTour tour, float width)
    {
        DrawQuickLines(TourNote(all, tour), width);
        var tall = TourControlsTall(tour);
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        using (new Widgets.Buttons(36))
        {
            DrawTourControls(pen, 0, 0, width, null);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * ImGuiHelpers.GlobalScale);
    }

    /// <summary>The round away from the gardens: its stops, the gardens that need nothing, and the button that starts it.</summary>
    private void DrawQuickRound(AllGardens all, GardenTour? tour, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var card = DrawRoundCard(all, width);
        if (card)
        {
            ImGui.Dummy(new Vector2(0, 8 * scale));
        }

        if (tour is not null)
        {
            for (var i = 0; i < tour.Homes.Count; i++)
            {
                if (HomeOf(all, tour.Homes[i]) is { } home)
                {
                    var (past, current) = (i < tour.Behind, i == tour.Behind);
                    var stop = all.Stops.FirstOrDefault(s => s.Home == home);
                    DrawQuickRow(home, past ? string.Empty : stop?.Jobs ?? string.Empty, past ? new("Tended", Tone.Good) : !current ? null
                        : plugin.Rounds.Lost ? new("Not there yet", Tone.Attention) : tour.Phase == TourPhase.Travels ? new("On the way", Tone.Pick) : null, width);
                }
            }

            if (!card)
            {
                DrawQuickTour(all, tour, width);
            }

            return;
        }

        foreach (var stop in all.Stops)
        {
            DrawQuickRow(stop.Home, stop.Jobs, stop.When, width);
        }

        foreach (var (home, page) in all.Homes.Where(h => all.Stops.All(s => s.Home != h.Home)))
        {
            DrawQuickRow(home, page.Call.Words, all.Skipped.Any(s => s.Home == home) ? new($"Skipped {page.Clock.Today}", Tone.Plain) : null, width);
        }

        if (!card && (plugin.Gardener.On ? all.Stops.Count > 0 : NextByHand(all) is not null))
        {
            ImGui.Dummy(new Vector2(0, 4 * scale));
            using var high = new Widgets.Buttons(36);
            DrawStartRound(all, width);
        }
    }

    /// <summary>A home's garden in the round. A click opens it.</summary>
    /// <param name="about">What there is to do.</param>
    /// <param name="when">Why now, or how far the round is with it.</param>
    private void DrawQuickRow(Estate home, string about, StatusText? when, float width)
    {
        const float Tall = 58, Line = 20, X = 54 + 11;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var (min, max) = (pen.At(0, 0), pen.At(width, Tall));
        var clicked = ImGui.InvisibleButton($"##quick-garden-{home.Id}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"garden-button.{HomeText.Name(home)}", ref clicked, about);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(min, max);
        }

        Widgets.Outline(min, max, 6 * scale);
        Widgets.Rule(min, width * scale);
        DrawHomePicture(home, pen.At(0, (Tall - 35) / 2), new Vector2(54, 35));
        var top = (Tall - ((about.Length > 0 ? 2 : 1) * Line)) / 2;
        var end = when is { } says ? pen.Right(says.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong, width, top, Line, Theme.Quiet(says.Tone), says.Words) - 10 : width;
        pen.Write(fonts.Strong, X, top, Line, Theme.Text, pen.Fit(fonts.Strong, HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name), end - X));
        pen.Write(fonts.Note, X, top + Line, Line, Theme.Muted, pen.Fit(fonts.Note, about, width - X));
        if (clicked)
        {
            LeaveQuickGarden(() => OpenGarden(home));
        }

        ImGui.SetCursorScreenPos(pen.At(0, Tall));
    }

    /// <summary>The window's last line: where the round goes next, what else there is here, or how far the plan is, and the way to Gardening.</summary>
    private void DrawQuickGardenFoot((Estate Home, GardenPage Page, bool Outside)? here, AllGardens all, GardenTour? tour, Lettering pen, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var note = plugin.Fonts.Note;
        Widgets.Rule(pen.At(0, 0), width * scale);
        var room = width - (Widgets.LinkWidth(OpenGardening) / scale) - 14;
        if (tour?.Next is { } next && HomeOf(all, next) is { } then)
        {
            pen.Write(note, 0, 0, QuickFoot, Theme.Muted, pen.Fit(note, $"Next: {HomeText.Name(then)}", room));
        }
        else if (here is { } at && Others(at.Page, at.Outside) is { } others)
        {
            pen.Write(note, 0, 0, QuickFoot, Theme.Of(others.Tone), pen.Fit(note, others.Words, room));
        }
        else if (here is not { } mine || !mine.Page.Garden.Planters.Any(p => all.Keeps(mine.Home, p) is not null))
        {
            // Beds that are reserved for a plan say how far it is themselves.
            DrawQuickPlan(all, pen, room);
        }

        ImGui.SetCursorScreenPos(pen.At(width - (Widgets.LinkWidth(OpenGardening) / scale), (QuickFoot - 21) / 2));
        var clicked = Widgets.LinkText(OpenGardening);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden-button.all", ref clicked);
#endif
        if (clicked)
        {
            LeaveQuickGarden(() => OpenPage(MainTab.Gardens));
        }

        // The beds that aren't among those above: the flowerpots while the player is outside, else the patches.
        static StatusText? Others(GardenPage page, bool outside)
        {
            if (!page.Spots.Any(s => s.Pot) || page.Spots.All(s => s.Pot))
            {
                return null;
            }

            var spots = page.Spots.Where(s => s.Pot == outside).ToList();
            var (water, ready, part) = (spots.Count(s => s.Reading.ToWater), spots.Count(s => s.Reading.State == BedState.Ready), outside ? "inside" : "in the yard");
            return water > 0 ? new($"{Figure(water)} to water {part}", Tone.Attention) : ready > 0 ? new($"{Figure(ready)} ready {part}", Tone.Good) : null;
        }
    }

    // How far the player's plan is. A click opens it.
    private void DrawQuickPlan(AllGardens all, Lettering pen, float room)
    {
        if (all.Plans.Plans.FirstOrDefault(p => !p.Progress.Done) is not { Use: { } use } plan)
        {
            return;
        }

        var note = plugin.Fonts.Note;
        var stands = CrossPage.Now(use, plan.Progress, all.Homes[0].Page.Clock);
        var words = pen.Fit(note, [$"Plan: {stands}", stands], room);
        ImGui.SetCursorScreenPos(pen.At(0, 6));
        var clicked = ImGui.InvisibleButton("##quick-plan", new Vector2(pen.Width(note, words), QuickFoot - 12) * ImGuiHelpers.GlobalScale);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden-button.plan", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), 4 * ImGuiHelpers.GlobalScale);
        pen.Write(note, 0, 0, QuickFoot, ImGui.IsItemHovered() ? Theme.Plain : Theme.Pending, words);
        if (clicked)
        {
            LeaveQuickGarden(() => OpenPlan(use));
        }
    }
}
