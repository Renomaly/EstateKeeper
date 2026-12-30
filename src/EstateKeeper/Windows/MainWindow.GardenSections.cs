using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The gardens as sections that fold to one line, for estates with many beds (Renomaly, 2026-12-26: "Account for larger
/// estates … Consider collapsible property sections with a compact summary when collapsed."). The garden that needs the
/// player first is open until they choose otherwise.
/// </summary>
internal sealed partial class MainWindow
{
    private static bool AsSections(IReadOnlyList<HomeGarden> homes) =>
        homes.Count > GardensOpen || Theme.Display == DisplayOption.Minimal || homes.Any(h => h.Page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1);

    private bool SectionOpen(AllGardens all, HomeGarden garden) =>
        gardenFolds.TryGetValue(garden.Home.Id, out var open) ? open : garden == all.Homes[0];

    private void DrawGardenSections(AllGardens all, GardenDate day, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var y = 0f;
        for (var i = 0; i < all.Homes.Count; i++)
        {
            var garden = all.Homes[i];
            var open = SectionOpen(all, garden);
            y = open ? DrawGardenSection(all, garden, day, pen, y, width, first: i == 0) : DrawGardenLineFolded(all, garden, day, pen, y, width);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    /// <summary>A garden folded to one line: its name, its beds as small squares, and what it needs next. Returns where it ends.</summary>
    private float DrawGardenLineFolded(AllGardens all, HomeGarden garden, GardenDate day, Lettering pen, float y, float width)
    {
        const float Square = 8, Between = 3.5f;
        var (home, page) = garden;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var tall = Theme.Display switch { DisplayOption.Immersive => 43f, DisplayOption.Compact => 38f, _ => 32f };
        var (min, max) = (pen.At(0, y), pen.At(width, y + tall));
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##section-{home.Id}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.fold.{HomeText.Name(home)}", ref clicked, false);
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(min, max);
        }

        Widgets.Outline(min, max, 6 * scale);
        Widgets.Rule(min, width * scale);
        new Lettering(draw, pen.At(2, y)).Arrow(false, pen.Foot(fonts.Strong, tall), hovered ? Theme.Pale : Theme.Middle);
        var x = DrawSectionPicture(home, pen, 22, y, tall);
        var said = day.Day > 0 ? day.Visits.First(v => v.Home == home) is { Any: true } visit ? new StatusText(visit.Jobs, Tone.Plain) : new StatusText("nothing to do", Tone.Plain) : page.Line.Text;
        var font = said.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong;
        var words = pen.Fit(font, day.Day > 0 ? [said.Words] : [said.Words, said.Brief], width * 0.45f);
        var end = pen.Right(font, width, y, tall, Theme.Quiet(said.Tone), words) - 14;

        var name = HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name);
        var beds = page.Spots.Count * (Square + Between);
        var (about, squares) = (x + ((width - x) * 0.27f), x + ((width - x) * 0.52f));
        var roomy = squares + beds <= end;
        squares = roomy ? squares : end - beds;
        var shows = squares - x >= 110;
        pen.Write(fonts.Strong, x, y, tall, Theme.Text, pen.Fit(fonts.Strong, name, (roomy ? about : shows ? squares : end) - 12 - x));
        if (roomy)
        {
            pen.Write(fonts.Note, about, y, tall, Theme.Muted, pen.Fit(fonts.Note, page.HoldsBriefly, squares - about - 10));
        }

        foreach (var spot in shows ? page.Spots : [])
        {
            var (from, to) = (pen.At(squares, y + ((tall - Square) / 2)), pen.At(squares + Square, y + ((tall + Square) / 2)));
            var kept = all.Keeps(home, spot.Planter) is not null;
            var note = page.TileOf(spot).Tone;
            if (spot.Reading.State is BedState.Empty or BedState.Unknown)
            {
                draw.AddRect(from, to, ImGui.GetColorU32(kept ? Theme.Pending : Theme.Middle), 2 * scale, ImDrawFlags.None, scale);
            }
            else
            {
                draw.AddRectFilled(from, to, ImGui.GetColorU32(note != Tone.Plain ? Theme.Of(note) : kept ? Theme.Pending : Theme.Middle), 2 * scale);
            }

            squares += Square + Between;
        }

        if (clicked)
        {
            gardenFolds[home.Id] = true;
        }

        return y + tall;
    }

    // A home's picture on a line, or its district's sign where the player wants no pictures. Returns where the words start.
    private float DrawSectionPicture(Estate home, Lettering pen, float x, float y, float tall)
    {
        if (Theme.Display == DisplayOption.Minimal)
        {
            Widgets.Disc(home.District, pen.At(x, y + ((tall - 24) / 2)), 24 * ImGuiHelpers.GlobalScale);
            return x + 34;
        }

        DrawHomePicture(home, pen.At(x, y + ((tall - 25) / 2)), new Vector2(39, 25));
        return x + 50;
    }

    /// <summary>A garden that's open: its name, its patches and its flowerpots. Returns where it ends.</summary>
    private float DrawGardenSection(AllGardens all, HomeGarden garden, GardenDate day, Lettering pen, float y, float width, bool first)
    {
        const float Head = 44, Label = 24;
        var (home, page) = garden;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var plain = Theme.Display == DisplayOption.Minimal;
        if (!first)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            y += 7;
        }

        // The arrow and the picture fold it, and the name opens the garden.
        ImGui.SetCursorScreenPos(pen.At(0, y));
        var fold = ImGui.InvisibleButton($"##section-{home.Id}", new Vector2(22 + (plain ? 24 : 39), Head) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.fold.{HomeText.Name(home)}", ref fold, true);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        new Lettering(ImGui.GetWindowDrawList(), pen.At(2, y)).Arrow(true, pen.Foot(fonts.Strong, Head), ImGui.IsItemHovered() ? Theme.Pale : Theme.Middle);
        var x = DrawSectionPicture(home, pen, 22, y, Head);
        var end = width;
        if (day.Day == 0 && all.Homes.Count > 1 && TendWayOf(home, page.Clock.Now) is { } way)
        {
            using var low = new Widgets.Buttons(28);
            const string Only = "Tend only this";
            var wide = Widgets.IconTextButtonWidth(FontAwesomeIcon.Seedling, Only) / scale;
            if (width - wide - x >= 160)
            {
                end -= wide;
                ImGui.SetCursorScreenPos(pen.At(end, y + ((Head - 28) / 2)));
                var only = Widgets.IconTextButton(FontAwesomeIcon.Seedling, $"{Only}##only-{home.Id}");
#if TEST_COMMANDS
                Qa.TestHook.Press($"gardens.only.{HomeText.Name(home)}", ref only);
#endif
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip($"{TendPlan.Promise(way.Steps)}{(way.Trip is null ? string.Empty : " once you're there")}. The other gardens are left out.");
                }

                if (only)
                {
                    PressTend(home, way, TendQuestionHere);
                }

                end -= 14;
            }
        }

        var name = pen.Fit(fonts.Stat, HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name), end - x - 14);
        var after = x + pen.Width(fonts.Stat, name);
        if (Lantern.Any)
        {
            Lantern.Spot(HomeKey(home.Id), pen.At(x - 4, y + 4), pen.At(after + 16, y + Head - 4));
        }

        ImGui.SetCursorScreenPos(pen.At(x, y));
        var clicked = ImGui.InvisibleButton($"##gardens-{home.Id}", new Vector2(after + 16 - x, Head) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.{HomeText.Name(home)}", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        pen.Write(fonts.Stat, x, y + 1, 22.5f, Theme.Pale, name);
        pen.Icon(FontAwesomeIcon.ChevronRight, after + 9, y + 13.5f, 9, hovered ? Theme.Pale : Theme.Muted);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(x, y + 22.5f), pen.At(after, y + 23.5f), ImGui.GetColorU32(Theme.Pale));
        }

        pen.Write(fonts.Note, x, y + 23, 18.9f, Theme.Muted, pen.Fit(fonts.Note, AboutGarden(home, page, day), end - x));
        if (clicked)
        {
            OpenGarden(home);
        }

        if (fold)
        {
            gardenFolds[home.Id] = false;
        }

        y += Head + 6;
        var visit = day.Day > 0 ? day.Visits.First(v => v.Home == home) : null;
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).ToList();
        var pots = page.Spots.Where(s => s.Pot).ToList();
        var bed = Theme.Display switch { DisplayOption.Immersive => patches.Count > 1 ? 66f : 78f, DisplayOption.Compact => 62f, _ => 52f };
        if (patches.Count > 0)
        {
            var label = patches.Count > 1 ? Label : 0;
            var layout = GardenLayout.Of([.. patches.Select(p => (p.Kind == PlanterKind.Round ? 2 : 3, label + PatchTall(all, home, p, bed)))], width, SmallWindow ? 20 : 26, 60, Math.Min(108, (width - (2 * GardenLayout.Gap)) / 3));
            for (var i = 0; i < patches.Count; i++)
            {
                var (left, top, wide) = layout.At[i];
                if (label > 0)
                {
                    var (needs, then) = visit is null ? page.MiddleOf(patches[i]) : MiddleOn(patches[i], visit);
                    var next = left + pen.Width(fonts.NoteStrong, $"Patch {patches[i].Number}") + 9;
                    pen.Write(fonts.NoteStrong, left, y + top - 2, 18.9f, Theme.Text, $"Patch {patches[i].Number}");
                    pen.Write(fonts.Note, next, y + top - 2, 18.9f, Theme.Quiet(needs.Tone), pen.Fit(fonts.Note, [then.Length > 0 ? $"{needs.Words}, {then}" : needs.Words, needs.Words], left + wide - next));
                }

                DrawGardenPatch(all, garden, patches[i], visit, pen, left, y + top + label, wide, bed);
            }

            y += layout.Height + GardenLayout.Gap;
        }

        if (pots.Count > 0)
        {
            var most = width >= 640 ? 4 : 2;
            y = DrawGardenPots(garden, pots, visit, pen, 0, y, patches.Count > 0 || pots.Count > 2 ? width : Math.Min(width, 360), null, Math.Min(most, Math.Max(2, pots.Count)));
        }

        foreach (var use in PlansUnder(all, home, patches))
        {
            DrawKeptFor(all, use, home, pen, 0, y, Math.Min(width, 380));
            y += KeptTall + GardenLayout.Gap;
        }

        if (page.Garden.Stored.Count > 0)
        {
            pen.Write(fonts.Note, 0, y, StoredTall, Theme.Muted, pen.Fit(fonts.Note, [StoreNote.Line(home), StoreNote.Brief(home)], width));
            y += StoredTall + GardenLayout.Gap;
        }

        return y + 8;
    }

    /// <summary>Folds all gardens, or opens them all when they're folded.</summary>
    private void FoldGardens(AllGardens all)
    {
        var any = all.Homes.Any(h => SectionOpen(all, h));
        foreach (var garden in all.Homes)
        {
            gardenFolds[garden.Home.Id] = !any;
        }
    }
}
