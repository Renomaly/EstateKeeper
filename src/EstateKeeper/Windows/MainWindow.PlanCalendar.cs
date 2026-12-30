using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>Which plan has which patch when (Renomaly approved the mock-ups, 2026-12-25), for one plan or for all of them.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Draws the calendar: a line for each patch, the days over them, and today.</summary>
    /// <param name="all">Whether it shows all plans, with their numbers and with the steps of each put together.</param>
    private void DrawPlanCalendar(CrossCalendar calendar, CrossShares shares, float width, DateTimeOffset now, bool all)
    {
        const float Head = 27, Between = 10, TickRoom = 92, Alone = 58;
        var tall = all ? 47f : 62f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        var plans = shares.Plans.Select(p => p.Use).ToList();
        var labels = calendar.Lanes.Select(l => LaneName(l)).ToList();
        var from = Math.Clamp(labels.SelectMany(l => new[] { pen.Width(fonts.Strong, l.Name), pen.Width(fonts.Note, l.Patch) }).DefaultIfEmpty(0).Max() + 16, 90, 176);
        var bottom = Head + (calendar.Lanes.Count * (tall + Between)) - Between + 6;
        var days = (calendar.To - calendar.From).TotalDays;
        float At(DateTimeOffset at) => from + (float)((at - calendar.From).TotalDays / days * (width - from));

        // The days and their lines stand behind everything. Today is written over a day that's too close to it.
        var today = At(now);
        var over = now > calendar.To;
        var todayWide = pen.Width(fonts.NoteStrong, "Today") + 20;
        var todayAt = Math.Clamp(today - (todayWide / 2), from, width - todayWide);
        foreach (var tick in calendar.Ticks(clock, (int)((width - from) / TickRoom)))
        {
            if (tick.Words == "Today")
            {
                continue;
            }

            var (x, wide) = (At(tick.At), pen.Width(fonts.Note, tick.Words));
            draw.AddLine(pen.At(x, Head - 3), pen.At(x, bottom), ImGui.GetColorU32(Theme.Border), Math.Max(1, scale));
            if (x + 5 + wide <= width && (over || x + 5 + wide < todayAt - 6 || x > todayAt + todayWide + 4))
            {
                pen.Write(fonts.Note, x + 5, 0, 22, Theme.Muted, tick.Words);
            }
        }

        if (!over)
        {
            draw.AddLine(pen.At(today, 20), pen.At(today, bottom), ImGui.GetColorU32(Theme.Plain), 2 * scale);
        }

        for (var i = 0; i < calendar.Lanes.Count; i++)
        {
            var lane = calendar.Lanes[i];
            var y = Head + (i * (tall + Between));
            var (name, patch) = labels[i];
            if (all && patch.Length == 0)
            {
                pen.Write(fonts.Strong, 0, y, tall, Theme.Text, pen.Fit(fonts.Strong, name, from - 12));
            }
            else
            {
                pen.Write(fonts.Strong, 0, y + (tall / 2) - 20, 21, Theme.Text, pen.Fit(fonts.Strong, name, from - 12));
                pen.Write(fonts.Note, 0, y + (tall / 2) + 1, 18.9f, Theme.Muted, pen.Fit(fonts.Note, patch, from - 12));
            }

            foreach (var span in CrossCalendar.Together(lane, TimeSpan.FromDays(Alone * days / (width - from)), whole: all))
            {
                var (left, right) = (At(span.From) + 1.5f, At(span.Until) - 1.5f);
                if (right - left >= 3)
                {
                    DrawPlanSpan(pen, span, lane, plans.IndexOf(span.Use), left, y, right - left, tall, clock, all);
                }
            }
        }

        if (!over)
        {
            draw.AddRectFilled(pen.At(todayAt, 0), pen.At(todayAt + todayWide, 22), ImGui.GetColorU32(Theme.Plain), 11 * scale);
            pen.Write(fonts.NoteStrong, todayAt + 10, 0, 22, Theme.OnAccent, "Today");
        }

        ImGui.Dummy(new Vector2(width, bottom) * scale);

        // Where a home has more patches with plans, each of them says which one it is.
        (string Name, string Patch) LaneName(CrossLane lane)
        {
            var kind = GardenPage.PatchName(lane.Patch.Kind);
            var many = lane.Home.Garden!.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1;
            return (HomeText.Name(lane.Home), many ? $"Patch {lane.Patch.Number}" : all ? string.Empty : kind);
        }
    }

    // One stretch: its number, the crop's picture and a few words, as far as there's room for them.
    private void DrawPlanSpan(Lettering pen, CrossSpan span, CrossLane lane, int place, float x, float y, float width, float tall, GardenClock clock, bool all)
    {
        const float Round = 10, Pad = 9;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var (min, max) = (pen.At(x, y), pen.At(x + width, y + tall));
        var round = Math.Min(Round, width / 2) * scale;
        var ink = all ? PlanInk(span.Use, place) : Theme.Pending;
        var hovered = OnRow(min, max);
        switch (span.Kind)
        {
            case CrossSpanKind.Harvested:
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), round);
                break;
            case CrossSpanKind.Grows:
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface2), round);
                draw.AddRect(min, max, ImGui.GetColorU32(all ? ink : Theme.Plain), round, ImDrawFlags.None, 2 * scale);
                break;
            case CrossSpanKind.Next:
                draw.AddRectFilled(min, max, ImGui.GetColorU32(hovered ? Theme.Surface : Theme.Background), round);
                draw.AddRect(min, max, ImGui.GetColorU32(ink), round, ImDrawFlags.None, 1.5f * scale);
                break;
            default:
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Background), round);
                DashedRect(draw, min, max, round, ImGui.GetColorU32(Theme.Muted), scale);
                break;
        }

        var says = CrossCalendar.WordsOf(span, plugin.Crops.Names, clock);
        var crop = span.Plantings.Count == 0 ? null : Crops.Find(span.Plantings[^1].Gives);
        var (font, words) = (span.Kind == CrossSpanKind.Grows ? fonts.NoteStrong : fonts.Note, span.Kind is CrossSpanKind.Harvested or CrossSpanKind.IfNeeded ? Theme.Muted : Theme.Text);
        var pad = width < 70 ? 4 : Pad;
        var room = width - (2 * pad);
        var fits = says.FirstOrDefault(s => pen.Width(font, s) <= room);
        var middle = x + (width / 2);
        if (all || crop is null)
        {
            // Beside each other. The number says the most, and then the words.
            const float Number = 22, Picture = 28, Space = 8;
            var number = all && width >= Number + 8 ? Number + Space : 0;
            var brief = says.FirstOrDefault(s => pen.Width(font, s) <= room - number);
            var picture = crop is not null && room - number - (brief is null ? 0 : pen.Width(font, brief)) >= Picture + Space ? Picture + Space : 0;
            var at = x + (number > 0 && brief is null && picture == 0 ? (width - Number) / 2 : crop is null && !all ? (width - pen.Width(font, brief ?? string.Empty)) / 2 : Math.Min(pad, (width - number) / 2));
            if (number > 0)
            {
                DrawPlanNumber(pen, at, y + (tall / 2), place, span.Kind == CrossSpanKind.IfNeeded ? Theme.Muted : ink);
                at += number;
            }

            if (picture > 0)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(crop!), pen.At(at, y + ((tall - Picture) / 2)), Picture * scale);
                at += picture;
            }

            if (brief is not null)
            {
                brief = says.First(s => pen.Width(font, s) <= x + width - pad - at + 0.5f || s == says[^1]);
                pen.Write(font, at, y, tall, words, pen.Fit(font, brief, x + width - 4 - at));
            }
        }
        else
        {
            // The picture over the words.
            var picture = Math.Min(30, width - 6);
            var top = fits is null ? y + ((tall - picture) / 2) : y + ((tall - picture - 20) / 2);
            if (picture >= 14)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(middle - (picture / 2), top), picture * scale);
            }

            if (fits is not null)
            {
                pen.Write(font, middle - (pen.Width(font, fits) / 2), top + picture + 1, 18.9f, words, fits);
            }
        }

        if (hovered)
        {
            Widgets.Tooltip(AboutSpan(span, lane, place, clock, all));
        }
    }

    private string AboutSpan(CrossSpan span, CrossLane lane, int place, GardenClock clock, bool all)
    {
        List<string> lines = [];
        var plan = CrossPage.TitleOf(span.Use, plugin.Crops.Names);
        if (all)
        {
            lines.Add($"Plan {place + 1}: {plan}");
        }

        if (span.Kind == CrossSpanKind.IfNeeded)
        {
            lines.Add($"Only if the harvests give less than average, up to {clock.Date(span.To)}");
            return string.Join('\n', lines);
        }

        foreach (var planting in span.Plantings.Take(6))
        {
            var name = Crops.Find(planting.Gives) is not { } gives ? "Crops" : planting.Grows ? plugin.Crops.Names.Many(gives) : plugin.Crops.Name(gives.Seed);
            var gave = planting.HarvestedAt is null ? null : planting.Got is { } got ? $"{got} of {planting.UpTo}" : "harvested";
            var most = planting.Grows ? $"{planting.UpTo}" : CrossPage.Likely(planting.Likely);
            lines.Add($"{(planting.Grows || span.Use.Keeps ? string.Empty : $"Step {planting.Step}: ")}{name}, {gave ?? most}");
        }

        if (span.Plantings.Count > 6)
        {
            lines.Add($"And {span.Plantings.Count - 6} more");
        }

        lines.Add(span.Kind switch
        {
            CrossSpanKind.Harvested => $"{clock.Dates(span.From, span.To)}",
            CrossSpanKind.Grows when span.Grows => ReadyWords(span, clock),
            _ => $"About {clock.Dates(span.From, span.To)}",
        });
        return string.Join('\n', lines);
    }

    // The two crops of a cross are often ready on different days.
    private static string ReadyWords(CrossSpan span, GardenClock clock)
    {
        var (first, last) = (clock.Ripe(span.First), clock.Ripe(span.To));
        return span.To <= clock.Now ? "Ready to harvest"
            : span.First <= clock.Now ? $"Ready to harvest, the rest {clock.When(last)}"
            : first == last ? $"Ready {clock.When(last)}"
            : $"Ready {clock.When(first)}, the rest {clock.When(last)}";
    }
}
