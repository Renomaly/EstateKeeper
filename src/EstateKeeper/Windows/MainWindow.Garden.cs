using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using static EstateKeeper.Core.Dashboard.HeaderWords;

namespace EstateKeeper.Windows;

/// <summary>
/// A home's garden (Renomaly approved the mock-ups, 2026-12-24): how many beds need something, the patches as they lie in
/// the yard with the flowerpots under them, and beside them what there is to do tonight, tomorrow and later, or the bed the
/// player opened.
/// </summary>
internal sealed partial class MainWindow
{
    // A garden's words are kept this long. Its times are told to the minute.
    private const int GardenAgainMs = 1_000;

    private readonly Dictionary<Guid, (GardenPage Page, Garden Garden, long At)> gardenPages = [];

    /// <summary>Gets what there is to say about a home's garden, or null when it has none.</summary>
    private GardenPage? GardenOf(Estate home, DateTimeOffset now)
    {
        if (home.Garden is not { Planters.Count: > 0 } garden)
        {
            return null;
        }

        var ticks = Environment.TickCount64;
        if (!gardenPages.TryGetValue(home.Id, out var known) || known.Garden != garden || ticks - known.At >= GardenAgainMs)
        {
            gardenPages[home.Id] = known = (new GardenPage(garden, now, TimeZoneInfo.Local, plugin.Crops.Name), garden, ticks);
        }

        return known.Page;
    }

    /// <summary>Saves what the player changed in a garden, and says it anew at once.</summary>
    private void GardenChanged()
    {
        gardenPages.Clear();
        allGardens = null;
        plugin.Store.Save();
    }

    private static Vector4 GardenInk(GardenCell cell) => cell.State is BedState.Empty or BedState.Unknown || cell.Count == 0 ? Theme.Muted : Theme.Of(cell.Tone);

    /// <summary>The page's first line: what the garden has, and the page's views.</summary>
    private void DrawGardenLine(Estate home, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var page = GardenOf(home, now)!;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var (font, line) = small ? (fonts.Stat, 22.5f) : (fonts.Heading, 26.4f);
        var end = pen.Write(font, 0, 0, line, Theme.Pale, "Garden") + (small ? 9 : 12);
        var note = small ? fonts.Note : fonts.Body;
        var room = width - HomeViewsWidth(home, small) - 14 - end;
        if (new[] { page.Holds, page.HoldsBriefly }.FirstOrDefault(w => pen.Width(note, w) <= room) is { } holds)
        {
            pen.Stand(note, end, pen.Foot(font, line), Theme.Muted, holds);
        }

        DrawHomeViews(pen, home, width, line, small);
    }

    private void DrawGarden(Estate home, DateTimeOffset now)
    {
        var page = GardenOf(home, now)!;
        var small = SmallPage;
        var plain = Theme.Display == DisplayOption.Minimal;
        var tending = TendingAt(home, page, now);
        var way = TendWayOf(home, now);
        if (tending is { } work && !(small && plain))
        {
            DrawTendWork(work.Run, work.Page);
        }
        else if (!page.Learning && !(small && plain))
        {
            DrawGardenCounts(home, page, small ? null : way);
        }
        else if (page.Learning)
        {
            ImGui.Dummy(new Vector2(0, 6 * ImGuiHelpers.GlobalScale));
        }

        if (!GoesOn("garden"))
        {
            return;
        }

        // A small window has the button in a bar of its own at the foot.
        var foot = small && (tending is not null || way is not null) ? TendFoot * ImGuiHelpers.GlobalScale : 0;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - foot;
        if (plain)
        {
            DrawGardenRows(home, page, bottom, tending?.Page);
        }
        else
        {
            DrawGardenBeds(home, page, bottom, tending?.Page, now);
        }

        if (foot > 0)
        {
            DrawTendFoot(home, way, tending);
        }

        DrawTendQuestion(TendQuestionHere);
        DrawBedPopups(home, page, now);
        DrawUndo();
    }

    /// <summary>How many beds need something, as a bar and as numbers, and the button that does it. Leaves the cursor under them.</summary>
    private void DrawGardenCounts(Estate home, GardenPage page, TendWay? way)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var display = Theme.Display;
        var big = display == DisplayOption.Immersive && !small;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var bar = big ? 10f : 7f;
        DrawStepsBar(pen, [.. page.Cells.Where(c => c.Count > 0).Select(c => (c.Count, c.State is BedState.Empty or BedState.Unknown ? Theme.Surface2 : Theme.Of(c.Tone)))], width, bar);

        var number = big ? fonts.Number : display == DisplayOption.Minimal ? fonts.Heading : fonts.Hero;
        var letters = Theme.Fonts.SizeOf(number);
        var top = bar + (big ? 11 : 8);
        var foot = top + pen.Foot(number, letters);
        var cells = page.Cells;

        // In a small window the names stand under the numbers, over the whole width.
        if (small)
        {
            var wide = cells.Select(c => Math.Max(pen.Width(number, Figure(c.Count)), pen.Width(fonts.NoteStrong, c.Brief))).ToList();
            var gap = cells.Count > 1 ? Math.Max(8, (width - wide.Sum()) / (cells.Count - 1)) : 0;
            var left = 0f;
            for (var i = 0; i < cells.Count; i++)
            {
                pen.Stand(number, left, foot, GardenInk(cells[i]), Figure(cells[i].Count));
                pen.Write(fonts.NoteStrong, left, top + letters + 2, 18.9f, Theme.Text, cells[i].Brief);
                left += wide[i] + gap;
            }

            ImGui.SetCursorScreenPos(pen.At(0, top + letters + 2 + 18.9f + 12));
            return;
        }

        if (way is not null)
        {
            using var low = new Widgets.Buttons(big ? 36 : 28);
            var wide = TendButtonWidth(way) / scale;
            var promise = big ? TendPlan.Promise(way.Steps) : string.Empty;
            ImGui.SetCursorScreenPos(pen.At(width - wide, big ? top - 1 : top + ((letters - 28) / 2)));
            DrawTendButton(home, way, "##tend-page", TendQuestionHere);
            pen.Right(fonts.Note, width, top + 39, 18.9f, Theme.Muted, promise);
            width -= Math.Max(wide, pen.Width(fonts.Note, promise)) + 24;
        }

        var between = big ? 34f : 40f;
        var needs = cells.Select(c => Math.Max(pen.Width(number, Figure(c.Count)) + 8 + pen.Width(fonts.Strong, c.Name), big ? pen.Width(fonts.Note, c.Note) : 0)).ToList();
        between = cells.Count > 1 ? Math.Clamp((width - needs.Sum()) / (cells.Count - 1), 12, between) : between;
        var x = 0f;
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            pen.Stand(fonts.Strong, pen.Stand(number, x, foot, GardenInk(cell), Figure(cell.Count)) + 8, foot, Theme.Text, cell.Name);
            if (big)
            {
                pen.Write(fonts.Note, x, top + letters + 2, 18.9f, Theme.Muted, cell.Note);
            }
            else if (OnRow(pen.At(x, top), pen.At(x + needs[i], top + letters)) && cell.Note.Length > 0)
            {
                Widgets.Tooltip($"{cell.Name}: {cell.Note}");
            }

            x += needs[i] + between;
        }

        ImGui.SetCursorScreenPos(pen.At(0, top + letters + (big ? 2 + 18.9f + 13 : 10)));
    }

    /// <summary>The patches and flowerpots, with what there is to do beside them, or under them where there's no room.</summary>
    private void DrawGardenBeds(Estate home, GardenPage page, float bottom, TendPage? tending, DateTimeOffset now)
    {
        const float Gap = 32;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var patches = page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot);
        if (width < 740 || patches > 1)
        {
            // Everything under each other, in one go.
            DrawScroll("##garden", bottom, () =>
            {
                DrawPlanters(home, page, width);
                ImGui.Dummy(new Vector2(0, 16 * scale));
                if (tending is not null)
                {
                    DrawTendList(tending, width);
                    return;
                }

                DrawTendResult(home, page, width, now);
                if (page.Learning)
                {
                    DrawLearning(page, width);
                }
                else if (width < 740 || page.Days.Count == 0)
                {
                    DrawGardenDays(page, width, page.Days);
                }
                else
                {
                    // Today at the left, and the days after it beside that.
                    var from = ImGui.GetCursorScreenPos();
                    var half = (width - Gap) / 2;
                    DrawGardenDays(page, half, [.. page.Days.Take(1)]);
                    var low = ImGui.GetCursorScreenPos().Y;
                    ImGui.SetCursorScreenPos(from + new Vector2((half + Gap) * scale, 0));
                    DrawGardenDays(page, half, [.. page.Days.Skip(1)]);
                    ImGui.SetCursorScreenPos(new Vector2(from.X, Math.Max(low, ImGui.GetCursorScreenPos().Y)));
                }

                ImGui.Dummy(new Vector2(0, 10 * scale));
                DrawGardenFoot(home, page, width);
                ImGui.Dummy(new Vector2(0, 14 * scale));
            });
            return;
        }

        var left = Math.Clamp(MathF.Round((width - Gap) * 0.54f), 400, 560);
        var right = width - left - Gap;
        DrawScroll("##garden", bottom, () =>
        {
            DrawPlanters(home, page, left);
            ImGui.Dummy(new Vector2(0, 14 * scale));
        }, left * scale);

        ImGui.SetCursorScreenPos(at + new Vector2((left + Gap) * scale, 0));
        if (tending is not null)
        {
            DrawScroll("##garden-tending", bottom, () => DrawTendList(tending, right), right * scale);
            return;
        }

        if (OpenBed(home, page) is { } open)
        {
            DrawScroll("##garden-bed", bottom, () => DrawBedAbout(home, page, open, right, (bottom - at.Y) / scale), right * scale);
            return;
        }

        if (page.Learning)
        {
            DrawScroll("##garden-days", bottom, () => DrawLearning(page, right), right * scale);
            return;
        }

        var foot = FreeBedsOf(home, page, now).Any || WateringOf(page).Count > 0 ? GardenFootTall(home, page) + 2 : 0;
        DrawScroll("##garden-days", bottom - (foot * scale), () =>
        {
            DrawTendResult(home, page, right, now);
            DrawGardenDays(page, right, page.Days);
        }, right * scale);
        ImGui.SetCursorScreenPos(new Vector2(at.X + ((left + Gap) * scale), bottom - (foot * scale)));
        DrawGardenFoot(home, page, right);
    }

    /// <summary>What there is to do, day by day.</summary>
    private void DrawGardenDays(GardenPage page, float width, IReadOnlyList<GardenDay> days)
    {
        const float Picture = 34, Indent = Picture + 11;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var tall = Theme.Display == DisplayOption.Compact ? 42f : 44f;
        var y = 0f;
        if (days.Count == 0 && page.Days.Count == 0)
        {
            y = DrawHomesNote(pen, 0, y, width, "Nothing grows here now. Plant something and EstateKeeper keeps its times.");
        }

        for (var d = 0; d < days.Count; d++)
        {
            y += d > 0 ? 9 : 0;
            pen.Write(fonts.Stat, 0, y, 22.5f, Theme.Pale, days[d].Name);
            y += 22.5f + 5;
            foreach (var job in days[d].Jobs)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
                Widgets.PiecePicture(IconOf(job.Beds[0]), pen.At(0, y + ((tall - Picture) / 2)), Picture * scale);
                var ink = Theme.Quiet(job.When.Tone);
                var from = pen.Right(job.When.Tone == Tone.Plain ? fonts.Note : fonts.NoteStrong, width, y, tall, ink, job.When.Words) - 12;
                var room = from - Indent;
                var (title, about) = (pen.Fit(fonts.Strong, job.Title, room), pen.Fit(fonts.Note, job.About, room));
                pen.Write(fonts.Strong, Indent, y + ((tall - 37.5f) / 2), 19.5f, Theme.Text, title);
                pen.Write(fonts.Note, Indent, y + ((tall - 37.5f) / 2) + 19.5f, 18, Theme.Muted, about);
                if ((title != job.Title || about != job.About) && OnRow(pen.At(0, y), pen.At(from, y + tall)))
                {
                    Widgets.Tooltip($"{job.Title}\n{job.About}");
                }

                y += tall;
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    /// <summary>Gets the beds a watering is for. One that should be dead by now may have been watered by someone else.</summary>
    private static List<BedSpot> WateringOf(GardenPage page) =>
        [.. page.Spots.Where(s => s.Reading is { State: BedState.Wilting } or { State: BedState.Growing or BedState.WaterSoon, WaterBy: not null } or { State: BedState.Dead, Seen: false })];

    /// <summary>The line under what there is to do: what free beds get, and Mark all as watered.</summary>
    private void DrawGardenFoot(Estate home, GardenPage page, float width)
    {
        const float Line = 40;
        var beds = WateringOf(page);
        var free = FreeBedsOf(home, page, page.Clock.Now);
        if (beds.Count == 0 && !free.Any)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        Widgets.Rule(at, width * scale);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var tall = GardenFootTall(home, page);
        var all = "Mark all as watered";
        if ((free.Chooses ? FreeBedsWidth(page, pen) : pen.Width(plugin.Fonts.Medium, free.Cross)) + 14 + (Widgets.LinkWidth(all) / scale) > width)
        {
            all = "Mark as watered";
        }

        var end = beds.Count == 0 ? width : width - (Widgets.LinkWidth(all) / scale);
        var under = Line - 6;
        if (free.Chooses)
        {
            DrawFreeBeds(page, pen, Line, end - 14);
        }

        if (free.Cross.Length > 0)
        {
            ImGui.SetCursorScreenPos(pen.At(0, free.Chooses ? under : (Line - 21) / 2));
            var opened = Widgets.LinkText(free.Cross, "Opens the crossbreeding plan you use. Tend the garden plants each step when its patch is free.");
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.cross", ref opened);
#endif
            if (opened)
            {
                OpenCrossInUse();
            }

            under += free.Chooses ? FootLine : 0;
        }

        pen.Write(plugin.Fonts.Note, 0, under, 18.9f, Theme.Attention, pen.Fit(plugin.Fonts.Note, free.Missing, width));

        ImGui.SetCursorScreenPos(at);
        if (beds.Count == 0)
        {
            ImGui.Dummy(new Vector2(width, tall) * scale);
            return;
        }

        ImGui.SetCursorScreenPos(at + new Vector2(end, (Line - 21) / 2) * scale);
        var clicked = Widgets.LinkText(all, "For when you watered them yourself. EstateKeeper then counts from now.");
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.watered-all", ref clicked);
#endif
        if (clicked)
        {
            MarkWatered(page, beds);
        }

        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    private const float FootLine = 19;

    // The first line, and what else there is to say about the free beds.
    private float GardenFootTall(Estate home, GardenPage page) => 40 + ((Math.Max(1, FreeBedsOf(home, page, page.Clock.Now).Lines) - 1) * FootLine);

    /// <summary>The player says that beds have been watered. It can be undone for a few seconds.</summary>
    private void MarkWatered(GardenPage page, IReadOnlyList<BedSpot> beds)
    {
        var before = beds.Select(b => (b.Bed, b.Bed.WateredAt, b.Bed.WiltingFrom, b.Bed.Look, b.Bed.LookedAt)).ToList();
        foreach (var spot in beds)
        {
            spot.Bed.Water(DateTimeOffset.UtcNow);
        }

        GardenChanged();
        var where = page.Where(beds);
        OfferUndo($"{Capital(where)} {(beds.Count == 1 ? "is" : "are")} marked as watered.", () =>
        {
            foreach (var (bed, watered, wilting, look, seen) in before)
            {
                (bed.WateredAt, bed.WiltingFrom, bed.Look, bed.LookedAt) = (watered, wilting, look, seen);
            }

            GardenChanged();
        });
    }

    /// <summary>What a new garden asks for: the game only tells what grows in a bed once it's clicked.</summary>
    private void DrawLearning(GardenPage page, float width)
    {
        const float Row = 40;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var pots = page.Spots.All(s => s.Pot);
        pen.Write(fonts.Heading, 0, 0, 26.4f, Theme.Pale, pots ? "Click each flowerpot once" : "Click each bed once");
        var y = Paragraph(26.4f + 8, fonts.Body, 22.5f, Theme.Text, "The game only tells what grows in a bed when you click it, so click each one, or water them as you would anyway.") + 14;
        var seen = page.Spots.Where(s => s.Reading.State != BedState.Unknown).ToList();
        if (seen.Count > 0)
        {
            var where = page.Where(seen);
            Line(FontAwesomeIcon.Check, Theme.Good, $"{Capital(where)} {(seen.Count == 1 ? "is" : "are")} done");
        }

        var left = page.Counts.Unknown;
        var noun = pots ? left == 1 ? " flowerpot" : " flowerpots" : !page.Spots.Any(s => s.Pot) ? left == 1 ? " bed" : " beds" : string.Empty;
        Line(FontAwesomeIcon.Question, Theme.Muted, $"{Capital(Spelled(left))}{noun} to go");
        y += 16;
        pen.Write(fonts.Stat, 0, y, 22.5f, Theme.Pale, "When will they be ready?");
        y = Paragraph(y + 22.5f + 6, fonts.Body, 22.5f, Theme.Muted, "For crops that were already growing, EstateKeeper shows the latest day they can be ready. It knows the exact time for everything you plant from now on.") + 12;
        if (page.Spots.Any(s => s.Reading is { ReadyByThen: true, State: BedState.Growing or BedState.WaterSoon or BedState.Wilting }))
        {
            ImGui.SetCursorScreenPos(pen.At(0, y));
            using var low = new Widgets.Buttons(28);
            var know = Widgets.IconTextButton(FontAwesomeIcon.Pen, "I know when I planted them");
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.planted", ref know);
#endif
            if (know)
            {
                plantedAsked = true;
            }

            y += 28;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 14) * scale);

        float Paragraph(float top, Dalamud.Interface.ManagedFontAtlas.IFontHandle font, float line, Vector4 ink, string text)
        {
            foreach (var words in pen.Wrap(font, text, width))
            {
                pen.Write(font, 0, top, line, ink, words);
                top += line;
            }

            return top;
        }

        void Line(FontAwesomeIcon icon, Vector4 ink, string words)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            pen.Icon(icon, 9, y + (Row / 2), 13, ink);
            pen.Write(fonts.Body, 29, y, Row, Theme.Text, pen.Fit(fonts.Body, words, width - 29));
            y += Row;
        }
    }
}
