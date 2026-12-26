using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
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
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, "No garden seen yet. Stand in the yard of a home with a garden patch, or go inside one with a flowerpot, and it shows up here.");
            DrawFootView();
            return;
        }

        if (!GoesOn("gardens"))
        {
            return;
        }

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
            }, left * scale);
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
        DrawUndo();
    }

    private static float GardenTileTall => Theme.Display switch { DisplayOption.Immersive => SmallWindow ? 78 : 88, DisplayOption.Compact => 72, _ => 58 };

    private static float GardenPotTall => Theme.Display == DisplayOption.Minimal ? 38 : 46;

    /// <summary>The gardens: beside and under each other, or as sections when there are many beds.</summary>
    private void DrawGardenPatches(AllGardens all, GardenDate day, float width)
    {
        var beds = GardenTileTall;
        var layout = AsSections(all.Homes) ? null : GardenLayout.Of([.. all.Homes.Select(h => (AcrossOf(h.Page), GardenHead + BlockTall(all, h, beds)))], width, SmallWindow ? 22 : 30, SmallWindow ? 72 : 78, Math.Min(132, (width - (2 * GardenLayout.Gap)) / 3));
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        if (layout is null)
        {
            DrawGardenSections(all, day, width);
            return;
        }

        for (var i = 0; i < all.Homes.Count; i++)
        {
            var (x, y, wide) = layout.At[i];
            DrawGardenName(all.Homes[i], day, pen, x, y, wide + (SmallWindow ? 0 : 24));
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

    // How tall a garden's beds are, with its flowerpots and what's kept for a plan.
    private static float BlockTall(AllGardens all, HomeGarden garden, float bed)
    {
        var (home, page) = garden;
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).ToList();
        var pots = page.Garden.Planters.Count - patches.Count;
        var tall = patches.Sum(p => PatchTall(p.Kind, bed) + GardenLayout.Gap);
        tall += pots == 0 ? 0 : patches.Count == 0 ? ((pots + 1) / 2) * (bed + GardenLayout.Gap) : ((pots + 1) / 2) * (GardenPotTall + GardenLayout.Gap);
        tall += patches.Select(p => all.Keeps(home, p)).OfType<CrossUse>().Distinct().Count() * (KeptTall + GardenLayout.Gap);
        return tall - GardenLayout.Gap;
    }

    /// <summary>A home over its beds: its picture, its name and when its garden was last seen. A click opens its garden.</summary>
    private void DrawGardenName(HomeGarden garden, GardenDate day, Lettering pen, float x, float y, float width)
    {
        var (home, page) = garden;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        DrawHomePicture(home, pen.At(x, y + 4), new Vector2(45, 29));
        var from = x + 54;
        var name = pen.Fit(fonts.Stat, HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name), width - 54 - 14);
        var end = from + pen.Width(fonts.Stat, name);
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
        pen.Write(fonts.Note, from, y + 20, 18.9f, Theme.Muted, pen.Fit(fonts.Note, AboutGarden(home, page, day), width - 54));
        if (clicked)
        {
            OpenGarden(home);
        }
    }

    private static string[] AboutGarden(Estate home, GardenPage page, GardenDate day) =>
        day.Day > 0 ? [day.Visits.First(v => v.Home == home).Any ? $"expected {day.Name}" : "nothing to do"]
        : home.Shared ? [$"shared, {page.Seen}", page.Seen]
        : home.Kind == EstateKind.FreeCompanyHouse ? [$"FC house, {page.Seen}", page.Seen]
        : [page.Seen];

    /// <summary>A garden's patches as they lie in the yard, its flowerpots and what's kept for a plan. Returns where it ends.</summary>
    private float DrawGardenBlock(AllGardens all, HomeGarden garden, GardenDate day, Lettering pen, float x, float y, float width, float bed)
    {
        var (home, page) = garden;
        var pots = page.Spots.Where(s => s.Pot).ToList();
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).ToList();
        var visit = day.Day > 0 ? day.Visits.First(v => v.Home == home) : null;
        foreach (var patch in patches)
        {
            y = DrawGardenPatch(all, garden, patch, visit, pen, x, y, width, bed) + GardenLayout.Gap;
        }

        y = DrawGardenPots(garden, pots, visit, pen, x, y, width, patches.Count == 0 ? bed : null);
        foreach (var use in patches.Select(p => all.Keeps(home, p)).OfType<CrossUse>().Distinct())
        {
            DrawKeptFor(all, use, pen, x, y, width);
            y += KeptTall + GardenLayout.Gap;
        }

        return y - GardenLayout.Gap;
    }

    /// <summary>One patch as it lies in the yard, with what it needs in its middle. Returns where it ends.</summary>
    private float DrawGardenPatch(AllGardens all, HomeGarden garden, Planter patch, GardenVisit? visit, Lettering pen, float x, float y, float width, float bed)
    {
        const float Gap = GardenLayout.Gap;
        var fonts = plugin.Fonts;
        var (home, page) = garden;
        var kept = all.Keeps(home, patch) is not null;
        var (beds, across) = BedsOf(patch.Kind);

        // A round patch among larger ones is as wide as they are.
        var wide = (width - ((across - 1) * Gap)) / across;
        for (var i = 0; i < beds.Length; i++)
        {
            var (left, top) = (x + (i % across * (wide + Gap)), y + (i / across * (bed + Gap)));
            if (beds[i] == 0)
            {
                var (first, then) = visit is null ? page.MiddleOf(patch) : MiddleOn(patch, visit);
                var middle = left + (wide / 2);
                var line = top + ((bed - (then.Length > 0 ? 37 : 18.9f)) / 2);
                var strong = first.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong;
                var words = pen.Fit(strong, first.Words, wide);
                pen.Write(strong, middle - (pen.Width(strong, words) / 2), line, 18.9f, Theme.Quiet(first.Tone), words);
                var under = pen.Fit(fonts.Note, [then, then.Split(", ")[0]], wide);
                pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, under) / 2), line + 18.5f, 18.9f, Theme.Muted, under);
            }
            else if (page.Spots.FirstOrDefault(s => s.Planter == patch && s.Bed.Number == beds[i]) is { } spot)
            {
                DrawGardenTile(home, page, spot, visit?.Beds[spot.Bed], kept, pen, left, top, wide, bed);
            }
        }

        return y + PatchTall(patch.Kind, bed);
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
            DrawGardenTile(home, page, pots[i], visit?.Beds[pots[i].Bed], kept: false, pen, left, top, wide, tall, flat: bed is null);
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
    /// one that's ready a green one, and a bed that's kept for a plan a light blue one.
    /// </summary>
    /// <param name="day">What it asks for on another day, or null for now.</param>
    /// <param name="flat">Whether the words stand beside the picture, as on a flowerpot.</param>
    private void DrawGardenTile(Estate home, GardenPage page, BedSpot spot, BedDay? day, bool kept, Lettering pen, float x, float y, float width, float tall, bool flat = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var (min, max, round) = (pen.At(x, y), pen.At(x + width, y + tall), 12 * scale);
        var tile = TileOf(home, page, spot, day);
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##tile-{home.Id}-{spot.Pot}-{spot.Planter.Number}-{spot.Bed.Number}", max - min);
        var many = page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1 && !spot.Pot;
        var name = $"{page.NameOf(spot)}{(many ? $", patch {spot.Planter.Number}" : string.Empty)}";
#if TEST_COMMANDS
        Qa.TestHook.Press($"gardens.{HomeText.Name(home)}, {name}", ref clicked, tile.Words);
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
            DrawFlatTile(page, spot, tile, pen, x, y, width, tall, ink);
        }
        else if (tile.Empty || (tile.Crop is null && spot.Reading.State == BedState.Unknown && day is null))
        {
            var words = kept && tile.Empty ? "Plan" : tile.Words;
            var tone = kept && tile.Empty ? Theme.Pending : Theme.Muted;
            var middle = x + (width / 2);
            if (kept && tile.Empty)
            {
                pen.Icon(FontAwesomeIcon.Lock, middle, y + (tall / 2) - 10, 13, tone);
            }

            words = pen.Fit(fonts.Note, [words, "?"], width - 6);
            pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, words) / 2), y + (tall / 2) + (kept && tile.Empty ? 1 : -9.5f), 18.9f, tone, words);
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
            Widgets.Tooltip(AboutTile(home, page, spot, name, day, kept));
        }

        if (clicked)
        {
            OpenGarden(home, [spot]);
        }
    }

    // A flowerpot: its picture, and the crop over when it needs the player.
    private void DrawFlatTile(GardenPage page, BedSpot spot, TileWords tile, Lettering pen, float x, float y, float width, float tall, Vector4 ink)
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
        var top = y + ((tall - 34) / 2);
        pen.Write(fonts.NoteStrong, from, top, 17, Theme.Text, pen.Fit(fonts.NoteStrong, name, end - from));
        if (tile.Sign is { } sign)
        {
            pen.Icon(sign, from + 5, top + 17 + 8.5f, 10, ink);
            from += 15;
        }

        pen.Write(tile.Acts ? fonts.NoteStrong : fonts.Note, from, top + 17, 17, ink, pen.Fit(fonts.Note, tile.Words, end - from));
    }

    private string AboutTile(Estate home, GardenPage page, BedSpot spot, string name, BedDay? day, bool kept)
    {
        List<string> lines = [spot.Reading.State is BedState.Empty or BedState.Unknown && day is null ? $"{name}, {(spot.Reading.State == BedState.Empty ? "empty" : "not seen yet")}" : $"{(day?.Crop is { } then ? page.NameOf(then) : day is { Empty: true } ? "Empty" : page.CropOf(spot))}, {char.ToLowerInvariant(name[0])}{name[1..]}"];
        if (day is null && spot.Reading.State is not (BedState.Empty or BedState.Unknown))
        {
            var row = page.RowOf(spot);
            lines.AddRange(new[] { row.Water.Words, row.Ready.Tone == Tone.Plain && row.Ready.Words.Length > 0 ? $"Ready: {row.Ready.Words}" : row.Ready.Words }.Where(w => w.Length > 0));
        }

        if (kept && GardensNow().Keeps(home, spot.Planter) is { } use)
        {
            lines.Add($"Kept for your plan: {CrossPage.TitleOf(use, plugin.Crops.Name)}");
        }

        return string.Join('\n', lines);
    }

    /// <summary>What a patch is kept for, under it. A click opens the plan.</summary>
    private void DrawKeptFor(AllGardens all, CrossUse use, Lettering pen, float x, float y, float width)
    {
        const float Inset = 13;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (min, max) = (pen.At(x, y), pen.At(x + width, y + KeptTall));
        ImGui.SetCursorScreenPos(min);
        ImGui.PushID($"kept-{x}-{y}");
        var clicked = ImGui.InvisibleButton("##kept", max - min);
        ImGui.PopID();
#if TEST_COMMANDS
        Qa.TestHook.Press("gardens.kept", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale);
        }

        draw.AddRect(min, max, ImGui.GetColorU32(Theme.Pending), 12 * scale, ImDrawFlags.None, 1.5f * scale);
        Widgets.Outline(min, max, 12 * scale);
        var room = width - (2 * Inset);
        pen.Icon(FontAwesomeIcon.Lock, x + Inset + 5, y + 20, 11, Theme.Pending);
        pen.Write(fonts.NoteStrong, x + Inset + 17, y + 10, 18.9f, Theme.Pending, pen.Fit(fonts.NoteStrong, ["Kept for your plan", "Your plan"], room - 17));
        pen.Write(fonts.Strong, x + Inset, y + 30, 21, Theme.Text, pen.Fit(fonts.Strong, CrossPage.TitleOf(use, plugin.Crops.Name), room));
        if (all.Plans.Plans.FirstOrDefault(p => p.Use == use).Progress is { } progress)
        {
            pen.Write(fonts.Note, x + Inset, y + 52, 18.9f, Theme.Muted, pen.Fit(fonts.Note, use.Paused ? $"Paused at {CrossPage.StepOf(progress)}" : CrossPage.Now(progress, all.Homes[0].Page.Clock), room));
        }

        if (clicked)
        {
            OpenPlan(use);
        }
    }
}
