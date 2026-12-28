using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Gardening's first page (Renomaly approved the mock-ups, 2026-12-25: "Ensure it fits EstateKeepers theme and look."):
/// every patch as it lies in the yard, the round through all gardens, and the week ahead. Homes with many beds are sections
/// that fold to one line.
/// </summary>
internal sealed partial class MainWindow
{
    // The least width of a window that has the round beside the gardens.
    private const float RoundBeside = 860;

    // A garden's name and when it was seen, over its beds.
    private const float GardenHead = 48;

    // How far a garden's name stands from its picture's left edge, and how far one in the last column reaches out beside the
    // round. The gardens' own scroll bar still fits between them.
    private const float NameInset = 54;
    private const float BesideGardens = 8;

    // More homes than this are sections.
    private const int GardensOpen = 6;

    // The sections the player opened or folded, by home.
    private readonly Dictionary<Guid, bool> gardenFolds = [];

    // How tall the gardens were a frame ago, so that the week stands right under them while there's room.
    private float gardensTall = float.MaxValue;

    private void DrawGardensToday(DateTimeOffset now)
    {
        var all = GardensNow();
        if (all.Homes.Count == 0)
        {
            DrawNoGarden();
            return;
        }

        if (!GoesOn("gardens"))
        {
            return;
        }

        DrawGardenActionsHere();
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight();
        var day = all.Week[Math.Clamp(gardenDay, 0, all.Week.Count - 1)];
        if (width < RoundBeside)
        {
            // Everything under each other, with the round in a bar of its own at the foot.
            var foot = GardenFootShown(all) ? TendFoot * scale : 0;
            DrawScroll("##gardens", bottom - foot, () =>
            {
                DrawGardenPatches(all, day, width);
                ImGui.Dummy(new Vector2(0, 14 * scale));
                DrawGardenWeek(all, width);
                ImGui.Dummy(new Vector2(0, 16 * scale));
                DrawGardenDay(all, day, width);
                ImGui.Dummy(new Vector2(0, 16 * scale));
            });
            if (foot > 0)
            {
                DrawRoundFoot(all, now);
            }
        }
        else
        {
            var side = width >= 1040 ? 340f : 300f;
            var gap = width >= 1040 ? 34f : 26f;
            var left = width - side - gap;
            var week = WeekTall(all, left) + 18;

            // The week stays in sight while the gardens over it scroll.
            var end = Math.Max(at.Y + (160 * scale), bottom - (week * scale));
            DrawScroll("##gardens", Math.Min(end, at.Y + gardensTall), () =>
            {
                var from = ImGui.GetCursorScreenPos().Y;
                DrawGardenPatches(all, day, left);
                ImGui.Dummy(new Vector2(0, 20 * scale));
                gardensTall = ImGui.GetCursorScreenPos().Y - from;
            }, (left + BesideGardens) * scale);
            ImGui.SetCursorScreenPos(new Vector2(at.X, Math.Min(end, at.Y + gardensTall)));
            DrawGardenWeek(all, left);

            ImGui.SetCursorScreenPos(at + new Vector2((left + gap) * scale, 0));
            DrawScroll("##gardens-side", bottom, () =>
            {
                DrawGardenDay(all, day, side);
                ImGui.Dummy(new Vector2(0, 14 * scale));
            }, side * scale);
        }

        DrawTendQuestion(TendQuestionHere);
        DrawAutomationNotice();
        DrawUndo();
    }

    private static float GardenTileTall => Theme.Display switch { DisplayOption.Immersive => SmallWindow ? 78 : 88, DisplayOption.Compact => 72, _ => 58 };

    private static float GardenPotTall => Theme.Display == DisplayOption.Minimal ? 38 : 46;

    /// <summary>The gardens: beside and under each other, or as sections when there are many beds.</summary>
    private void DrawGardenPatches(AllGardens all, GardenDate day, float width)
    {
        var beds = GardenTileTall;
        List<float> talls = [.. all.Homes.Select(h => GardenHead + BlockTall(all, h, beds))];
        var layout = AsSections(all.Homes) ? null : GardenLayout.Of([.. all.Homes.Select((h, i) => (AcrossOf(h.Page), talls[i]))], width, SmallWindow ? 22 : 30, SmallWindow ? 72 : 78, Math.Min(132, (width - (2 * GardenLayout.Gap)) / 3));
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        if (layout is null)
        {
            DrawGardenSections(all, day, width);
            return;
        }

        // A name can reach over its beds, as far as the next garden beside it. They all say in the same words when they were
        // seen, so when one has no room for them the others are brief too.
        float RoomAt(int i) => Enumerable.Range(0, layout.At.Count)
            .Where(o => layout.At[o] is var other && other.X > layout.At[i].X && other.Y < layout.At[i].Y + GardenHead && other.Y + talls[o] > layout.At[i].Y)
            .Select(o => layout.At[o].X - 6).DefaultIfEmpty(width + (SmallWindow ? 0 : BesideGardens)).Min() - layout.At[i].X;
        var brief = Enumerable.Range(0, all.Homes.Count).Any(i => pen.Width(plugin.Fonts.Note, all.Homes[i].Page.Updated.Words) > RoomAt(i) - NameInset);
        for (var i = 0; i < all.Homes.Count; i++)
        {
            var (x, y, wide) = layout.At[i];
            DrawGardenName(all.Homes[i], day, pen, x, y, RoomAt(i), brief);
            DrawGardenBlock(all, all.Homes[i], day, pen, x, y + GardenHead, wide, beds);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, layout.Height) * scale);
    }

    // A garden of flowerpots alone has two beside each other, as a round patch does.
    private static int AcrossOf(GardenPage page) => page.Garden.Planters.Any(p => p.Kind is PlanterKind.Deluxe or PlanterKind.Oblong) ? 3 : 2;

    private static (int[] Beds, int Across) BedsOf(PlanterKind kind) => kind switch
    {
        PlanterKind.Round => (RoundBeds, 2),
        PlanterKind.Oblong => (OblongBeds, 3),
        _ => (DeluxeBeds, 3),
    };

    private static float PatchTall(PlanterKind kind, float bed) => BedsOf(kind) is var (beds, across) ? (((beds.Length + across - 1) / across) * (bed + GardenLayout.Gap)) - GardenLayout.Gap : 0;

    private const float KeptTall = 82;

    // The room between a plan's outline and the beds in it, and how tall its words are under them.
    private const float PlanInset = 8;
    private const float PlanWords = 71;

    /// <summary>How a patch belongs to a plan.</summary>
    /// <param name="Use">The plan.</param>
    /// <param name="Beds">The beds that are its own.</param>
    /// <param name="Whole">Whether all of them are, so that one outline around the patch says it (Renomaly, 2026-12-26).</param>
    /// <param name="Says">Whether the plan's words stand inside that outline, because it has no other patch here.</param>
    private readonly record struct PlanPatch(CrossUse? Use, IReadOnlySet<int> Beds, bool Whole, bool Says);

    private static readonly HashSet<int> NoBeds = [];

    private static PlanPatch PlanOf(AllGardens all, Estate home, Planter patch)
    {
        if (all.Keeps(home, patch) is not { } use)
        {
            return new(null, NoBeds, false, false);
        }

        var beds = all.Plans.BedsOf(use, home.Id, patch.Place);
        var whole = beds.Count == patch.Beds.Count;
        return new(use, beds, whole, whole && home.Garden!.Planters.Count(p => all.Keeps(home, p) == use) == 1);
    }

    // The plans whose words stand under the patches, and not in the outline around one.
    private static IEnumerable<CrossUse> PlansUnder(AllGardens all, Estate home, IEnumerable<Planter> patches) =>
        patches.Select(p => PlanOf(all, home, p)).Where(p => !p.Says).Select(p => p.Use).OfType<CrossUse>().Distinct();

    // The line about patches in the storeroom.
    private const float StoredTall = 18.9f;

    // How tall a patch is with its plan's outline.
    private static float PatchTall(AllGardens all, Estate home, Planter patch, float bed) =>
        PatchTall(patch.Kind, bed) + (PlanOf(all, home, patch) is { Whole: true } plan ? (2 * PlanInset) + (plan.Says ? PlanWords : 0) : 0);

    // How tall a garden's beds are, with its flowerpots and what's reserved for a plan.
    private static float BlockTall(AllGardens all, HomeGarden garden, float bed)
    {
        var (home, page) = garden;
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).ToList();
        var pots = page.Garden.Planters.Count - patches.Count;
        var tall = patches.Sum(p => PatchTall(all, home, p, bed) + GardenLayout.Gap);
        tall += pots == 0 ? 0 : patches.Count == 0 ? ((pots + 1) / 2) * (bed + GardenLayout.Gap) : ((pots + 1) / 2) * (GardenPotTall + GardenLayout.Gap);
        tall += PlansUnder(all, home, patches).Count() * (KeptTall + GardenLayout.Gap);
        tall += page.Garden.Stored.Count == 0 ? 0 : StoredTall + GardenLayout.Gap;
        return tall - GardenLayout.Gap;
    }

    /// <summary>A home over its beds: its picture, its name and when its garden was last seen. A click opens its garden.</summary>
    private void DrawGardenName(HomeGarden garden, GardenDate day, Lettering pen, float x, float y, float width, bool brief)
    {
        var (home, page) = garden;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        DrawHomePicture(home, pen.At(x, y + 4), new Vector2(45, 29));
        var from = x + NameInset;
        var name = pen.Fit(fonts.Stat, HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name), width - NameInset - 14);
        var end = from + pen.Width(fonts.Stat, name);
        if (Lantern.Any)
        {
            Lantern.Spot(HomeKey(home.Id), pen.At(x, y), pen.At(end + 14, y + GardenHead - 7));
        }

        ImGui.SetCursorScreenPos(pen.At(x, y));
        var clicked = ImGui.InvisibleButton($"##gardens-{home.Id}", new Vector2(end + 14 - x, GardenHead - 7) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.{HomeText.Name(home)}", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        pen.Write(fonts.Stat, from, y - 2, 22.5f, Theme.Pale, name);
        pen.Icon(FontAwesomeIcon.ChevronRight, end + 9, y + 10.5f, 9, hovered ? Theme.Pale : Theme.Muted);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(from, y + 19.5f), pen.At(end, y + 20.5f), ImGui.GetColorU32(Theme.Pale));
        }

        Widgets.Outline(pen.At(x, y), pen.At(end + 14, y + GardenHead - 7), 6 * scale);
        pen.Write(fonts.Note, from, y + 20, 18.9f, Theme.Muted, pen.Fit(fonts.Note, AboutGarden(home, page, day, brief), width - NameInset));
        if (clicked)
        {
            OpenGarden(home);
        }
    }

    private static string[] AboutGarden(Estate home, GardenPage page, GardenDate day, bool brief = false) =>
        day.Day > 0 ? [day.Visits.First(v => v.Home == home).Any ? $"Forecast for {day.Name}" : "No tasks"]
        : (home.Shared ? "Shared" : home.Kind == EstateKind.FreeCompanyHouse ? "FC house" : null) is not { } whose ? [brief ? page.Updated.Short : page.Updated.Words, page.Updated.Short, page.Updated.When]
        : brief ? [$"{whose} · {page.Updated.Short}", page.Updated.Short, page.Updated.When]
        : [$"{whose} · {page.Updated.Words}", page.Updated.Words, page.Updated.Short, page.Updated.When];

    /// <summary>A garden's patches as they lie in the yard, its flowerpots and what's reserved for a plan. Returns where it ends.</summary>
    /// <param name="onlyPots">Whether only the flowerpots are drawn, or only the patches. Null draws both.</param>
    private float DrawGardenBlock(AllGardens all, HomeGarden garden, GardenDate day, Lettering pen, float x, float y, float width, float bed, bool? onlyPots = null)
    {
        var (home, page) = garden;
        var pots = page.Spots.Where(s => s.Pot && onlyPots != false).ToList();
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot && onlyPots != true).ToList();
        var visit = day.Day > 0 ? day.Visits.First(v => v.Home == home) : null;
        foreach (var patch in patches)
        {
            y = DrawGardenPatch(all, garden, patch, visit, pen, x, y, width, bed) + GardenLayout.Gap;
        }

        y = DrawGardenPots(garden, pots, visit, pen, x, y, width, patches.Count == 0 ? bed : null);
        foreach (var use in PlansUnder(all, home, patches))
        {
            DrawKeptFor(all, use, home, pen, x, y, width);
            y += KeptTall + GardenLayout.Gap;
        }

        // Nothing is to be done with them there, so they only have their line.
        if (page.Garden.Stored.Count > 0 && onlyPots != true)
        {
            pen.Write(plugin.Fonts.Note, x, y, StoredTall, Theme.Muted, pen.Fit(plugin.Fonts.Note, [StoreNote.Line(home), StoreNote.Brief(home)], width));
            y += StoredTall + GardenLayout.Gap;
        }

        return y - GardenLayout.Gap;
    }

    /// <summary>One patch as it lies in the yard, with what it needs in its middle. Returns where it ends.</summary>
    private float DrawGardenPatch(AllGardens all, HomeGarden garden, Planter patch, GardenVisit? visit, Lettering pen, float x, float y, float width, float bed)
    {
        const float Gap = GardenLayout.Gap;
        var fonts = plugin.Fonts;
        var (home, page) = garden;
        var plan = PlanOf(all, home, patch);
        var (beds, across) = BedsOf(patch.Kind);
        var foot = y + PatchTall(all, home, patch, bed);
        if (plan.Whole)
        {
            DrawPlanOutline(all, plan, home, patch, pen, x, y, width, foot);
            (x, y, width) = (x + PlanInset, y + PlanInset, width - (2 * PlanInset));
        }

        // A round patch among larger ones is as wide as they are.
        var wide = (width - ((across - 1) * Gap)) / across;
        for (var i = 0; i < beds.Length; i++)
        {
            var (left, top) = (x + (i % across * (wide + Gap)), y + (i / across * (bed + Gap)));
            if (beds[i] == 0)
            {
                var (first, then) = visit is null ? page.MiddleOf(patch) : MiddleOn(patch, visit);
                var middle = left + (wide / 2);
                var strong = first.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong;

                // Nothing is drawn around the middle, so its words may reach into the gaps. Where that's still too narrow, the
                // number stands over what it counts, such as "4" over "to water" (DalamudQA on PR 165).
                var room = wide + (1.5f * Gap);
                var (words, below) = (first.Words, then);
                if (pen.Width(strong, words) > room && words.IndexOf(' ', StringComparison.Ordinal) is > 0 and var space)
                {
                    (words, below) = (words[..space], words[(space + 1)..]);
                }

                var line = top + ((bed - (below.Length > 0 ? 37 : 18.9f)) / 2);
                words = pen.Fit(strong, words, room);
                pen.Write(strong, middle - (pen.Width(strong, words) / 2), line, 18.9f, Theme.Quiet(first.Tone), words);
                var under = pen.Fit(fonts.Note, [below, below.Split(", ")[0]], room);
                pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, under) / 2), line + 18.5f, 18.9f, below == then ? Theme.Muted : Theme.Quiet(first.Tone), under);
            }
            else if (page.Spots.FirstOrDefault(s => s.Planter == patch && s.Bed.Number == beds[i]) is { } spot)
            {
                DrawGardenTile(home, page, spot, visit?.Beds[spot.Bed], plan, pen, left, top, wide, bed);
            }
        }

        return foot;
    }

    /// <summary>One thin outline around a patch that belongs to a plan as a whole, with the plan's words under its beds.</summary>
    private void DrawPlanOutline(AllGardens all, PlanPatch plan, Estate home, Planter patch, Lettering pen, float x, float y, float width, float foot)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var (min, max, round) = (pen.At(x, y), pen.At(x + width, foot), (12 + PlanInset) * scale);
        if (plan is { Says: true, Use: { } use })
        {
            var top = pen.At(x, foot - PlanWords - (PlanInset / 2));
            if (PlanClicked(use, top, max, out var hovered))
            {
                GoTo(() => OpenPlan(use));
            }

            if (hovered)
            {
                draw.AddRectFilled(top, max, ImGui.GetColorU32(Theme.Surface), round, ImDrawFlags.RoundCornersBottom);
            }

            DrawPlanWords(all, use, home, patch, pen, x + PlanInset + 5, foot - PlanWords - 1, width - (2 * (PlanInset + 5)));
        }

        draw.AddRect(min, max, ImGui.GetColorU32(Theme.Pending with { W = 0.6f }), round, ImDrawFlags.None, 1.25f * scale);
    }

    // What a patch asks for on another day.
    private static (StatusText First, string Then) MiddleOn(Planter patch, GardenVisit visit)
    {
        int Count(TendJob job) => patch.Beds.Count(b => visit.Beds[b].Has(job));
        string[] says = [.. new[] { (Count(TendJob.Water), "to water"), (Count(TendJob.Harvest), "to harvest"), (Count(TendJob.Plant), "to plant") }.Where(p => p.Item1 > 0).Select(p => $"{p.Item1} {p.Item2}")];
        return says.Length == 0 ? (new("nothing to do", Tone.Plain), string.Empty) : (new(says[0], Tone.Plain), string.Join(", ", says.Skip(1)));
    }

    /// <summary>The flowerpots under the patches, or as beds of their own where there's no patch. Returns where the next thing starts.</summary>
    /// <param name="bed">How tall a bed is when they stand as such, or null for low ones with their names.</param>
    private float DrawGardenPots(HomeGarden garden, List<BedSpot> pots, GardenVisit? visit, Lettering pen, float x, float y, float width, float? bed, int across = 2)
    {
        const float Gap = GardenLayout.Gap;
        if (pots.Count == 0)
        {
            return y;
        }

        var (home, page) = garden;
        var tall = bed ?? GardenPotTall;
        var wide = (width - ((across - 1) * Gap)) / across;
        for (var i = 0; i < pots.Count; i++)
        {
            var (left, top) = (x + (i % across * (wide + Gap)), y + (i / across * (tall + Gap)));
            DrawGardenTile(home, page, pots[i], visit?.Beds[pots[i].Bed], default, pen, left, top, wide, tall, flat: bed is null);
        }

        return y + ((pots.Count + across - 1) / across * (tall + Gap));
    }

    /// <summary>What a tile says: its words, its sign, its colour, and whether the player has to act.</summary>
    private readonly record struct TileWords(string Words, FontAwesomeIcon? Sign, Tone Tone, Crop? Crop, bool Empty, bool Acts, bool Busy);

    private TileWords TileOf(Estate home, GardenPage page, BedSpot spot, BedDay? day)
    {
        if (day is not null)
        {
            return day.Has(TendJob.Harvest) ? new("Harvest", FontAwesomeIcon.Check, Tone.Plain, day.Crop, false, true, false)
                : day.Has(TendJob.Water) ? new("Water", FontAwesomeIcon.Tint, Tone.Plain, day.Crop, false, true, false)
                : day.Has(TendJob.Plant) ? new("Plant", FontAwesomeIcon.Seedling, Tone.Plain, day.Crop, false, true, false)
                : new(day.Empty ? "Empty" : "Grows", null, Tone.Plain, day.Crop, day.Empty, false, false);
        }

        if (TendingAt(home, page, page.Clock.Now)?.Page.RowOf(spot) is { Word.Length: > 0 } row)
        {
            var busy = row.Stand == TendStand.Now;
            return new(HeaderWords.Capital(row.Word), TendSign(row).Sign, busy ? Tone.Pick : row.Stand == TendStand.LeftAlone ? Tone.Attention : Tone.Good, row.Step.Crop ?? spot.Bed.Growing, false, false, busy);
        }

        var said = page.TileOf(spot);
        return new(said.Words, said.Tone == Tone.Plain ? null : SignOf(spot.Reading), said.Tone, spot.Bed.Growing, spot.Reading.State == BedState.Empty, said.Tone != Tone.Plain, false);
    }

    /// <summary>
    /// A bed: its crop, and when it needs the player. A crop about to die is filled in red, one to water has an orange edge,
    /// one that's ready a green one, and a bed that's reserved for a plan a light blue one, unless the whole patch is.
    /// </summary>
    /// <param name="plan">How its patch belongs to a plan.</param>
    /// <param name="day">What it asks for on another day, or null for now.</param>
    /// <param name="flat">Whether the words stand beside the picture, as on a flowerpot.</param>
    private void DrawGardenTile(Estate home, GardenPage page, BedSpot spot, BedDay? day, PlanPatch plan, Lettering pen, float x, float y, float width, float tall, bool flat = false)
    {
        var kept = plan is { Use: not null, Whole: false } && plan.Beds.Contains(spot.Bed.Number);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var (min, max, round) = (pen.At(x, y), pen.At(x + width, y + tall), 12 * scale);
        var tile = TileOf(home, page, spot, day);
        if (Lantern.Any && !quickDraws)
        {
            Lantern.Spot(BedKey(home, spot), min, max);
        }

        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##tile-{home.Id}-{spot.Pot}-{spot.Planter.Number}-{spot.Bed.Number}", max - min);
        var many = page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1 && !spot.Pot;
        var name = $"{page.NameOf(spot)}{(many ? $", patch {spot.Planter.Number}" : string.Empty)}";
#if TEST_COMMANDS
        Qa.TestHook.Press($"{(quickDraws ? "garden-button" : "gardens")}.{HomeText.Name(home)}, {name}", ref clicked, tile.Words);
#endif
        var hovered = ImGui.IsItemHovered();
        var dying = day is null && !tile.Busy && spot.Reading.State == BedState.Wilting && tile.Tone == Tone.Lost;
        if (tile.Empty)
        {
            if (hovered)
            {
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), round);
            }

            DashedRect(draw, min, max, round, ImGui.GetColorU32(kept ? Theme.Pending : Theme.Middle), scale);
        }
        else
        {
            draw.AddRectFilled(min, max, ImGui.GetColorU32(dying ? Theme.StopFill : hovered ? Theme.Surface2 : Theme.Surface), round);
            var edge = dying ? (Vector4?)null : tile.Tone != Tone.Plain ? Theme.Of(tile.Tone) : day is not null && tile.Acts ? Theme.Middle : kept ? Theme.Pending : null;
            if (edge is { } colour)
            {
                draw.AddRect(min, max, ImGui.GetColorU32(colour), round, ImDrawFlags.None, 1.5f * scale);
            }
        }

        Widgets.Outline(min, max, round);
        var ink = dying || (day is not null && tile.Acts) ? Theme.Text : Theme.Quiet(tile.Tone);
        var font = tile.Acts || tile.Busy ? fonts.NoteStrong : fonts.Note;
        var sign = tile.Sign;
        if (flat)
        {
            DrawFlatTile(page, spot, tile, day, pen, x, y, width, tall, ink);
        }
        else if (tile.Empty || (tile.Crop is null && spot.Reading.State == BedState.Unknown && day is null))
        {
            var words = kept && tile.Empty ? "Reserved" : tile.Words;
            var tone = kept && tile.Empty ? Theme.Pending : Theme.Muted;
            var middle = x + (width / 2);
            if (kept && tile.Empty)
            {
                pen.Icon(FontAwesomeIcon.Lock, middle, y + (tall / 2) - 10, 13, tone);
            }

            words = pen.Fit(fonts.Note, [words, "?"], width - 6);
            pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, words) / 2), y + (tall / 2) + (kept && tile.Empty ? 1 : -9.5f), 18.9f, tone, words);
        }
        else if (day is null && !tile.Busy && page.HarvestIn(spot) is { } harvest)
        {
            DrawGrowingTile(spot, tile, harvest, pen, x, y, width, tall, dying, ink);
        }
        else
        {
            var picture = MathF.Min(42, tall - 36);
            var top = y + ((tall - picture - 23) / 2);
            Widgets.PiecePicture(tile.Crop is { } crop ? plugin.Crops.Icon(crop) : 0, pen.At(x + ((width - picture) / 2), top), picture * scale);
            var wide = pen.Width(font, tile.Words);
            var room = width - 8;

            // The words matter more than the sign, and colour is never all there is while they stay.
            sign = wide + 15 <= room ? sign : null;
            var from = x + ((width - (sign is null ? 0 : 15) - Math.Min(wide, room)) / 2);
            if (sign is { } icon)
            {
                pen.Icon(icon, from + 5, top + picture + 4 + 10, 10.5f, ink);
                from += 15;
            }

            pen.Write(font, from, top + picture + 4, 18.9f, ink, pen.Fit(font, tile.Words, room));
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(AboutTile(page, spot, name, day, plan));
        }

        if (clicked)
        {
            GoTo(() => OpenGarden(home, [spot]));
        }
    }

    // A crop that grows: how long until its harvest, over a bar that fills up until then, and until when it needs water once
    // that's soon. On a low tile the words stand beside the picture.
    private void DrawGrowingTile(BedSpot spot, TileWords tile, string harvest, Lettering pen, float x, float y, float width, float tall, bool dying, Vector4 ink)
    {
        const float Line = 17, Sign = 14, Low = 66, Least = 24, Smallest = 16;
        var fonts = plugin.Fonts;
        var lines = tile.Tone == Tone.Plain ? 1 : 2;

        // Two lines leave a picture over them too little room on tiles that are a bit higher as well (DalamudQA on PR 161).
        var low = tall < Low;
        var beside = low || tall - 24 - (lines * Line) < Least;
        DrawGrown(spot, pen, x + 10, x + width - 10, y + tall - (low ? 5 : 11), dying);
        tall -= low ? 3 : 10;

        // On a narrow tile the picture beside the words is smaller, or left out, so that a time is never cut off (DalamudQA on PR 165).
        var edge = width < 80 ? 4 : 7;
        var needs = MathF.Max(pen.Width(fonts.NoteStrong, harvest.Split(' ')[0]), lines > 1 ? pen.Width(tile.Acts ? fonts.NoteStrong : fonts.Note, tile.Words.Split(' ')[0]) : 0);
        var picture = beside ? MathF.Min(26, width - (2 * edge) - 4 - needs) : MathF.Min(42, tall - 14 - (lines * Line));
        var bare = beside && picture < Smallest;
        var top = beside ? y + ((tall - (lines * Line)) / 2) : y + ((tall - picture - 3 - (lines * Line)) / 2) + picture + 3;
        if (!bare)
        {
            var at = beside ? pen.At(x + edge, y + ((tall - picture) / 2)) : pen.At(x + ((width - picture) / 2), top - picture - 3);
            Widgets.PiecePicture(tile.Crop is { } crop ? plugin.Crops.Icon(crop) : 0, at, picture * ImGuiHelpers.GlobalScale);
        }

        beside &= !bare;
        var (from, room) = beside ? (x + edge + picture + 4, width - picture - (2 * edge) - 3.9f) : (x + 4, width - 8);
        Put(harvest, null, fonts.NoteStrong, Theme.Text, top);
        if (lines > 1)
        {
            Put(tile.Words, tile.Sign, tile.Acts ? fonts.NoteStrong : fonts.Note, ink, top + Line);
        }

        void Put(string words, FontAwesomeIcon? sign, IFontHandle font, Vector4 tone, float line)
        {
            // The words matter more than the sign, and the first part of a time more than the rest.
            sign = Sign + pen.Width(font, words) <= room ? sign : null;
            var left = room - (sign is null ? 0 : Sign);
            words = pen.Fit(font, [words, words.Split(' ')[0]], left);
            var start = beside ? from : from + ((left - pen.Width(font, words)) / 2);
            if (sign is { } icon)
            {
                pen.Icon(icon, start + 5, line + (Line / 2) + 0.5f, 10, tone);
                start += Sign;
            }

            pen.Write(font, start, line, Line, tone, words);
        }
    }

    // How far a crop has grown: a bar that's full on the day of its harvest.
    private static void DrawGrown(BedSpot spot, Lettering pen, float left, float right, float y, bool dying)
    {
        const float Thick = 4;
        if (spot.Reading.Grown is not { } grown)
        {
            return;
        }

        var draw = ImGui.GetWindowDrawList();
        var round = Thick / 2 * ImGuiHelpers.GlobalScale;
        draw.AddRectFilled(pen.At(left, y), pen.At(right, y + Thick), ImGui.GetColorU32(dying ? new Vector4(0, 0, 0, 0.3f) : Theme.Surface3), round);
        draw.AddRectFilled(pen.At(left, y), pen.At(left + MathF.Max(Thick, (right - left) * grown), y + Thick), ImGui.GetColorU32(dying ? Theme.Text : Theme.Good), round);
    }

    // A flowerpot: its picture, and the crop over when it needs the player, or when it's ready.
    private void DrawFlatTile(GardenPage page, BedSpot spot, TileWords tile, BedDay? day, Lettering pen, float x, float y, float width, float tall, Vector4 ink)
    {
        var fonts = plugin.Fonts;
        if (tile.Empty || (tile.Crop is null && spot.Reading.State == BedState.Unknown))
        {
            var words = pen.Fit(fonts.Note, tile.Empty ? "Empty" : tile.Words, width - 12);
            pen.Write(fonts.Note, x + ((width - pen.Width(fonts.Note, words)) / 2), y, tall, Theme.Muted, words);
            return;
        }

        var picture = tall - 16;
        Widgets.PiecePicture(tile.Crop is { } crop ? plugin.Crops.Icon(crop) : 0, pen.At(x + 9, y + 8), picture * ImGuiHelpers.GlobalScale);
        var (from, end) = (x + 9 + picture + 9, x + width - 6);
        var name = tile.Crop is { } grows ? page.NameOf(grows) : "Unknown crop";
        var harvest = day is null && !tile.Busy ? page.HarvestIn(spot) : null;
        var top = y + ((tall - 34) / 2) - (harvest is null ? 0 : 5);
        pen.Write(fonts.NoteStrong, from, top, 17, Theme.Text, pen.Fit(fonts.NoteStrong, [name, name.Split(' ')[^1]], end - from));
        if (harvest is not null)
        {
            DrawGrown(spot, pen, x + tall + 2, x + width - 12, y + tall - 9, dying: false);
            var due = tile.Tone != Tone.Plain;
            if (!due || pen.Width(fonts.NoteStrong, harvest) + 24 + pen.Width(fonts.Note, tile.Words) <= end - from)
            {
                from = pen.Write(fonts.NoteStrong, from, top + 17, 17, Theme.Text, harvest) + 9;
            }

            if (!due)
            {
                return;
            }
        }

        if (tile.Sign is { } sign)
        {
            pen.Icon(sign, from + 5, top + 17 + 8.5f, 10, ink);
            from += 15;
        }

        pen.Write(tile.Acts ? fonts.NoteStrong : fonts.Note, from, top + 17, 17, ink, pen.Fit(fonts.Note, tile.Words, end - from));
    }

    private string AboutTile(GardenPage page, BedSpot spot, string name, BedDay? day, PlanPatch plan)
    {
        List<string> lines = [day is null && !spot.Bed.Taken ? $"{name}, {(spot.Reading.State == BedState.Empty ? "empty" : "not seen yet")}" : $"{(day?.Crop is { } then ? page.NameOf(then) : day is { Empty: true } ? "Empty" : page.CropOf(spot))}, {char.ToLowerInvariant(name[0])}{name[1..]}"];
        if (day is null && spot.Reading.State is not (BedState.Empty or BedState.Unknown))
        {
            var row = page.RowOf(spot);
            lines.AddRange(new[] { row.Water.Words, row.Ready.Tone == Tone.Plain && row.Ready.Words.Length > 0 ? $"Ready: {row.Ready.Words}" : row.Ready.Words }.Where(w => w.Length > 0));
        }

        if (plan.Use is { } use && plan.Beds.Contains(spot.Bed.Number))
        {
            lines.Add($"Reserved for plan: {CrossPage.TitleOf(use, plugin.Crops.Names)}");
        }

        return string.Join('\n', lines);
    }

    /// <summary>What beds are reserved for, under their patches. A click opens the plan.</summary>
    private void DrawKeptFor(AllGardens all, CrossUse use, Estate home, Lettering pen, float x, float y, float width)
    {
        const float Inset = 13;
        var scale = ImGuiHelpers.GlobalScale;
        var (min, max) = (pen.At(x, y), pen.At(x + width, y + KeptTall));
        var clicked = PlanClicked(use, min, max, out var hovered);
        var draw = ImGui.GetWindowDrawList();
        if (hovered)
        {
            draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale);
        }

        draw.AddRect(min, max, ImGui.GetColorU32(Theme.Pending), 12 * scale, ImDrawFlags.None, 1.5f * scale);
        DrawPlanWords(all, use, home, null, pen, x + Inset, y + 10, width - (2 * Inset));
        if (clicked)
        {
            GoTo(() => OpenPlan(use));
        }
    }

    // The part of the page that opens a plan. Returns whether it was clicked.
    private static bool PlanClicked(CrossUse use, Vector2 min, Vector2 max, out bool hovered)
    {
        ImGui.SetCursorScreenPos(min);
        ImGui.PushID($"kept-{min.X}-{min.Y}");
        var clicked = ImGui.InvisibleButton("##kept", max - min);
        ImGui.PopID();
#if TEST_COMMANDS
        Qa.TestHook.Press("gardens.kept", ref clicked, use.Paused);
#endif
        hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(min, max, 12 * ImGuiHelpers.GlobalScale);
        return clicked;
    }

    // "Reserved for plan", what the plan is for, and how far it is there.
    private void DrawPlanWords(AllGardens all, CrossUse use, Estate home, Planter? patch, Lettering pen, float x, float y, float room)
    {
        var fonts = plugin.Fonts;
        pen.Icon(FontAwesomeIcon.Lock, x + 5, y + 10, 11, Theme.Pending);
        pen.Write(fonts.NoteStrong, x + 17, y, 18.9f, Theme.Pending, pen.Fit(fonts.NoteStrong, ["Reserved for plan", "Reserved"], room - 17));
        pen.Write(fonts.Strong, x, y + 20, 21, Theme.Text, pen.Fit(fonts.Strong, CrossPage.TitleOf(use, plugin.Crops.Names), room));
        if (all.Plans.Plans.FirstOrDefault(p => p.Use == use).Progress is { } progress)
        {
            var stands = CrossPage.NowAt(use, progress, all.Homes[0].Page.Clock, home.Id, patch?.Place);
            var asks = NeedsOk(use);
            pen.Write(fonts.Note, x, y + 42, 18.9f, asks ? Theme.Attention : Theme.Muted, pen.Fit(fonts.Note, asks ? [stands, "Needs your OK"] : use.Away ? [stands, CrossPage.Theirs] : [stands], room));
        }
    }
}
