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
/// The week ahead on Gardening's first page (Renomaly approved the mock-ups, 2026-12-25): a tile for each day, and what the
/// chosen one asks for with the seeds and soils to have ready.
/// </summary>
internal sealed partial class MainWindow
{
    // The day the player chose, counted from today.
    private int gardenDay;

    private static bool AnyStep(AllGardens all) => all.Week.Any(d => d.Step > 0);

    private static (int Across, float Tall) WeekShape(AllGardens all, float width)
    {
        var across = (width - (6 * GardenLayout.Gap)) / GardenWeek.Days >= 62 ? GardenWeek.Days : 4;
        var line = Theme.Display == DisplayOption.Immersive ? 21f : 19f;
        return (across, (Theme.Display == DisplayOption.Immersive ? 38 : 31) + ((AnyStep(all) ? 3 : 2) * line) + 5);
    }

    // The week with its name over it.
    private static float WeekTall(AllGardens all, float width) =>
        WeekShape(all, width) is var (across, tall) ? 32 + ((GardenWeek.Days + across - 1) / across * (tall + GardenLayout.Gap)) - GardenLayout.Gap : 0;

    /// <summary>The seven days, each with how much there is to water and to harvest. A click on one shows what it asks for.</summary>
    private void DrawGardenWeek(AllGardens all, float width)
    {
        const float Gap = GardenLayout.Gap, Inset = 11;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var after = pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, "This week") + 12;
        pen.Stand(fonts.Note, after, pen.Foot(fonts.Stat, 22.5f), Theme.Muted, "click a day to see what it asks for");
        var (across, tall) = WeekShape(all, width);
        var wide = (width - ((across - 1) * Gap)) / across;
        var full = Theme.Display == DisplayOption.Immersive;
        var (head, line) = full ? (9f, 21f) : (6f, 19f);
        var inset = wide < 90 ? 8 : Inset;
        foreach (var day in all.Week)
        {
            var (x, y) = (day.Day % across * (wide + Gap), 32 + (day.Day / across * (tall + Gap)));
            var (min, max) = (pen.At(x, y), pen.At(x + wide, y + tall));
            var open = day.Day == gardenDay;
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##day-{day.Day}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"gardens.day.{day.Day}", ref clicked, $"{day.Name}: {day.Water}, {day.Harvest}");
#endif
            var hovered = ImGui.IsItemHovered();
            draw.AddRectFilled(min, max, ImGui.GetColorU32(open || hovered ? Theme.Surface2 : Theme.Surface), 12 * scale);
            if (open)
            {
                draw.AddRect(min, max, ImGui.GetColorU32(Theme.Plain), 12 * scale, ImDrawFlags.None, 2 * scale);
            }

            Widgets.Outline(min, max, 12 * scale);
            var room = wide - inset - 5;
            pen.Write(fonts.NoteStrong, x + inset, y + head, 18.9f, Theme.Text, pen.Fit(fonts.NoteStrong, [day.Name, string.Join(' ', day.Name.Split(' ').Take(2))], room));
            var top = y + head + line + (full ? 1 : 0);
            Line(FontAwesomeIcon.Tint, day.Water, day.Day == 0 ? Theme.Attention : Theme.Text);
            Line(FontAwesomeIcon.Check, day.Harvest, day.Day == 0 ? Theme.Good : Theme.Text);
            if (day.Step > 0)
            {
                pen.Icon(FontAwesomeIcon.Seedling, x + inset + 5, top + 10, 11, Theme.Pending);
                pen.Write(fonts.Note, x + inset + 18, top, 18.9f, Theme.Pending, pen.Fit(fonts.Note, [$"Step {day.Step}", $"{day.Step}"], room - 18));
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(AboutDay(day));
            }

            if (clicked)
            {
                gardenDay = open ? 0 : day.Day;
            }

            void Line(FontAwesomeIcon icon, int count, Vector4 ink)
            {
                ink = count == 0 ? Theme.Middle : ink;
                pen.Icon(icon, x + inset + 5, top + 10, 11, count == 0 || day.Day > 0 ? count == 0 ? Theme.Middle : Theme.Muted : ink);
                pen.Write(fonts.Note, x + inset + 18, top, 18.9f, ink, Figure(count));
                top += line;
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, WeekTall(all, width)) * scale);
    }

    private static string AboutDay(GardenDate day)
    {
        string[] says =
        [
            .. new[]
            {
                day.Water > 0 ? $"{HeaderWords.Counted(day.Water, "crop")} to water" : null,
                day.Harvest > 0 ? $"{HeaderWords.Counted(day.Harvest, "crop")} to harvest" : null,
                day.Step > 0 ? $"step {day.Step} of your plan to plant" : null,
            }.OfType<string>(),
        ];
        return $"{day.Title}: {(says.Length == 0 ? "nothing to do" : string.Join(", ", says))}";
    }

    /// <summary>What today asks for, or the day the player chose.</summary>
    private void DrawGardenDay(AllGardens all, GardenDate day, float width)
    {
        if (day.Day == 0)
        {
            DrawRound(all, width);
            DrawAfterThat(all, width);
            return;
        }

        const float Pad = 17, Row = 52;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var visits = day.Visits.Where(v => v.Any).ToList();
        var ready = HaveReady(all, day);
        var title = 26.4f + 21 + 8;
        var tall = Pad + title + (visits.Count == 0 ? 32 : visits.Count * Row) + (ready.Count == 0 ? 0 : 12 + 30 + (ready.Count * 36)) + Pad - 6;
        CardGround(pen, width, tall);

        const string Back = "Today";
        var back = HeaderWords.Capital(all.Homes[0].Page.Clock.Today) is { Length: > 0 } word ? word : Back;
        var end = width - Pad - pen.Width(fonts.Medium, back);
        ImGui.SetCursorScreenPos(pen.At(end, Pad + 3));
        var returns = Widgets.LinkText(back);
#if TEST_COMMANDS
        Qa.TestHook.Press("gardens.day-back", ref returns);
#endif
        pen.Icon(FontAwesomeIcon.ArrowLeft, end - 11, Pad + 14, 11, Theme.Text);
        if (returns)
        {
            gardenDay = 0;
        }

        pen.Write(fonts.Heading, Pad, Pad, 26.4f, Theme.Pale, pen.Fit(fonts.Heading, [day.Title, day.Name], end - 24 - Pad));
        pen.Write(fonts.Note, Pad, Pad + 27, 18.9f, Theme.Muted, pen.Fit(fonts.Note, ["What to expect if everything is watered on time", "If everything is watered on time"], width - (2 * Pad)));
        var y = Pad + title;
        if (visits.Count == 0)
        {
            Widgets.Rule(pen.At(Pad, y), (width - (2 * Pad)) * scale);
            pen.Write(fonts.Body, Pad, y + 8, 21, Theme.Text, "Nothing to do.");
            y += 32;
        }

        foreach (var visit in visits)
        {
            Widgets.Rule(pen.At(Pad, y), (width - (2 * Pad)) * scale);
            var (min, max) = (pen.At(Pad, y), pen.At(width - Pad, y + Row));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##visit-{visit.Home.Id}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"gardens.visit.{HomeText.Name(visit.Home)}", ref clicked, visit.Jobs);
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.LightRow(min, max);
            }

            Widgets.Outline(min, max, 6 * scale);
            DrawHomePicture(visit.Home, pen.At(Pad, y + ((Row - 29) / 2)), new Vector2(45, 29));
            var clock = all.Homes[0].Page.Clock;
            var x = Pad + 57;
            var to = pen.Right(fonts.Note, width - Pad, y + 6, 21, Theme.Muted, visit.By ? $"by {clock.Time(clock.Due(visit.At))}" : visit.At <= clock.Start(day.Day) ? string.Empty : $"from {clock.Time(visit.At)}") - 10;
            pen.Write(fonts.Strong, x, y + 6, 21, Theme.Text, pen.Fit(fonts.Strong, HomeText.Name(visit.Home), to - x));
            pen.Write(fonts.Note, x, y + 27, 18.9f, Theme.Muted, pen.Fit(fonts.Note, visit.Jobs, width - Pad - x));
            if (clicked)
            {
                OpenGarden(visit.Home);
            }

            y += Row;
        }

        if (ready.Count > 0)
        {
            y += 12;
            var missing = ready.Sum(r => Math.Max(0, r.Takes - r.Held));
            pen.Write(fonts.Stat, Pad, y, 22.5f, Theme.Pale, "Have ready");
            pen.Right(fonts.NoteStrong, width - Pad, y + 2, 18.9f, missing == 0 ? Theme.Good : Theme.Attention, missing == 0 ? "all in your bags" : $"{missing} missing");
            y += 30;
            foreach (var (item, takes, held) in ready)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(item), pen.At(Pad, y + 3), 28 * scale);
                var to = pen.Right(fonts.Note, width - Pad, y, 34, held < takes ? Theme.Attention : Theme.Muted, $"{takes} of {held}") - 12;
                pen.Write(fonts.Body, Pad + 39, y, 34, Theme.Text, pen.Fit(fonts.Body, plugin.Crops.Name(item), to - Pad - 39));
                if (OnRow(pen.At(Pad, y), pen.At(width - Pad, y + 34)))
                {
                    Widgets.Tooltip($"{plugin.Crops.Name(item)}: takes {takes}, and you have {held} by then");
                }

                y += 36;
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, tall + 12));
        if (day.Step > 0)
        {
            var words = $"Step {day.Step} of your plan can still change with what the harvest before it gives.";
            foreach (var line in pen.Wrap(fonts.Note, words, width - 4))
            {
                var here = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                here.Write(fonts.Note, 2, 0, 18.9f, Theme.Muted, line);
                ImGui.SetCursorScreenPos(here.At(0, 18.9f));
            }
        }

        ImGui.Dummy(new Vector2(1, 1));
    }

    /// <summary>The seeds and soils a day takes, and what's left of them in the player's bags after the days before it.</summary>
    private List<(uint Item, int Takes, int Held)> HaveReady(AllGardens all, GardenDate day)
    {
        Dictionary<uint, int> before = [];
        foreach (var item in all.Week.TakeWhile(d => d != day).SelectMany(d => d.Visits).SelectMany(v => v.Plants).SelectMany(p => new[] { p.Crop.Seed, p.Soil }))
        {
            before[item] = before.GetValueOrDefault(item) + 1;
        }

        return
        [
            .. day.Visits.SelectMany(v => v.Plants).SelectMany(p => new[] { (Item: p.Crop.Seed, Soil: 0), (Item: p.Soil, Soil: 1) })
                .GroupBy(p => p)
                .OrderBy(g => g.Key.Soil)
                .Select(g => (g.Key.Item, g.Count(), Math.Max(0, plugin.Gardener.Held(g.Key.Item) - before.GetValueOrDefault(g.Key.Item)))),
        ];
    }

    /// <summary>The next visits after today, with when they're due.</summary>
    private void DrawAfterThat(AllGardens all, float width)
    {
        const float Row = 36;
        var next = GardenWeek.After(all.Week, all.Stops, 4);
        if (next.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var clock = all.Homes[0].Page.Clock;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, "After that");
        var whens = next.Select(v => WhenOf(clock, v)).ToList();
        var from = whens.Max(w => pen.Width(fonts.Note, w)) + 20;
        var y = 30f;
        for (var i = 0; i < next.Count; i++)
        {
            var visit = next[i];
            Widgets.Rule(pen.At(0, y), width * scale);
            var (min, max) = (pen.At(0, y), pen.At(width, y + Row));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##after-{i}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"gardens.after.{i + 1}", ref clicked, visit.Jobs);
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.LightRow(min, max);
                Widgets.Tooltip($"{HomeText.Name(visit.Home, brief: false)}: {char.ToLowerInvariant(visit.Jobs[0])}{visit.Jobs[1..]}");
            }

            Widgets.Outline(min, max, 6 * scale);
            pen.Write(fonts.Note, 0, y, Row, Theme.Muted, whens[i]);
            pen.Write(fonts.Body, from, y, Row, Theme.Text, pen.Fit(fonts.Body, AfterWords(visit), width - from));
            if (clicked)
            {
                OpenGarden(visit.Home);
            }

            y += Row;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    // What's ripe by the morning has no time of its own.
    private static string WhenOf(GardenClock clock, GardenVisit visit)
    {
        var (days, at) = (clock.Days(visit.At), clock.Due(visit.At));
        return HeaderWords.Capital(!visit.By && visit.At <= clock.Start(days) ? days == 1 ? "tomorrow" : clock.Day(days) : days <= 0 ? $"today, {clock.Time(at)}" : days == 1 ? clock.When(at) : clock.Brief(at));
    }

    private static string[] AfterWords(GardenVisit visit)
    {
        var name = HomeText.Name(visit.Home);
        return visit.Step > 0 ? [$"Plant step {visit.Step} in {name}", $"Plant in {name}"]
            : visit.Harvest == 0 && visit.Plants.Count == 0 ? [$"Water {name}"]
            : visit.Water == 0 ? [$"Harvest in {name}"]
            : [$"Water and harvest in {name}", $"Tend {name}"];
    }

    // The ground of a card at the pen's start.
    private static void CardGround(Lettering pen, float width, float tall) =>
        ImGui.GetWindowDrawList().AddRectFilled(pen.At(0, 0), pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 14 * ImGuiHelpers.GlobalScale);
}
