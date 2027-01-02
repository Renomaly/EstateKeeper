using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;
using static EstateKeeper.Core.Dashboard.HeaderWords;

namespace EstateKeeper.Windows;

/// <summary>
/// One garden (Renomaly approved the mock-ups, 2026-12-25: "Players shouldn't have to start an entire round to manage one
/// garden."): its beds as they lie, what they get and which rules they have, and the button that tends this garden alone.
/// </summary>
internal sealed partial class MainWindow
{
    // The least width with something beside the beds, and the least with two columns beside them.
    private const float CareBeside = 700, SideBeside = 1000;

    private void DrawOneGarden(DateTimeOffset now)
    {
        if (GardenHome is not { } home || GardenOf(home, now) is not { } page || !GoesOn("garden"))
        {
            return;
        }

        const float Gap = 34;
        var all = GardensNow();
        var garden = new HomeGarden(home, page);
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight();
        var many = page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1;
        var open = OpenBed(home, page);
        if (width < CareBeside)
        {
            // Everything under each other, with the garden's button in a bar at the foot.
            var foot = OneGardenFootShown(garden, now) ? TendFoot * scale : 0;
            DrawScroll("##garden", bottom - foot, () =>
            {
                DrawOwnBeds(all, garden, width);
                Space(16);
                if (DrawRoundNews(all, width, home))
                {
                    Space(18);
                }

                DrawThisGarden(home, page, width);
                Space(18);
                DrawGardenCare(all, garden, width, now);
                DrawLately(home, page, width);
                Space(16);
            });
            if (foot > 0)
            {
                DrawOneGardenFoot(garden, now);
            }
        }
        else if (width < SideBeside || many)
        {
            var side = width < 900 ? 280f : 320f;
            var left = width - side - Gap;
            Column("##garden", 0, left, () =>
            {
                DrawOwnBeds(all, garden, left);
                Space(20);
                DrawGardenCare(all, garden, left, now);
            });
            Column("##garden-side", left + Gap, side, () =>
            {
                if (open is not null)
                {
                    DrawBedAbout(home, page, open, side);
                    return;
                }

                DrawOneGardenSide(all, garden, side, now);
            });
        }
        else
        {
            const float Side = 320;
            var left = Math.Clamp(MathF.Round(width * 0.32f), 330, 380);
            var middle = width - left - Side - (2 * Gap);
            Column("##garden", 0, left, () => DrawOwnBeds(all, garden, left));
            Column("##garden-care", left + Gap, middle, () =>
            {
                if (open is not null)
                {
                    DrawBedAbout(home, page, open, middle);
                    return;
                }

                DrawGardenCare(all, garden, middle, now);
            });
            Column("##garden-side", width - Side, Side, () => DrawOneGardenSide(all, garden, Side, now));
        }

        ImGui.SetCursorScreenPos(at);
        DrawTendQuestion(TendQuestionHere);
        DrawPlantFree(home, page, now);
        DrawCrossQuestion(all, garden, now);
        DrawBedRules(home, page);
        DrawBedPopups(home, page, now);
        DrawStoreQuestions(home, page);
        DrawUndo();

        void Column(string id, float x, float wide, Action draw)
        {
            ImGui.SetCursorScreenPos(at + new Vector2(x * scale, 0));
            DrawScroll(id, bottom, () =>
            {
                draw();
                Space(16);
            }, wide * scale);
        }
    }

    private static void Space(float tall) => ImGui.Dummy(new Vector2(0, tall * ImGuiHelpers.GlobalScale));

    /// <summary>The garden's beds as they lie, larger than among all gardens, and what a click on one does.</summary>
    private void DrawOwnBeds(AllGardens all, HomeGarden garden, float width)
    {
        const float Least = 230, Between = 26, Name = 30;
        var (home, page) = garden;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var bed = GardenTileTall + (Theme.Display == DisplayOption.Immersive && !SmallWindow ? 6 : 0);
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).ToList();
        var pots = page.Spots.Where(s => s.Pot).ToList();
        var y = 0f;
        if (patches.Count > 0)
        {
            var across = Math.Clamp((int)((width + Between) / (Least + Between)), 1, Math.Min(3, patches.Count));
            var wide = (width - ((across - 1) * Between)) / across;
            var names = patches.Count > 1 ? Name : 0;
            foreach (var row in patches.Chunk(across))
            {
                for (var i = 0; i < row.Length; i++)
                {
                    var x = i * (wide + Between);
                    if (names > 0)
                    {
                        pen.Write(fonts.Stat, x, y - 2, 22.5f, Theme.Pale, $"Patch {row[i].Number}");
                    }

                    DrawGardenPatch(all, garden, row[i], null, pen, x, y + names, wide, bed);
                }

                y += names + row.Max(p => PatchTall(all, home, p, bed)) + (patches.Count > 1 ? 16 : GardenLayout.Gap);
            }

            y -= patches.Count > 1 && pots.Count == 0 ? 6 : 0;
        }

        if (pots.Count > 0)
        {
            var shown = patches.Count == 0 ? Math.Clamp((int)(width / 110), 2, Math.Max(2, Math.Min(4, pots.Count))) : Math.Clamp((int)((width + GardenLayout.Gap) / 175), 2, 4);
            y = DrawGardenPots(garden, pots, null, pen, 0, y, width, patches.Count == 0 ? bed : null, shown);
        }

        if (page.Spots.Count == 0)
        {
            // All it has waits in the storeroom.
            DrawStoredPatches(home, page, width);
            return;
        }

        var beds = WateringOf(page);
        var words = $"{page.Updated.Words}. Click {(patches.Count == 0 ? "a flowerpot" : "a bed")} to {(plugin.Gardener.On ? "water, harvest or plant only that one" : "see more about it")}.";
        y += 5;
        foreach (var line in pen.Wrap(fonts.Note, words, width))
        {
            pen.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        const float Link = 24;
        y += 6;
        var checking = page.Garden.Checking;
        if (beds.Count > 0)
        {
            if (Below(beds.Count == 1 ? "Mark it as watered" : "Mark all as watered", "For when you watered them yourself. EstateKeeper then counts from now.", "garden.watered-all"))
            {
                MarkWatered(home, page, beds);
            }
        }

        if (checking)
        {
            // What the game shows replaces what was known, bed by bed.
            var (left, every) = (page.Spots.Count(s => page.Garden.Checks(s.Bed)), page.Spots.Count);
            var how = plugin.Gardener.On ? "The next round looks at each crop first, or you click them in the game." : "Click each crop in the game once.";
            y += 4;
            foreach (var line in pen.Wrap(fonts.Note, $"{how} {left} of {every} to go. Until then nothing is bought or planted here.", width))
            {
                pen.Write(fonts.Note, 0, y, 18.9f, Theme.Pending, line);
                y += 18.9f;
            }

            y += 4;
        }

        if (page.Spots.Count > 0 && Below(checking ? "Stop checking" : "Check this garden again", checking ? "What was known about the other beds stays." : "For when something isn't right here. What the game shows then replaces what was known.", checking ? "garden.check-stop" : "garden.check"))
        {
            plugin.Gardener.Check(page.Garden, !checking);
            Corrected();
        }

        if (patches.Count > 0 && Below("Store a patch", "In the outdoor storeroom its crops don't grow and need no water.", "garden.store"))
        {
            AskStore(home, patches[0]);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
        DrawSwap(home, page, width);
        if (page.Garden.Stored.Count > 0)
        {
            Space(8);
            DrawStoredPatches(home, page, width);
        }

        bool Below(string link, string tip, string mark)
        {
            using var off = ImRaii.Disabled(plugin.Gardener.Working);
            ImGui.SetCursorScreenPos(pen.At(0, y));
            var clicked = Widgets.LinkText(link, tip);
#if TEST_COMMANDS
            Qa.TestHook.Press(mark, ref clicked);
#endif
            y += Link;
            return clicked;
        }
    }

    /// <summary>What there is to do here, the garden's own choices, and what it gave lately.</summary>
    private void DrawOneGardenSide(AllGardens all, HomeGarden garden, float width, DateTimeOffset now)
    {
        var (home, page) = garden;
        if (!DrawRoundNews(all, width, home))
        {
            DrawTendThis(garden, width, now);
        }

        Space(18);
        DrawThisGarden(home, page, width);
        DrawLately(home, page, width);
    }

    /// <summary>The card with the page's main button: it tends this garden, and leaves the others out.</summary>
    private void DrawTendThis(HomeGarden garden, float width, DateTimeOffset now)
    {
        const float Pad = 17, Tall = 36;
        var (home, page) = garden;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var room = width - (2 * Pad);
        var way = TendWayOf(home, now);
        var here = GardenStanding() is { } at && at.Home.Id == home.Id;
        var trip = here ? null : Trip.For(home);
        var busy = page.Counts.ToWater + page.Counts.Ready > 0 || TasksAt(home, now).Count > 0;
        var (jobs, note) = TendThisWords(home, page, way, now);
        var says = pen.Wrap(fonts.Body, jobs, room);
        var notes = note.Length == 0 ? [] : pen.Wrap(fonts.Note, note, room);
        var buttons = (way is null ? 0 : 1) + (trip is null ? 0 : 1);
        var tall = Pad + 26.4f + 3 + (says.Count * 21) + (buttons * (Tall + 8)) + (buttons > 0 ? 4 : 0) + (notes.Count == 0 ? 0 : 5 + (notes.Count * 18.9f)) + Pad;
        CardGround(pen, width, tall);
        var end = width - Pad;
        if (busy)
        {
            var why = GardenRound.Why(page);
            end = pen.Right(why.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong, end, Pad + 5, 18.9f, Theme.Quiet(why.Tone), why.Words) - 10;
        }

        pen.Write(fonts.Heading, Pad, Pad, 26.4f, Theme.Pale, pen.Fit(fonts.Heading, Capital(page.Clock.Today), end - Pad));
        var y = Pad + 26.4f + 3;
        foreach (var line in says)
        {
            pen.Write(fonts.Body, Pad, y, 21, busy || way is not null ? Theme.Text : Theme.Muted, line);
            y += 21;
        }

        y += buttons > 0 ? 12 : 0;
        using (Theme.OnPanel())
        using (new Widgets.Buttons(Tall))
        {
            var size = new Vector2(room * scale, 0);
            if (way is not null)
            {
                ImGui.SetCursorScreenPos(pen.At(Pad, y));
                DrawTendThisButton(home, way, "Tend this garden", "##tend-this", size);
                y += Tall + 8;
            }

            if (trip is not null)
            {
                ImGui.SetCursorScreenPos(pen.At(Pad, y));
                DrawTravel(trip.Place, "##travel-this", way is null && busy ? TravelLook.Filled : TravelLook.Plain, words: way is null ? "Travel there" : "Only travel there", size: size);
                y += Tall + 8;
            }
        }

        y += notes.Count > 0 ? buttons > 0 ? 1 : 5 : 0;
        foreach (var line in notes)
        {
            pen.Write(fonts.Note, Pad, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    // The page's main button. From elsewhere it travels first, so it waits for whatever keeps the player from travelling.
    private void DrawTendThisButton(Estate home, TendWay way, string words, string id, Vector2 size = default)
    {
        var tip = $"{TendPlan.Promise(way.Steps)}{(way.Trip is null ? ". Move your character to take over." : " once you're there")}";
        if (way.Trip is { } trip)
        {
            DrawTravel(trip.Place, id, TravelLook.Filled, tip, words: words, instead: Go, size: size, icon: FontAwesomeIcon.Seedling);
            return;
        }

        var tends = Widgets.PrimaryButton(words + id, size, FontAwesomeIcon.Seedling);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.tend", ref tends);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(tip);
        }

        if (tends)
        {
            Go();
        }

        void Go()
        {
            closedReport = plugin.Gardener.Last?.Run;
            PressTend(home, way, TendQuestionHere);
        }
    }

    // What there is to do here, and what the button does about it.
    private (string Jobs, string Note) TendThisWords(Estate home, GardenPage page, TendWay? way, DateTimeOffset now)
    {
        if (way is not null)
        {
            return (GardenRound.Say(page, way.Steps), way.Trip is null ? "Your other gardens are left out." : "Travels there first. Your other gardens are left out.");
        }

        if (OtherSideAt(home, now) is { Count: > 0 } there)
        {
            return (GardenRound.Say(page, there), GardenRound.OtherSide(there));
        }

        var on = plugin.Gardener.On;
        var tasks = TasksAt(home, now);
        var (water, ready) = (page.Counts.ToWater, page.Counts.Ready);
        if (tasks.Count == 0 && water + ready > 0 && home.Garden!.Planters.Exists(p => GardensNow().Plans.Away(home.Id, p) is not null))
        {
            return ("Nothing to do for this character", "Another character's plan grows here. EstateKeeper leaves it alone.");
        }

        return tasks.Count > 0 && GardenRound.Say(page, tasks) is { Length: > 0 } mine
            ? (mine, !on ? "Each task is ticked off when you've done it." : page.Garden.Rule == TendRule.LeaveAlone ? "EstateKeeper leaves this garden to you." : "Automatic gardening leaves this to you.")
            : water + ready > 0 ? (GardenRound.Promise(water, ready, 0), string.Empty)
            : WaitsForSupplies(home, now) ? ("Planting waits for its seeds and soil", "The plan has a shopping list for them.")
            : page.Learning ? (page.Unclicked.Any() ? "Not looked at yet" : "Not seen yet", string.Empty)
            : ($"Nothing to do. {page.Line.Text.Words}{(page.Line.Text.Words.EndsWith('.') ? string.Empty : ".")}", string.Empty);
    }

    // Whether a plan would plant here now, if its seeds and soils were there.
    private bool WaitsForSupplies(Estate home, DateTimeOffset now) =>
        home.Garden!.Planters.Select(p => GardensNow().Keeps(home, p)).OfType<CrossUse>().Distinct()
            .Any(u => PlanViewOf(u, PlansNow(now), now).Tasks.Any(t => t is { Done: false, Guide: not null, When.Tone: Tone.Attention } && t.Homes[0] == home));

    // Whether a small window has the bar with this garden's button at its foot.
    private bool OneGardenFootShown(HomeGarden garden, DateTimeOffset now) =>
        TendingAt(garden.Home, garden.Page, now) is not null || TendWayOf(garden.Home, now) is not null
        || ((garden.Page.Counts.ToWater + garden.Page.Counts.Ready > 0 || TasksAt(garden.Home, now).Count > 0) && Trip.For(garden.Home) is not null && !(GardenStanding() is { } at && at.Home.Id == garden.Home.Id));

    /// <summary>The bar at a small window's foot: what there is to do here, and the buttons for it.</summary>
    private void DrawOneGardenFoot(HomeGarden garden, DateTimeOffset now)
    {
        const float Side = 18, Top = (TendFoot - 28) / 2;
        var (home, page) = garden;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var width = ImGui.GetWindowWidth() / scale;
        var pen = DrawFootGround(width);
        using var low = new Widgets.Buttons(28);
        var end = width - Side;
        if (TendingAt(home, page, now) is { } work)
        {
            end = DrawTendControls(work.Run, pen, end, Top, "foot");
            pen.Write(fonts.Note, Side, 0, TendFoot, Theme.Text, pen.Fit(fonts.Note, work.Page.Short, end - Side - 12));
            return;
        }

        var way = TendWayOf(home, now);
        if (way is not null)
        {
            var words = width < 500 ? "Tend" : "Tend this garden";
            end -= Widgets.IconTextButtonWidth(FontAwesomeIcon.Seedling, words) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, Top));
            DrawTendThisButton(home, way, words, "##tend-foot");
            end -= 10;
        }

        if (!(GardenStanding() is { } at && at.Home.Id == home.Id) && Trip.For(home) is { } trip)
        {
            end -= Widgets.TravelButtonWidth(TravelIcon) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, Top));
            DrawTravel(trip.Place, "##travel-foot", way is null ? TravelLook.Filled : TravelLook.Plain);
            end -= 10;
        }

        var why = GardenRound.Why(page);
        var needs = page.Counts.ToWater + page.Counts.Ready > 0;
        pen.Write(fonts.NoteStrong, Side, needs ? 7 : 16.5f, 19, Theme.Text, pen.Fit(fonts.NoteStrong, TendThisWords(home, page, way, now).Jobs, end - Side));
        if (needs)
        {
            pen.Write(fonts.Note, Side, 26, 18.9f, Theme.Quiet(why.Tone), pen.Fit(fonts.Note, why.Words, end - Side));
        }
    }
}
