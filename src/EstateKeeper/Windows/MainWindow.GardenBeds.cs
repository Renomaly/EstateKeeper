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
/// The beds of a garden (Renomaly approved the mock-ups, 2026-12-24): each patch as it lies in the yard, a deluxe one with
/// its eight beds around the middle, and the flowerpots. A bed is orange when it's time to water it, red once it wilts and
/// green when it's ready. A player who wants more rows than pictures has them as a table.
/// </summary>
internal sealed partial class MainWindow
{
    // The beds of a patch in the order they're drawn, row by row. They're counted clockwise from the upper left corner,
    // and a 0 is the middle of a deluxe patch.
    private static readonly int[] RoundBeds = [1, 2, 4, 3];
    private static readonly int[] OblongBeds = [1, 2, 3, 6, 5, 4];
    private static readonly int[] DeluxeBeds = [1, 2, 3, 8, 0, 4, 7, 6, 5];

    /// <summary>Which bed is open: its home, and its patch or flowerpot there.</summary>
    private readonly record struct BedPlace(Guid Home, bool Pot, int Planter, int Bed);

    private BedPlace? openBed;

    // Whether the bed was just clicked where its window has to open for it.
    private bool bedAsked;

    private static BedPlace PlaceOf(Estate home, BedSpot spot) => new(home.Id, spot.Pot, spot.Planter.Number, spot.Bed.Number);

    /// <summary>Gets the bed the player opened, while it's in this garden.</summary>
    private BedSpot? OpenBed(Estate home, GardenPage page) => openBed is { } place ? page.Spots.FirstOrDefault(s => PlaceOf(home, s) == place) : null;

    private uint IconOf(BedSpot spot) => spot.Bed.Growing is { } crop ? plugin.Crops.Icon(crop) : 0;

    // The sign before what a bed says. Colour is never all there is.
    private static FontAwesomeIcon? SignOf(BedReading bed) => bed.State switch
    {
        BedState.Wilting => FontAwesomeIcon.ExclamationTriangle,
        BedState.WaterSoon => FontAwesomeIcon.Tint,
        BedState.Ready => FontAwesomeIcon.Check,
        BedState.Dead => FontAwesomeIcon.Times,
        BedState.Growing => bed.WaterBy is null ? FontAwesomeIcon.Clock : FontAwesomeIcon.Tint,
        _ => null,
    };

    /// <summary>Draws a sign and words, and returns where they end.</summary>
    private float DrawSign(Lettering pen, float x, float y, float line, float room, FontAwesomeIcon? sign, StatusText text, bool brief = false, Vector4? quiet = null)
    {
        const float Size = 11, Wide = 17;
        var ink = text.Tone == Tone.Plain ? quiet ?? Theme.Muted : Theme.Of(text.Tone);
        var font = text.Tone == Tone.Plain ? plugin.Fonts.Note : plugin.Fonts.NoteStrong;
        if (sign is { } icon)
        {
            pen.Icon(icon, x + 6, y + (line / 2) + 0.5f, Size, ink);
            (x, room) = (x + Wide, room - Wide);
        }

        return pen.Write(font, x, y, line, ink, brief ? pen.Fit(font, text.Brief, room) : pen.Fit(font, [text.Words, text.Brief], room));
    }

    /// <summary>The patches beside or under each other, and the flowerpots under them. Leaves the cursor under it all.</summary>
    /// <param name="only">Whether only the flowerpots are drawn, or only the patches. Null draws both.</param>
    /// <param name="quick">Whether it's in the garden button's window: its beds then open in EstateKeeper.</param>
    private void DrawPlanters(Estate home, GardenPage page, float width, PlanterKind? only = null, bool quick = false)
    {
        const float Between = 20, Least = 210;
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot && only != PlanterKind.Flowerpot).ToList();
        var pots = page.Spots.Where(s => s.Pot && only is null or PlanterKind.Flowerpot).ToList();
        var y = 0f;
        if (patches.Count > 0)
        {
            var across = Math.Clamp((int)((width + Between) / (Least + Between)), 1, patches.Count);
            var wide = (width - ((across - 1) * Between)) / across;
            for (var i = 0; i < patches.Count; i += across)
            {
                y += i > 0 ? Between : 0;
                var row = patches.Skip(i).Take(across).ToList();
                y = row.Select((p, n) => DrawPatch(home, page, p, pen, n * (wide + Between), y, wide, among: patches.Count > 1, quick)).Max();
            }
        }

        if (pots.Count > 0)
        {
            const float Gap = 8;
            var tall = Theme.Display == DisplayOption.Compact ? 50f : 54f;
            var across = Math.Clamp((int)((width + Gap) / (200 + Gap)), 1, Math.Max(2, Math.Min(4, pots.Count)));
            var wide = (width - ((across - 1) * Gap)) / across;
            y += y > 0 ? Gap : 0;
            for (var i = 0; i < pots.Count; i++)
            {
                DrawPot(home, page, pots[i], pen, i % across * (wide + Gap), y + (i / across * (tall + Gap)), wide, tall, quick);
            }

            var rows = (pots.Count + across - 1) / across;
            y += (rows * tall) + ((rows - 1) * Gap);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    /// <summary>One patch as it lies in the yard. Returns where it ends.</summary>
    /// <param name="among">Whether the garden has more patches, so that this one says which it is.</param>
    /// <param name="quick">Whether it's in the garden button's window: its beds then open in EstateKeeper.</param>
    private float DrawPatch(Estate home, GardenPage page, Planter patch, Lettering pen, float x, float y, float width, bool among, bool quick = false)
    {
        const float Gap = 8;
        var fonts = plugin.Fonts;
        var small = width < 340;
        var tall = small ? 78f : SmallPage ? 86f : 104f;
        var (beds, across) = patch.Kind switch
        {
            PlanterKind.Round => (RoundBeds, 2),
            PlanterKind.Oblong => (OblongBeds, 3),
            _ => (DeluxeBeds, 3),
        };
        var name = among ? $"Patch {patch.Number}" : GardenPage.PatchName(patch.Kind);
        var about = page.AboutPatch(patch, among || quick);
        if (!beds.Contains(0))
        {
            // Only a deluxe patch has a middle for its name.
            var end = pen.Write(fonts.Stat, x, y, 22.5f, Theme.Pale, name) + 10;
            pen.Stand(fonts.Note, end, y + pen.Foot(fonts.Stat, 22.5f), Theme.Quiet(about.Tone), about.Words);
            y += 22.5f + 6;
        }

        var wide = (width - ((across - 1) * Gap)) / across;
        for (var i = 0; i < beds.Length; i++)
        {
            var (left, top) = (x + (i % across * (wide + Gap)), y + (i / across * (tall + Gap)));
            if (beds[i] == 0)
            {
                var middle = left + (wide / 2);
                var from = top + ((tall - (small ? 41.4f : 66)) / 2);
                if (!small)
                {
                    pen.Icon(FontAwesomeIcon.Seedling, middle, from + 10, 19, Theme.Pale);
                    from += 24.6f;
                }

                pen.Write(fonts.Stat, middle - (pen.Width(fonts.Stat, name) / 2), from, 22.5f, Theme.Pale, name);
                var says = pen.Width(fonts.Note, about.Words) <= wide ? about.Words : about.Brief;
                pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, says) / 2), from + 22.5f, 18.9f, Theme.Quiet(about.Tone), says);
                continue;
            }

            if (page.Spots.FirstOrDefault(s => s.Planter == patch && s.Bed.Number == beds[i]) is { } spot)
            {
                DrawBed(home, page, spot, pen, left, top, wide, tall, small, quick);
            }
        }

        return y + ((beds.Length + across - 1) / across * (tall + Gap)) - Gap;
    }

    /// <summary>Gets what a bed says, and its sign: how it's doing, or what's being done to it.</summary>
    private (StatusText Text, FontAwesomeIcon? Sign, bool Busy) SayOf(Estate home, GardenPage page, BedSpot spot) =>
        TendingAt(home, page, page.Clock.Now)?.Page.RowOf(spot) is { } row
            ? (Told(row), TendSign(row).Sign, row.Stand == TendStand.Now)
            : (page.NoteOf(spot), SignOf(spot.Reading), false);

    // What's being done to a bed, or just was.
    private static StatusText Told(TendRow row) =>
        new(TendPage.NoteOf(row), row.Stand switch { TendStand.Now => Tone.Pick, TendStand.LeftAlone => Tone.Attention, _ => Tone.Plain }, Short: HeaderWords.Capital(row.Word));

    /// <summary>What a bed or flowerpot does under the mouse and the keyboard, and the tile it stands on.</summary>
    private void DrawBedTile(Estate home, GardenPage page, BedSpot spot, Vector2 min, Vector2 max, bool quick, bool busy)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var round = 12 * scale;
        var place = PlaceOf(home, spot);
        var open = !quick && openBed == place;
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##bed-{place.Pot}-{place.Planter}-{place.Bed}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"garden.{page.NameOf(spot)}{(page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1 && !spot.Pot ? $", patch {spot.Planter.Number}" : string.Empty)}", ref clicked, open);
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (clicked && quick)
        {
            LeaveQuickGarden(() => OpenGarden(home, [spot]));
        }
        else if (clicked)
        {
            openBed = open ? null : place;
            bedAsked = !open;
        }

        if (spot.Reading.State == BedState.Empty)
        {
            if (open || hovered)
            {
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), round);
            }

            if (!open)
            {
                DashedRect(draw, min, max, round, ImGui.GetColorU32(Theme.Middle), scale);
            }
        }
        else
        {
            draw.AddRectFilled(min, max, ImGui.GetColorU32(open || hovered ? Theme.Surface2 : Theme.Surface), round);
            if (spot.Reading.State is BedState.Wilting or BedState.Dead)
            {
                draw.AddRect(min, max, ImGui.GetColorU32(Theme.Lost), round, ImDrawFlags.None, 1.5f * scale);
            }
        }

        if (busy)
        {
            draw.AddRect(min, max, ImGui.GetColorU32(Theme.Accent), round, ImDrawFlags.None, 2 * scale);
        }
        else if (open)
        {
            draw.AddRect(min, max, ImGui.GetColorU32(Theme.Plain), round, ImDrawFlags.None, 2 * scale);
        }

        Widgets.Outline(min, max, round);
    }

    private void DrawBed(Estate home, GardenPage page, BedSpot spot, Lettering pen, float x, float y, float width, float tall, bool small, bool quick)
    {
        const float Edge = 10, Name = 16.5f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (min, max) = (pen.At(x, y), pen.At(x + width, y + tall));
        var (note, sign, busy) = SayOf(home, page, spot);
        DrawBedTile(home, page, spot, min, max, quick, busy);
        var middle = x + (width / 2);
        var bed = page.NameOf(spot);
        if (spot.Reading.State is BedState.Empty or BedState.Unknown)
        {
            var unknown = spot.Reading.State == BedState.Unknown;
            var (first, under) = unknown ? ("?", small ? bed : pen.Fit(fonts.Note, [$"{bed}, not seen yet", bed], width - 8)) : ("Empty", bed);
            var top = y + ((tall - 39.9f) / 2);
            if (note.Tone != Tone.Plain)
            {
                // It's being planted, or was left alone.
                var said = small ? note with { Words = note.Brief } : note;
                pen.Write(fonts.Medium, middle - (pen.Width(fonts.Medium, bed) / 2), top, 21, Theme.Text, bed);
                DrawSign(pen, Math.Max(x + 4, middle - ((17 + pen.Width(fonts.NoteStrong, said.Words)) / 2)), top + 21, 18.9f, width - 8, sign, said, brief: small);
                return;
            }

            pen.Write(fonts.Medium, middle - (pen.Width(fonts.Medium, first) / 2), top, 21, unknown ? Theme.Muted : Theme.Text, first);
            pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, under) / 2), top + 21, 18.9f, Theme.Muted, under);
            return;
        }

        if (small)
        {
            const float Picture = 38;
            Widgets.PiecePicture(IconOf(spot), pen.At(middle - (Picture / 2), y + 8), Picture * scale);
            var brief = note with { Words = note.Brief };
            var wide = 17 + pen.Width(note.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong, brief.Words);
            if (wide > width - 8 && note.Tone == Tone.Plain)
            {
                // The time matters more than its sign, which only a coloured one needs.
                (sign, wide) = (null, wide - 17);
            }

            DrawSign(pen, Math.Max(x + 4, middle - (wide / 2)), y + 8 + Picture + 5, 18.9f, width - 8, sign, brief, brief: true);
            if (ImGui.IsMouseHoveringRect(min, max) && ImGui.IsWindowHovered())
            {
                Widgets.Tooltip($"{page.CropOf(spot)}, {bed.ToLowerInvariant()}\n{note.Words}");
            }

            return;
        }

        const float Side = 38;
        var pad = tall > 90 ? 9f : 7f;
        Widgets.PiecePicture(IconOf(spot), pen.At(x + Edge, y + pad + 6), Side * scale);
        var from = x + Edge + Side + 9;
        var room = width - Edge - Side - 9 - 6;
        var name = pen.Wrap(fonts.NoteStrong, page.CropOf(spot), room);
        var lines = name.Count <= 2 ? name : [name[0], pen.Fit(fonts.NoteStrong, string.Join(' ', name.Skip(1)), room)];
        var line = y + pad + ((50 - (lines.Count * Name) - 17) / 2);
        foreach (var words in lines)
        {
            pen.Write(fonts.NoteStrong, from, line, Name, Theme.Text, pen.Fit(fonts.NoteStrong, words, room));
            line += Name;
        }

        pen.Write(fonts.Note, from, line, 17, Theme.Muted, bed);
        var foot = y + tall - pad - 18.9f;
        if (tall > 90 && (spot.Reading.State == BedState.Ready ? 1 : spot.Reading.Grown) is { } grown)
        {
            DrawMeter(pen, x + Edge, foot - 9, width - (2 * Edge), 5, grown, Theme.Background, spot.Reading.State == BedState.Ready ? Theme.Good : Theme.Pale);
        }

        DrawSign(pen, x + Edge, foot, 18.9f, width - Edge - 4, sign, note);
    }

    private void DrawPot(Estate home, GardenPage page, BedSpot spot, Lettering pen, float x, float y, float width, float tall, bool quick)
    {
        const float Side = 36;
        var fonts = plugin.Fonts;
        var (note, sign, busy) = SayOf(home, page, spot);
        DrawBedTile(home, page, spot, pen.At(x, y), pen.At(x + width, y + tall), quick, busy);
        var name = page.NameOf(spot);
        if (spot.Reading.State is BedState.Empty or BedState.Unknown)
        {
            var words = $"{name}, {(spot.Reading.State == BedState.Empty ? "empty" : "not seen yet")}";
            pen.Write(fonts.Note, x + ((width - pen.Width(fonts.Note, words)) / 2), y, tall, Theme.Muted, words);
            return;
        }

        Widgets.PiecePicture(IconOf(spot), pen.At(x + 9, y + ((tall - Side) / 2)), Side * ImGuiHelpers.GlobalScale);
        var (from, end) = (x + 9 + Side + 10, x + width - 8);
        var top = y + ((tall - 36.9f) / 2);
        var crop = pen.Fit(fonts.NoteStrong, page.CropOf(spot), end - from);
        var after = pen.Write(fonts.NoteStrong, from, top, 18, Theme.Text, crop) + 9;
        if (after + pen.Width(fonts.Note, name) <= end)
        {
            pen.Write(fonts.Note, after, top, 18, Theme.Muted, name);
        }

        DrawSign(pen, from, top + 18, 18.9f, end - from, sign, note);
    }

    /// <summary>Draws a dashed line around a tile with round corners.</summary>
    private static void DashedRect(ImDrawListPtr draw, Vector2 min, Vector2 max, float round, uint colour, float scale)
    {
        const int Corner = 6;
        List<Vector2> way = [];
        (Vector2 Middle, float From)[] corners =
        [
            (new(max.X - round, min.Y + round), -MathF.PI / 2),
            (new(max.X - round, max.Y - round), 0),
            (new(min.X + round, max.Y - round), MathF.PI / 2),
            (new(min.X + round, min.Y + round), MathF.PI),
        ];
        foreach (var (middle, from) in corners)
        {
            for (var i = 0; i <= Corner; i++)
            {
                var (sin, cos) = MathF.SinCos(from + (i * MathF.PI / 2 / Corner));
                way.Add(middle + (new Vector2(cos, sin) * round));
            }
        }

        // Dashes and gaps of one length, as many as go around evenly.
        way.Add(way[0]);
        var length = way.Zip(way.Skip(1), Vector2.Distance).Sum();
        var step = length / (2 * MathF.Max(1, MathF.Round(length / (8 * scale))));
        var (walked, on) = (0f, true);
        for (var i = 1; i < way.Count; i++)
        {
            var (from, to) = (way[i - 1], way[i]);
            var left = Vector2.Distance(from, to);
            var direction = left > 0 ? (to - from) / left : Vector2.Zero;
            while (left > 0)
            {
                var part = Math.Min(left, step - walked);
                if (on)
                {
                    draw.AddLine(from, from + (direction * part), colour, 1.5f * scale);
                }

                (from, left, walked) = (from + (direction * part), left - part, walked + part);
                if (walked >= step - 0.01f)
                {
                    (walked, on) = (0, !on);
                }
            }
        }
    }

    /// <summary>The beds without pictures: a table in a wide window, and a list in a small one.</summary>
    private void DrawGardenRows(Estate home, GardenPage page, float bottom, TendPage? tending)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var wide = width >= 700;
        var tall = wide ? 28f : 33f;
        var among = page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1;

        // Bed, crop, water, ready, last watered and how far it has grown.
        var end = width - 112;
        float[] at = [0, 56, 90, 90 + ((end - 90) * 0.29f), 90 + ((end - 90) * 0.55f), 90 + ((end - 90) * 0.79f), end + 12];
        if (wide)
        {
            var heads = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            foreach (var (name, x) in new[] { ("Bed", at[0]), ("Crop", at[2]), ("Water", at[3]), ("Ready", at[4]), ("Last watered", at[5]), ("Growth", at[6]) })
            {
                heads.Write(fonts.Note, x, 0, 20, Theme.Muted, name);
            }

            ImGui.SetCursorScreenPos(heads.At(0, 22));
        }

        DrawScroll("##garden-rows", bottom, () =>
        {
            // What needs the player first, then the others in their own order.
            foreach (var spot in page.Spots.OrderBy(s => s.Reading.State switch { BedState.Wilting => 0, BedState.Dead => 1, BedState.WaterSoon => 2, BedState.Ready => 3, BedState.Growing => 4, BedState.Unknown => 5, _ => 6 }))
            {
                var start = ImGui.GetCursorScreenPos();
                var pen = new Lettering(ImGui.GetWindowDrawList(), start);
                var place = PlaceOf(home, spot);
                var clicked = ImGui.InvisibleButton($"##bed-{place.Pot}-{place.Planter}-{place.Bed}", new Vector2(width, tall) * scale);
#if TEST_COMMANDS
                Qa.TestHook.Press($"garden.{page.NameOf(spot)}{(among && !spot.Pot ? $", patch {spot.Planter.Number}" : string.Empty)}", ref clicked, openBed == place);
#endif
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    Widgets.LightRow(start, pen.At(width, tall));
                }

                Widgets.Outline(start, pen.At(width, tall), 6 * scale);
                if (clicked)
                {
                    (openBed, bedAsked) = (place, true);
                }

                Widgets.Rule(start, width * scale);
                var number = spot.Pot ? page.NameOf(spot).Replace("Flowerpot", "Pot", StringComparison.Ordinal) : among ? $"{spot.Planter.Number}, {spot.Bed.Number}" : $"{spot.Bed.Number}";
                pen.Write(fonts.Note, 0, 0, tall, Theme.Muted, number);
                var none = spot.Reading.State is BedState.Empty or BedState.Unknown;
                var busy = tending?.RowOf(spot);
                if (!none)
                {
                    Widgets.PiecePicture(IconOf(spot), pen.At(at[1], (tall - 22) / 2), 22 * scale);
                }

                var name = none ? page.NoteOf(spot).Words : page.CropOf(spot);
                var ink = none ? Theme.Muted : Theme.Text;
                var font = none ? fonts.Body : fonts.Medium;
                if (!wide)
                {
                    var note = busy is null ? page.NoteOf(spot) : Told(busy);
                    var noted = note.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong;
                    var from = none && busy is null ? width : width - pen.Width(noted, note.Words) - 17;
                    pen.Write(font, at[2], 0, tall, ink, pen.Fit(font, name, from - at[2] - 10));
                    if (!none || busy is not null)
                    {
                        DrawSign(pen, from, 0, tall, width - from, busy is null ? SignOf(spot.Reading) : TendSign(busy).Sign, note);
                    }
                }
                else
                {
                    pen.Write(font, at[2], 0, tall, ink, pen.Fit(font, name, at[3] - at[2] - 10));
                    if (none && busy is not null)
                    {
                        Column(Told(busy), at[3], at[4], Theme.Muted);
                    }
                    else if (!none)
                    {
                        var row = page.RowOf(spot);
                        Column(busy is not null ? Told(busy)
                            : row.Water.Words.Length > 0 ? row.Water
                            : new StatusText("Not needed again", Tone.Plain), at[3], at[4], Theme.Muted);
                        Column(row.Ready, at[4], at[5], Theme.Text);
                        Column(new StatusText(page.LastWatered(spot), Tone.Plain), at[5], at[6], Theme.Muted);
                        if ((spot.Reading.State == BedState.Ready ? 1 : spot.Reading.Grown) is { } grown)
                        {
                            DrawMeter(pen, at[6], (tall / 2) - 2.5f, width - at[6], 5, grown, Theme.Surface, spot.Reading.State == BedState.Ready ? Theme.Good : Theme.Pale);
                        }
                    }
                }

                ImGui.SetCursorScreenPos(pen.At(0, tall));

                void Column(StatusText text, float from, float to, Vector4 quiet)
                {
                    var face = text.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong;
                    pen.Write(face, from, 0, tall, text.Tone == Tone.Plain ? quiet : Theme.Of(text.Tone), pen.Fit(face, text.Words, to - from - 8));
                }
            }

            if (tending is not null || (WateringOf(page).Count == 0 && !FreeBedsOf(home, page, page.Clock.Now).Any))
            {
                Widgets.Rule(ImGui.GetCursorScreenPos(), width * scale);
            }

            if (tending is null)
            {
                DrawGardenFoot(home, page, width);
            }
            ImGui.Dummy(new Vector2(width, 12) * scale);
        });
    }
}
