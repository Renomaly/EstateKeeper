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
/// What there is to say about a home's garden (Renomaly approved the mock-ups, 2026-12-24): what there is to do tonight,
/// tomorrow and later while EstateKeeper only keeps track, and what a garden asks for that hasn't been seen yet.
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
