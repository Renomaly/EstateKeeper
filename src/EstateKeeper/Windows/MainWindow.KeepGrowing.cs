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
/// A growing plan without an end (Renomaly approved the mock-ups, 2026-12-26): how it's chosen under Create growing plan, and
/// its own page with what every week gave, what's in the ground and what each garden does.
/// </summary>
internal sealed partial class MainWindow
{
    private const float KeepRow = 47, KeepPicture = 35, HarvestsTall = 248;

    // How many the player has when the next plan pauses by itself, or null for what two months give, and whether it does at all.
    private int? growEnough;
    private bool growPauses = true;

    private int GrowEnoughOf(CrossFlow flow) => growEnough ?? KeepPage.Enough(flow.Weekly);

    /// <summary>A set number, or a steady supply.</summary>
    private void DrawGrowKind(CrossAim aim, float width)
    {
        const float Tall = 30;
        string[] kinds = ["Set number", "Keep growing"];
        var scale = ImGuiHelpers.GlobalScale;
        var font = plugin.Fonts.Note;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        using var low = new Widgets.Buttons(Tall);
        var which = aim.Keeps ? 1 : 0;
        if (Widgets.Segmented("grow-kind", kinds, ref which))
        {
            plugin.Configuration.CrossKeeps = which == 1;
            (growWay, growLimit, growEnough) = (null, null, null);
            plugin.SaveConfigurationSoon();
        }

        var after = (Widgets.SegmentSwitchWidth([.. kinds.Select(k => new Widgets.Segment(k))]) / scale) + 14;
        pen.Write(font, after, 0, Tall, Theme.Muted, pen.Fit(font, aim.Keeps ? ["Goes on until you stop it", "Until you stop it"] : ["Ends when you have them all", "Until you have them"], width - after));
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, Tall) * scale);
    }

    /// <summary>When the first harvest is, how many come after that and what each costs, what every garden does, and what it means for the player. Returns how tall it is.</summary>
    private float DrawKeepPlan(Lettering pen, CrossChoice choice, CrossWay way, CrossAim aim, float width, GardenClock clock)
    {
        var fonts = plugin.Fonts;
        var names = plugin.Crops.Names;
        var (from, end) = (GrowPad + 1, width - GrowPad);
        var (title, about) = KeepPage.Stands(choice, way);
        var y = DrawGrowFigures(pen, choice, way, title, about, KeepPage.Figures(way, clock), KeepPage.Why(choice, way, PriceOf(aim)), width);
        y = DrawGrowFed(pen, way, y, width) - 2;
        var jobs = KeepPage.Jobs(way, names);
        var pots = aim.Crops ? plugin.CrossPlans.Homes.Where(plugin.CrossPlans.Plants).Sum(h => h.Garden?.Planters.Count(p => p.Kind == PlanterKind.Flowerpot) ?? 0) : 0;
        if (jobs.Count > 0 || pots > 0)
        {
            y += 4;
            pen.Write(fonts.Stat, from, y, 22.5f, Theme.Pale, "What each garden does");
            y += 30;
            foreach (var job in jobs)
            {
                DrawKeepRow(pen, from, end, y, job.Crop, HomeText.Name(job.Home), HeaderWords.Counted(job.Beds, "bed"), job.Says);
                y += KeepRow;
            }

            if (pots > 0)
            {
                const float Switch = 38;
                using (Theme.OnPanel())
                {
                    ImGui.SetCursorScreenPos(pen.At(end - Switch, y + 13));
                    var on = plugin.Configuration.CrossPots;
                    var turned = Widgets.Toggle("##grow-pots", ref on);
#if TEST_COMMANDS
                    Qa.TestHook.Press("cross.pots", ref turned, on);
#endif
                    if (turned)
                    {
                        plugin.Configuration.CrossPots = !plugin.Configuration.CrossPots;
                        plugin.SaveConfigurationSoon();
                    }
                }

                DrawKeepRow(pen, from, end - Switch - 12, y, Crops.Find(aim.Target), "Flowerpots", $"{pots} in your homes", KeepPage.Pots(aim, names), ruled: Switch + 12);
                y += KeepRow;
            }

            y += 4;
        }

        List<(FontAwesomeIcon Icon, string Name, string Says)> rows = way.Dates!.Growths.All(g => g.Patch.Home is not null) ? [] : [(FontAwesomeIcon.Seedling, "Gardens", GrowPage.GardensOf(way))];
        rows.Add((FontAwesomeIcon.Tint, "Your part", GrowPage.PartOf(way, aim, names)));
        rows.Add((FontAwesomeIcon.ThumbsUp, WhyOf(choice, way), KeepPage.Why(choice, way, PriceOf(aim))));
        return DrawGrowRows(pen, rows, y, width);
    }

    // What one of what the player wants costs on the market board, or null when there's none.
    private long? PriceOf(CrossAim aim) => Crops.Find(aim.Target) is not { } crop ? null : aim.Crops ? plugin.CrossPlans.CropPrices.Of(crop.Item).ToBuy : plugin.CrossPlans.Offer(crop.Seed, 0).Price;

    /// <summary>One garden: its name with a word about it, and what it does beside that, or under its name where that's too narrow.</summary>
    /// <param name="ruled">How much further than its words the line over it goes.</param>
    private void DrawKeepRow(Lettering pen, float from, float end, float y, Crop? crop, string name, string under, IReadOnlyList<string> says, float ruled = 0)
    {
        const float Words = 150, Beside = 480;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        Widgets.Rule(pen.At(from, y), (end + ruled - from) * scale);
        Widgets.PiecePicture(crop is null ? 0 : plugin.Crops.Icon(crop), pen.At(from, y + ((KeepRow - KeepPicture) / 2)), KeepPicture * scale);
        var x = from + KeepPicture + 13;
        var beside = end + ruled - from >= Beside;
        var first = pen.Fit(fonts.Strong, name, (beside ? Words - 10 : end - x));
        pen.Write(fonts.Strong, x, y + 4.5f, 20, Theme.Text, first);
        var font = beside ? fonts.Body : fonts.Note;
        var at = beside ? x + Words : x;
        var fits = pen.Fit(font, says, end - at);
        if (beside)
        {
            pen.Write(fonts.Note, x, y + 24, 18.9f, Theme.Muted, pen.Fit(fonts.Note, under, Words - 10));
            pen.Write(font, at, y, KeepRow, Theme.Text, fits);
        }
        else
        {
            pen.Write(font, x, y + 24, 18.9f, Theme.Muted, fits);
        }

        if ((fits != says[0] || first != name) && OnRow(pen.At(from, y), pen.At(end, y + KeepRow)))
        {
            Widgets.Tooltip($"{name}\n{says[0]}");
        }
    }

    /// <summary>"When I have 20 Thavnairian Onions": whether a plan that keeps growing pauses by itself, and at how many.</summary>
    private void DrawEnough(string id, CrossAim aim, ref bool pauses, int enough, Action<int> set, Lettering pen, float x, float y, float room)
    {
        const string When = "When I have";
        var scale = ImGuiHelpers.GlobalScale;
        var font = plugin.Fonts.Body;
        ImGui.SetCursorScreenPos(pen.At(x, y));
        Widgets.Checkbox($"{When}##{id}-on", ref pauses);
        var after = x + (ImGui.GetItemRectSize().X / scale) + 10;
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!pauses))
        {
            ImGui.SetCursorScreenPos(pen.At(after, y + 1));
            var most = enough;
            if (Widgets.Stepper(id, ref most, 1, 999))
            {
                set(most);
            }
        }

        after += (Widgets.StepperWidth(enough) / scale) + 10;
        pen.Write(font, after, y + 1, 26, pauses ? Theme.Text : Theme.Muted, pen.Fit(font, [CrossPage.Thing(aim, plugin.Crops.Names), "of them"], x + room - after));
    }

    /// <summary>What the page of a plan that keeps growing shows besides its tasks and supplies.</summary>
    /// <param name="Next">When the next of what's wanted is harvested.</param>
    /// <param name="Growing">How many of them grow.</param>
    /// <param name="Weeks">What every week gave, and what's in the ground for the next ones.</param>
    /// <param name="Patches">What each patch grows, or what comes next there.</param>
    private sealed record KeepView(StatusText Next, int Growing, IReadOnlyList<KeepWeek> Weeks, IReadOnlyList<KeepPatch> Patches);

    private KeepView KeepViewOf(CrossUse use, CrossProgress progress, GardenClock clock) =>
        new(KeepPage.NextHarvest(use, progress, clock), KeepPage.Growing(use, progress), KeepPage.ByWeek(use, progress, clock), KeepPage.Patches(use, progress, plugin.Crops.Names, clock));

    /// <summary>What it keeps growing and how it goes, how many came in, grow and are likely each week, and when the next harvest is.</summary>
    private void DrawKeptHead(PlanView view, KeepView keep, GardenClock clock, float width)
    {
        const string Label = "Next harvest";
        const float Dot = 4.5f, Between = 26;
        var use = view.Use;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var (title, stands) = (CrossPage.TitleOf(use, plugin.Crops.Names), view.Says.Stands);
        var (when, tone) = use.DoneAt is { } over ? (clock.ShortDate(over), Tone.Plain) : (keep.Next.Words, keep.Next.Tone);
        var dated = use is { DoneAt: not null } or { Away: false };
        var ink = stands.Tone == Tone.Plain ? Theme.Muted : Theme.Of(stands.Tone);
        var pill = 25 + pen.Width(fonts.NoteStrong, stands.Words) + 11;
        var beside = 69 + 17 + pen.Width(fonts.Heading, title) + 15 + pill + (dated ? Between + Math.Max(pen.Width(fonts.Note, Label), pen.Width(fonts.Heading, when)) : 0);
        var small = width < 620 || beside > width;
        var picture = small ? 56f : 69f;
        Widgets.PiecePicture(Crops.Find(use.Target) is { } crop ? plugin.Crops.Icon(crop) : 0, pen.At(0, 0), picture * scale);
        var from = picture + (small ? 15 : 17);
        var line = 37f;
        if (small)
        {
            pen.Write(fonts.Stat, from, 2, 24, Theme.Pale, pen.Fit(fonts.Stat, title, width - from));
            pen.Icon(SignOf(use, stands.Tone), from + 6, 41, 10, ink);
            var after = pen.Write(fonts.NoteStrong, from + 18, 31, 18.9f, ink, stands.Words);
            if (dated && use.DoneAt is null && !(use.Rests && keep.Growing == 0))
            {
                after = pen.Write(fonts.Note, after, 31, 18.9f, Theme.Muted, pen.Fit(fonts.Note, [" · next harvest ", " · next "], width - after - pen.Width(fonts.NoteStrong, when)));
                pen.Write(fonts.NoteStrong, after, 31, 18.9f, Theme.Of(tone), pen.Fit(fonts.NoteStrong, when, width - after));
            }

            (from, line) = (0, picture + 11);
        }
        else
        {
            var end = width;
            if (use.DoneAt is not null)
            {
                end = pen.Right(fonts.Note, width, 3, 18.9f, Theme.Muted, when) - Between;
            }
            else if (dated)
            {
                pen.Right(fonts.Note, width, 3, 18.9f, Theme.Muted, Label);
                end = Math.Min(width - pen.Width(fonts.Note, Label), pen.Right(fonts.Heading, width, 24, 30, tone == Tone.Plain ? Theme.Muted : Theme.Of(tone), when)) - Between;
            }

            var after = pen.Write(fonts.Heading, from, 0, 30, Theme.Pale, pen.Fit(fonts.Heading, title, end - from - 15 - pill)) + 14;
            draw.AddRectFilled(pen.At(after, 4), pen.At(after + pill, 27), ImGui.GetColorU32(Theme.Surface2), 11.5f * scale);
            pen.Icon(SignOf(use, stands.Tone), after + 15, 15.5f, 10, ink);
            pen.Write(fonts.NoteStrong, after + 25, 4, 23, ink, stands.Words);
        }

        // A pace is one word more than its number, such as "2 to 3" and "a week".
        var pace = KeepPage.Pace(use.Weekly);
        var per = pace.LastIndexOf(" a ", StringComparison.Ordinal);
        List<(string Count, string[] Words, Vector4 Ink)> parts = [(Figure(use.Ready), [$"harvested since {clock.ShortDate(use.StartedAt)}", "harvested"], Theme.Good)];
        if (use.DoneAt is null)
        {
            parts.Add((Figure(keep.Growing), ["growing"], Theme.WithAlpha(Theme.Good, 0.5f)));
        }

        if (use is { DoneAt: null, Rests: false, Weekly: > 0 })
        {
            parts.Add((pace[..per], [pace[(per + 1)..]], Theme.Estimate));
        }

        var x = from;
        foreach (var (count, words, fill) in parts)
        {
            draw.AddCircleFilled(pen.At(x + Dot, line + 9.5f), Dot * scale, ImGui.GetColorU32(fill));
            x = pen.Write(fonts.NoteStrong, x + 15, line, 18.9f, Theme.Text, count) + 5;
            x = pen.Write(fonts.Note, x, line, 18.9f, Theme.Muted, small ? words[^1] : words[0]) + 19;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, Math.Max(picture, line + 18.9f)) * scale);
    }

    // A card's ground with its title and a word at its right end.
    private Lettering KeptCard(IReadOnlyList<string> title, IReadOnlyList<string> note, float width, float tall)
    {
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        CardGround(pen, width, tall);
        var after = pen.Write(fonts.Stat, TaskPad, 19, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, title, width - (2 * TaskPad))) + 12;
        pen.Right(fonts.Note, width - TaskPad, 19, 22.5f, Theme.Muted, pen.Fit(fonts.Note, note, width - TaskPad - after));
        return pen;
    }

    /// <summary>How many came in each week, and how many are in the ground for the next ones.</summary>
    private void DrawHarvests(CrossUse use, KeepView keep, float width, float tall)
    {
        const float Widest = 38, Label = 40;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = KeptCard(["Harvests"], ["Each week, and what's growing", "Each week"], width, tall);
        var room = width - (2 * TaskPad);
        var step = room / keep.Weeks.Count;
        var wide = Math.Min(Widest, step - 8);
        var (top, foot) = (TaskHead + 22f, tall - 40f);
        var most = keep.Weeks.Max(w => w.Harvested + w.Growing);
        if (most == 0)
        {
            // Nothing to see yet, so it says when there will be.
            const string None = "Nothing is harvested yet";
            var says = use.Rests ? string.Empty : $"The first harvest is likely {keep.Next.Words}.";
            var middle = (top + foot) / 2;
            pen.Write(fonts.Strong, (width - pen.Width(fonts.Strong, None)) / 2, middle - 22, 21, Theme.Text, None);
            pen.Write(fonts.Note, (width - pen.Width(fonts.Note, says)) / 2, middle, 18.9f, Theme.Muted, says);
        }

        Widgets.Rule(pen.At(TaskPad, foot), room * scale);
        var each = (foot - top) / Math.Max(most, 1);
        for (var i = 0; i < keep.Weeks.Count; i++)
        {
            var (week, harvested, growing, later) = keep.Weeks[i];
            var middle = TaskPad + (step * (i + 0.5f));
            var (left, right) = (middle - (wide / 2), middle + (wide / 2));
            var y = foot - (each * harvested);
            var round = 4 * scale;
            if (harvested > 0)
            {
                draw.AddRectFilled(pen.At(left, y), pen.At(right, foot), ImGui.GetColorU32(Theme.Good), round, growing > 0 ? ImDrawFlags.RoundCornersNone : ImDrawFlags.RoundCornersTop);
            }

            if (growing > 0)
            {
                var (min, max) = (pen.At(left, y - (each * growing)), pen.At(right, y));
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.WithAlpha(Theme.Good, 0.28f)), round, ImDrawFlags.RoundCornersTop);
                draw.AddRect(min, max, ImGui.GetColorU32(Theme.WithAlpha(Theme.Good, 0.7f)), round, ImDrawFlags.RoundCornersTop, 1.25f * scale);
                y -= each * growing;
            }

            if (most > 0 && !later)
            {
                var says = Figure(harvested + growing);
                pen.Write(fonts.NoteStrong, middle - (pen.Width(fonts.NoteStrong, says) / 2), y - 21, 18.9f, harvested + growing == 0 ? Theme.Muted : Theme.Text, says);
            }

            if (step >= Label || i % 2 == 0)
            {
                pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, week) / 2), foot + 5, 18.9f, Theme.Muted, week);
            }

            if ((harvested > 0 || growing > 0) && OnRow(pen.At(middle - (step / 2), top), pen.At(middle + (step / 2), tall - 12)))
            {
                var parts = new[] { harvested > 0 ? $"{Figure(harvested)} harvested" : string.Empty, growing > 0 ? $"{Figure(growing)} growing" : string.Empty };
                Widgets.Tooltip($"Week from {week}\n{string.Join(", ", parts.Where(p => p.Length > 0))}");
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    private static float KeptPatchesTall(KeepView keep) => TaskHead + (Math.Max(1, keep.Patches.Count) * KeepRow) + 4;

    /// <summary>What each patch grows and when that's ready, or what's planted there next.</summary>
    private void DrawKeptPatches(KeepView keep, float width, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = KeptCard(["Gardens"], ["ready"], width, tall);
        var (y, end) = (TaskHead, width - TaskPad);
        foreach (var (name, crop, says, when) in keep.Patches)
        {
            Widgets.Rule(pen.At(TaskPad, y), (end - TaskPad) * scale);
            if (crop is null)
            {
                pen.Icon(FontAwesomeIcon.Seedling, TaskPad + (KeepPicture / 2), y + (KeepRow / 2), 14, Theme.Muted);
            }
            else
            {
                Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(TaskPad, y + ((KeepRow - KeepPicture) / 2)), KeepPicture * scale);
            }

            var from = TaskPad + KeepPicture + 13;
            var to = when.Words.Length == 0 ? end : pen.Right(fonts.NoteStrong, end, y, KeepRow, when.Tone == Tone.Plain ? Theme.Muted : Theme.Of(when.Tone), when.Words) - 12;
            var (first, second) = (pen.Fit(fonts.Strong, name, to - from), pen.Fit(fonts.Note, says, to - from));
            pen.Write(fonts.Strong, from, y + 4.5f, 20, crop is null ? Theme.Muted : Theme.Text, first);
            pen.Write(fonts.Note, from, y + 24, 18.9f, Theme.Muted, second);
            if ((first != name || second != says) && OnRow(pen.At(TaskPad, y), pen.At(end, y + KeepRow)))
            {
                Widgets.Tooltip($"{name}\n{says}");
            }

            y += KeepRow;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }
}
