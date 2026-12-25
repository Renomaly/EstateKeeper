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
    private static readonly (GardenButtonShown Choice, string Words)[] GardenButtonChoices =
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

        var now = DateTimeOffset.UtcNow;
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

        var all = GardensNow();
        var (water, ready) = here is { Page.Counts: var counts } ? (counts.ToWater, counts.Ready) : (all.ToWater, all.Ready);
        (string, Vector4)? badge = water > 0 ? (Figure(water), Theme.Attention) : ready > 0 ? (Figure(ready), Theme.Good) : null;
        DrawFloating(button, start, badge, DrawGardenButtonMenu, () => new Vector2(366 * scale, QuickGardenHeight(here is not null)), Theme.Background, () => DrawQuickGarden(here, all));
    }

    private void DrawGardenButtonMenu()
    {
        if (ImGui.MenuItem("Open All gardens"))
        {
            LeaveQuickGarden(() => OpenPage(MainTab.Gardens));
        }

        Widgets.Divider();
        foreach (var (choice, words) in GardenButtonChoices)
        {
            if (ImGui.MenuItem(words, string.Empty, plugin.Configuration.GardenButton == choice))
            {
                ChooseGardenButton(choice);
                if (choice == GardenButtonShown.Never)
                {
                    Plugin.ChatGui.Print("The garden button is hidden. Turn it back on from All gardens in EstateKeeper.", "EstateKeeper");
                }
            }
        }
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

    // The window's last line, and the line under a home's name.
    private const float QuickFoot = 42, QuickAddress = 19;

    private float QuickGardenHeight(bool home)
    {
        var style = ImGui.GetStyle();
        var scale = ImGuiHelpers.GlobalScale;
        return (11 * scale) + ImGui.GetFrameHeight() + style.ItemSpacing.Y + (((home ? QuickAddress : 0) + QuickAddress + 8 + QuickFoot) * scale) + Math.Max(60 * scale, quickGardenTall);
    }

    private void DrawQuickGarden((Estate Home, GardenPage Page, bool Outside)? here, AllGardens all)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var now = DateTimeOffset.UtcNow;
        var tending = here is { } mine ? TendingAt(mine.Home, mine.Page, now) : null;
        var name = here is { } there ? HomeText.Card(there.Home, HouseSize(there.Home)).Name : "Your gardens";
        DrawFloatingHead(GardenFloating, tending?.Page.Title ?? name);
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var foot = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (QuickFoot * scale);
        var about = tending is { } work ? work.Page.LineAt(name)
            : here is { Home: var at } ? at.Nickname is { Length: > 0 } ? HomeText.Address(at) : HomeText.About(at, HouseSize(at), NameOf)
            : all.Homes.Count > 1 ? $"{HeaderWords.Capital(HeaderWords.Spelled(all.Homes.Count))} homes, the most urgent first"
            : string.Empty;
        pen.Write(fonts.Note, 0, -4, QuickAddress, Theme.Muted, pen.Fit(fonts.Note, about, width));
        ImGui.SetCursorScreenPos(pen.At(0, about.Length > 0 ? QuickAddress + 2 : 0));
        DrawScroll("##quick-garden", foot, () =>
        {
            var from = ImGui.GetCursorScreenPos().Y;
            if (here is { } at)
            {
                DrawQuickBeds(at.Home, at.Page, at.Outside, width);
                DrawQuickTend(at.Home, tending, width, now);
            }
            else
            {
                DrawQuickHomes(all, width);
            }

            quickGardenTall = ImGui.GetCursorScreenPos().Y - from;
        });
        DrawTendQuestion(TendQuestionQuick);
        DrawQuickGardenFoot(here, all, new Lettering(ImGui.GetWindowDrawList(), new Vector2(pen.At(0, 0).X, foot)), width);
    }

    /// <summary>The beds of the home the player stands at: the patches in its yard, or the flowerpots inside.</summary>
    private void DrawQuickBeds(Estate home, GardenPage page, bool outside, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pots = page.Spots.Any(s => s.Pot);
        PlanterKind? only = pots && page.Spots.Any(s => !s.Pot) ? outside ? PlanterKind.Deluxe : PlanterKind.Flowerpot : null;
        if (page.Learning)
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            var y = 0f;
            foreach (var line in pen.Wrap(plugin.Fonts.Note, "Click each one once: the game only tells what grows there when you do.", width))
            {
                pen.Write(plugin.Fonts.Note, 0, y, 18.9f, Theme.Text, line);
                y += 18.9f;
            }

            ImGui.SetCursorScreenPos(pen.At(0, y + 8));
        }

        DrawPlanters(home, page, width, only, quick: true);
        ImGui.Dummy(new Vector2(0, 5 * scale));
    }

    /// <summary>Every home with a garden, the one that needs the player first at the top.</summary>
    private void DrawQuickHomes(AllGardens all, float width)
    {
        const float Tall = 58, Disc = 36;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        if (all.Homes.Count == 0)
        {
            var none = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            var y = 0f;
            foreach (var line in none.Wrap(fonts.Note, "No garden seen yet. Stand in the yard of a home with a garden patch, or go inside one with a flowerpot.", width))
            {
                none.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, line);
                y += 18.9f;
            }

            ImGui.SetCursorScreenPos(none.At(0, y + 10));
            return;
        }

        using var low = new Widgets.Buttons(28);
        var first = true;
        foreach (var (home, page) in GardenList.Sorted(all.Homes, GardenOrder.Urgent))
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            var trip = Trip.For(home);
            var way = trip is null ? null : TendWayOf(home, DateTimeOffset.UtcNow);
            var words = way?.Words ?? "Travel";
            var end = trip is null ? width : width - (Widgets.TravelButtonWidth(TravelIcon, words) / scale) - 10;
            var (min, max) = (pen.At(0, 0), pen.At(end, Tall));
            var clicked = ImGui.InvisibleButton($"##quick-garden-{home.Id}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"garden-button.{HomeText.Name(home)}", ref clicked);
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.LightRow(min, max);
            }

            Widgets.Outline(min, max, 6 * scale);
            Widgets.Rule(min, width * scale);
            Widgets.Disc(home.District, pen.At(0, (Tall - Disc) / 2), Disc * scale);
            const float X = Disc + 11, Line = 20;
            var top = (Tall - (2 * Line)) / 2;
            var room = end - X - 4;
            var say = page.Call;
            pen.Write(fonts.Strong, X, top, Line, Theme.Text, pen.Fit(fonts.Strong, HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name), room));
            pen.Write(fonts.Note, X, top + Line, Line, Theme.Quiet(say.Tone), pen.Fit(fonts.Note, say.Ways, room));
            if (trip is not null)
            {
                ImGui.SetCursorScreenPos(pen.At(end + 10, (Tall - 28) / 2));
                DrawTravel(trip.Place, $"##quick-garden-travel-{home.Id}", first && say.Tone != Tone.Plain ? TravelLook.Filled : TravelLook.Plain, words: words, instead: way is null ? null : () => PressTend(home, way, TendQuestionQuick));
            }

            if (clicked)
            {
                LeaveQuickGarden(() => OpenGarden(home));
            }

            first = false;
            ImGui.SetCursorScreenPos(pen.At(0, Tall));
        }

        ImGui.Dummy(new Vector2(0, 8 * scale));
    }

    /// <summary>The window's last line: what else there is to do, here and at the other homes, and the way to all gardens.</summary>
    private void DrawQuickGardenFoot((Estate Home, GardenPage Page, bool Outside)? here, AllGardens all, Lettering pen, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        Widgets.Rule(pen.At(0, 0), width * scale);
        if (here is { Page: var page, Outside: var outside })
        {
            // The beds that aren't among those above: the flowerpots while the player is outside, else the patches.
            var others = page.Spots.Any(s => s.Pot) && page.Spots.Any(s => !s.Pot) ? page.Spots.Where(s => s.Pot == outside).ToList() : [];
            var part = outside ? "inside" : "in the yard";
            (int Count, string Words, Vector4 Ink)[] calls =
            [
                (others.Count(s => s.Reading.ToWater), $"to water {part}", Theme.Attention),
                (all.ToWater - page.Counts.ToWater, "more to water elsewhere", Theme.Attention),
                (others.Count(s => s.Reading.State == BedState.Ready), $"ready {part}", Theme.Good),
                (all.Ready - page.Counts.Ready, "more ready elsewhere", Theme.Good),
            ];
            if (calls.FirstOrDefault(c => c.Count > 0) is { Count: > 0 } call)
            {
                pen.Write(plugin.Fonts.Note, 0, 0, QuickFoot, call.Ink, $"{Figure(call.Count)} {call.Words}");
            }
        }

        var link = Places.Name(MainTab.Gardens);
        ImGui.SetCursorScreenPos(pen.At(width - (Widgets.LinkWidth(link) / scale), (QuickFoot - 21) / 2));
        var clicked = Widgets.LinkText(link);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden-button.all", ref clicked);
#endif
        if (clicked)
        {
            LeaveQuickGarden(() => OpenPage(MainTab.Gardens));
        }
    }
}
