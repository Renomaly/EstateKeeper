using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// One plan (Renomaly approved the mock-ups, 2026-12-25): how far it is, what the last harvest changed, which patch grows
/// what and when, what's still missing, and how the next patch is planted.
/// </summary>
internal sealed partial class MainWindow
{
    private const string PlanMenu = "##plan-menu";

    // Shorter than the way to say it in full, for a bar's name.
    private const float PlanHeadTall = 62;

    private void DrawOnePlan(CrossUse use, CrossShares shares, DateTimeOffset now)
    {
        const float Gap = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var small = SmallWindow || width < CalendarFrom;
        var foot = small ? TendFoot : 58f;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (foot * scale);
        var place = shares.Plans.ToList().FindIndex(p => p.Use == use);
        if (place < 0)
        {
            return;
        }

        var progress = shares.Plans[place].Progress;
        var clock = new GardenClock(now, TimeZoneInfo.Local);

        // Seeds it crosses itself aren't to be bought, so they aren't among its materials.
        var own = use.Route.Keys.Select(c => Crops.Find(c)?.Seed).ToHashSet();
        var needs = shares.Kept.Where(k => k.Plans[place].Takes > 0 && !own.Contains(k.Item)).Select(k => (k.Item, k.Plans[place].Kept, k.Plans[place].Takes)).ToList();
        var missing = needs.Sum(n => n.Takes - n.Kept);
        DrawScroll("##plan", bottom, () =>
        {
            DrawGardenActionsHere();
            if (shares.Plans.Count > 1)
            {
                if (Widgets.BackLink("All plans"))
                {
                    openPlan = null;
                }

                Space(8);
            }

            DrawPlanHead(use, progress, clock, width);
            DrawPlanNews(use, clock, width);
            var calendar = CrossCalendar.Of([(use, progress)], [.. plugin.CrossPlans.Homes], now, past: width >= CalendarFrom || use.DoneAt is not null);
            if (calendar.Lanes.Count > 0)
            {
                Space(16);
                if (width >= CalendarFrom)
                {
                    DrawPlanCalendar(calendar, shares, width, now, all: false);
                }
                else
                {
                    DrawPlanSteps(calendar, clock, width, done: use.DoneAt is not null);
                }
            }

            if (use.DoneAt is null)
            {
                Space(20);
                DrawPlanBelow();
            }

            Space(16);
        });
        DrawOnePlanFoot(use, needs, missing, foot, small, now);

        void DrawPlanBelow()
        {
            var next = progress.Next ?? (progress.Later is [var later, ..] ? later : progress.Growing is [var grows, ..] ? grows : null);
            var across = width >= 1000 ? 3 : width >= 620 ? 2 : 1;
            var at = ImGui.GetCursorScreenPos();
            var wide = (width - ((across - 1) * Gap)) / across;
            DrawPlanNeeds(needs, missing, wide);
            var low = ImGui.GetCursorScreenPos().Y;
            if (next is null || progress.PlanterOf(next) is not { } planter)
            {
                return;
            }

            if (across > 1)
            {
                ImGui.SetCursorScreenPos(at + new Vector2((wide + Gap) * scale, 0));
                ImGui.BeginGroup();
            }
            else
            {
                Space(20);
            }

            DrawNextPatch(use, progress, next, planter, clock, wide);
            if (across > 2)
            {
                ImGui.EndGroup();
                low = Math.Max(low, ImGui.GetItemRectMax().Y);
                ImGui.SetCursorScreenPos(at + new Vector2(2 * (wide + Gap) * scale, 0));
                ImGui.BeginGroup();
            }
            else
            {
                Space(20);
            }

            DrawCanGive(use, next, planter, wide);
            if (across > 1)
            {
                ImGui.EndGroup();
                low = Math.Max(low, ImGui.GetItemRectMax().Y);
                ImGui.SetCursorScreenPos(at with { Y = low });
            }
        }
    }

    /// <summary>What it's for and how far it is, with how much of it is there already.</summary>
    private void DrawPlanHead(CrossUse use, CrossProgress progress, GardenClock clock, float width)
    {
        const float Between = 26;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var small = width < 620;
        var picture = small ? 46f : 60f;
        var target = Crops.Find(use.Target);
        Widgets.PiecePicture(target is null ? 0 : plugin.Crops.Icon(target), pen.At(0, 1), picture * scale);
        var from = picture + 17;

        // When it's done, at the right.
        var (when, ink) = PlanDates(use, progress, clock);
        const string Label = "Estimated completion";
        var dated = use is { DoneAt: null, Paused: false, Late: not null };
        var side = Math.Max(dated ? pen.Width(fonts.Note, Label) : 0, pen.Width(small ? fonts.Stat : fonts.Heading, when));
        if (dated)
        {
            pen.Right(fonts.Note, width, small ? 2 : 6, 18.9f, Theme.Muted, small ? "Estimated" : Label);
            side = small ? Math.Max(pen.Width(fonts.Note, "Estimated"), pen.Width(fonts.Stat, when)) : side;
        }

        pen.Right(small ? fonts.Stat : fonts.Heading, width, dated ? (small ? 21 : 26) : 8, small ? 22.5f : 30, ink, when);
        var end = width - side - Between;

        // Its name, and how far it is beside it or under it.
        var title = pen.Fit(small ? fonts.Stat : fonts.Heading, CrossPage.TitleOf(use, plugin.Crops.Names), end - from);
        var stands = CrossPage.Now(use, progress, clock);
        var tone = use.Asks is null ? Theme.Muted : Theme.Attention;
        var after = pen.Write(small ? fonts.Stat : fonts.Heading, from, 0, small ? 24 : 30, Theme.Pale, title) + 13;
        var beside = !small && after + pen.Width(fonts.Body, stands) <= end;
        if (beside)
        {
            pen.Stand(fonts.Body, after, pen.Foot(fonts.Heading, 30), tone, stands);
        }
        else
        {
            pen.Write(fonts.Note, from, small ? 25 : 30, 18.9f, tone, pen.Fit(fonts.Note, stands, end - from));
        }

        // How much of what's wanted is there.
        var counts = CrossPage.Counts(use, progress, target is null ? 0 : plugin.CrossPlans.Owned(target.Seed));
        var (left, top) = small ? (0f, picture + 10) : (from, beside ? 33f : 52f);
        var bars = Math.Min(3, counts.Count);
        var room = small ? width : end - from;
        var bar = Math.Min(210, (room - ((bars - 1) * Between)) / bars);
        for (var i = 0; i < bars; i++)
        {
            var (what, count, of) = counts[i];
            var x = left + (i * (bar + Between));
            var number = $"{Figure(count)} of {Figure(of)}";
            var ends = pen.Right(fonts.NoteStrong, x + bar, top, 18.9f, Theme.Text, number) - 6;
            pen.Write(fonts.Note, x, top, 18.9f, Theme.Text, pen.Fit(fonts.Note, what, ends - x));
            draw.AddRectFilled(pen.At(x, top + 23), pen.At(x + bar, top + 29), ImGui.GetColorU32(Theme.Surface), 3 * scale);
            if (count > 0)
            {
                draw.AddRectFilled(pen.At(x, top + 23), pen.At(x + Math.Max(6, bar * count / Math.Max(1, of)), top + 29), ImGui.GetColorU32(Theme.Good), 3 * scale);
            }
        }

        ImGui.Dummy(new Vector2(width, Math.Max(top + 29, PlanHeadTall)) * scale);
    }

    /// <summary>What the last harvest changed, or what the plan asks for before it goes on.</summary>
    private void DrawPlanNews(CrossUse use, GardenClock clock, float width)
    {
        const float Pad = 13, Sign = 34, Cross = 26;
        var asks = use.Asks is not null;
        if (use.DoneAt is not null || (!asks && use.News is null or { Seen: true }))
        {
            return;
        }

        Space(14);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var (title, line) = asks
            ? ("This plan needs your OK", $"{GoalWords.Listed([.. PlanAsks(use, clock).Where(a => a.Tone == Tone.Attention).Select((a, n) => n == 0 ? a.Title : $"{char.ToLowerInvariant(a.Title[0])}{a.Title[1..]}")])}. Until then nothing new is planted.")
            : CrossPage.News(use, NameOfHome, plugin.Crops.Names, clock);
        var link = asks ? "Review" : "What changed";
        var linkWide = Widgets.LinkWidth(link) / scale;
        var end = width - Pad - linkWide - (asks ? 0 : Cross + 4);
        var beside = end - Pad - Sign >= 240;
        var room = beside ? width - (2 * Pad) - Sign : width - (2 * Pad) - Sign;
        var lines = pen.Wrap(fonts.Note, line, beside ? end - 14 - Pad - Sign > 420 ? end - 14 - Pad - Sign : room : room);
        var tall = (2 * Pad) - 4 + 21 + (lines.Count * 18.9f) + (beside ? 0 : 26);
        draw.AddRectFilled(pen.At(0, 0), pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 14 * scale);
        pen.Icon(asks ? FontAwesomeIcon.HandPaper : FontAwesomeIcon.SyncAlt, Pad + 11, Pad + 9, 15, asks ? Theme.Attention : Theme.Pending);
        pen.Write(fonts.Strong, Pad + Sign, Pad - 2, 21, Theme.Text, title);
        var y = Pad + 19;
        foreach (var words in lines)
        {
            pen.Write(fonts.Note, Pad + Sign, y, 18.9f, Theme.Muted, words);
            y += 18.9f;
        }

        using (Theme.OnPanel())
        {
            ImGui.SetCursorScreenPos(beside ? pen.At(end, Pad - 2) : pen.At(Pad + Sign, y + 4));
            var clicked = Widgets.LinkText($"{link}##plan-news");
#if TEST_COMMANDS
            Qa.TestHook.Press("plan.news", ref clicked);
#endif
            if (clicked)
            {
                AskPlan(asks ? PlanOk : PlanChanged, use);
            }

            if (!asks)
            {
                using var low = new Widgets.Buttons(Cross);
                ImGui.SetCursorScreenPos(pen.At(width - Pad - Cross + 5, Pad - 5));
                if (Widgets.IconButton("##plan-news-close", FontAwesomeIcon.Times))
                {
                    use.News!.Seen = true;
                    plugin.Store.Save();
                }
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    private string? NameOfHome(Guid id) => plugin.CrossPlans.Homes.FirstOrDefault(h => h.Id == id) is { } home ? HomeText.Name(home) : null;

    private IReadOnlyList<TendDeed> PlanAsks(CrossUse use, GardenClock clock) => CrossPage.Asks(use, NameOfHome, plugin.Crops.Names, plugin.Crops.Name, clock, BehindOf(use, clock));

    // How much later than expected a plan goes on by now.
    private TimeSpan BehindOf(CrossUse use, GardenClock clock) => new CrossProgress(use, plugin.CrossPlans.Homes, clock.Now).Behind;

    /// <summary>What grows and what comes next, line by line, where there's no room for a calendar.</summary>
    private void DrawPlanSteps(CrossCalendar calendar, GardenClock clock, float width, bool done)
    {
        const float Row = 50, Picture = 32;
        var most = done ? 12 : 5;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = CareHead(done ? "Harvests" : "Upcoming steps", width);
        var steps = calendar.Lanes.SelectMany(l => l.Spans.Where(s => done ? s.Kind == CrossSpanKind.Harvested : s.Kind is CrossSpanKind.Grows or CrossSpanKind.Next).Select(s => (Lane: l, Span: s))).OrderBy(s => s.Span.Kind).ThenBy(s => s.Span.From).ToList();
        for (var i = 0; i < Math.Min(most, steps.Count); i++)
        {
            var (lane, span) = steps[i];
            var planting = span.Plantings[0];
            var y = i * Row;
            if (i > 0)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
            }

            var crop = Crops.Find(planting.Gives);
            Widgets.PiecePicture(crop is null ? 0 : plugin.Crops.Icon(crop), pen.At(0, y + ((Row - Picture) / 2)), Picture * scale);
            var says = span.Kind == CrossSpanKind.Harvested ? planting.Got is null ? clock.ShortDate(span.To) : CrossCalendar.WordsOf(span, lane.Patch.Kind, plugin.Crops.Names, clock)[0] : span.Kind == CrossSpanKind.Grows ? CrossCalendar.WordsOf(span, lane.Patch.Kind, plugin.Crops.Names, clock)[0] : span.From <= clock.Now ? "Now" : clock.Days(span.From) < 7 ? clock.Shortest(span.From) : clock.ShortDate(span.From);
            var end = pen.Right(fonts.Strong, width, y, Row, span.Kind == CrossSpanKind.Next ? Theme.Pending : Theme.Text, says) - 12;
            const float From = Picture + 12;
            var name = crop is null ? "Crops" : planting.Grows ? $"{planting.BedsOf(lane.Patch.Kind)} {plugin.Crops.Names.Many(crop)}" : plugin.Crops.Name(crop.Seed);
            pen.Write(fonts.Strong, From, y + 5, 21, Theme.Text, pen.Fit(fonts.Strong, name, end - From));
            pen.Write(fonts.Note, From, y + 26, 18.9f, Theme.Muted, pen.Fit(fonts.Note, [$"Step {planting.Step} · {HomeText.Name(lane.Home)}", $"Step {planting.Step}"], end - From));
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, Math.Min(most, steps.Count) * Row) * scale);
        if (steps.Count > most)
        {
            Widgets.Rule(pen.At(0, most * Row), width * scale);
            pen.Write(fonts.Note, 0, most * Row, 32, Theme.Muted, $"{steps.Count - most} more after these");
            ImGui.Dummy(new Vector2(width, 32) * scale);
        }
    }

    /// <summary>The seeds and soils the plan still takes, where they come from, and how many the player has.</summary>
    private void DrawPlanNeeds(IReadOnlyList<(uint Item, int Kept, int Takes)> needs, int missing, float width)
    {
        const float Row = 46, Picture = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var after = pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, "Remaining materials") + 11;
        pen.Stand(fonts.Note, after, pen.Foot(fonts.Stat, 22.5f), Theme.Muted, pen.Fit(fonts.Note, missing == 0 ? "You have everything" : $"{Figure(missing)} to get", width - after));
        var y = 30f;
        if (needs.Count == 0)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            pen.Write(fonts.Note, 0, y, Row, Theme.Muted, "Everything it needs is planted.");
            y += Row;
        }

        foreach (var (item, kept, takes) in needs.OrderByDescending(n => n.Kept < n.Takes))
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            Widgets.PiecePicture(plugin.Crops.Icon(item), pen.At(0, y + ((Row - Picture) / 2)), Picture * scale);
            var done = kept >= takes;
            var end = pen.Right(fonts.Body, width, y, Row, done ? Theme.Good : Theme.Text, $"{Figure(kept)} of {Figure(takes)}") - 8;
            if (done)
            {
                pen.Icon(FontAwesomeIcon.Check, end - 5, y + (Row / 2), 11, Theme.Good);
                end -= 20;
            }

            const float From = Picture + 12;
            pen.Write(fonts.Strong, From, y + 4, 20, Theme.Text, pen.Fit(fonts.Strong, plugin.Crops.Name(item), end - From));
            var (icon, ways) = done ? (FontAwesomeIcon.Check, ["Owned"]) : SourceOf(plugin.CrossPlans.Offer(item, kept), item);
            if (!done)
            {
                pen.Icon(icon, From + 6, y + 33.5f, 11, Theme.Muted);
            }

            pen.Write(fonts.Note, From + (done ? 0 : 18), y + 24, 18.9f, Theme.Muted, pen.Fit(fonts.Note, [.. ways.Select(w => $"{char.ToUpperInvariant(w[0])}{w[1..]}")], end - From - (done ? 0 : 18)));
            y += Row;
        }

        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    /// <summary>How the next patch is planted: the crops by turns, in the order the beds are planted, and the soil of each.</summary>
    private void DrawNextPatch(CrossUse use, CrossProgress progress, CrossPlanting next, Planter planter, GardenClock clock, float width)
    {
        const float Between = 8, Tall = 72, Picture = 40, Dot = 5;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var home = progress.HomeOf(next) is { } at ? HomeText.Name(at) : "a patch";
        var grows = next.PlantedAt is not null;
        var from = next.From + progress.Behind;
        var waits = use.Paused || use.Asks is not null;
        var when = grows ? "Growing now" : progress.Next == next ? "Next: now" : $"Next: {clock.Date(from > clock.Now ? from : clock.Now)}";
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, waits && !grows ? [$"Next in {home}", "Next"] : [$"{when} in {home}", when], width));
        var (beds, across) = BedsOf(planter.Kind);
        var side = (width - ((across - 1) * Between)) / across;
        var y = 33f;
        var soils = new List<uint>();
        for (var i = 0; i < beds.Length; i++)
        {
            var (x, top) = (i % across * (side + Between), y + (i / across * (Tall + Between)));
            var middle = x + (side / 2);
            if (beds[i] == 0)
            {
                foreach (var (words, line) in new[] { ("Planted in", -20f), ("this order", 0f) })
                {
                    var fits = pen.Fit(fonts.Note, words, side);
                    pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, fits) / 2), top + (Tall / 2) + line, 18.9f, Theme.Muted, fits);
                }

                continue;
            }

            var (min, max) = (pen.At(x, top), pen.At(x + side, top + Tall));
            if (next.CropOf(beds[i]) is not { } crop)
            {
                DashedRect(draw, min, max, 12 * scale, ImGui.GetColorU32(Theme.Middle), scale);
                pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, "Free") / 2), top, Tall, Theme.Muted, "Free");
                continue;
            }

            var soil = next.SoilOf(beds[i]);
            if (!soils.Contains(soil))
            {
                soils.Add(soil);
            }

            draw.AddRectFilled(min, max, ImGui.GetColorU32(crop.Id == next.One ? Theme.Surface : Theme.Surface2), 12 * scale);
            Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(middle - (Picture / 2), top + ((Tall - Picture) / 2)), Picture * scale);
            draw.AddCircle(pen.At(x + 15, top + 15), 9.5f * scale, ImGui.GetColorU32(Theme.Text), 0, 1.25f * scale);
            var number = $"{beds[i]}";
            pen.Write(fonts.NoteStrong, x + 15 - (pen.Width(fonts.NoteStrong, number) / 2), top + 5.5f, 18.9f, Theme.Text, number);
            draw.AddCircleFilled(pen.At(x + side - 13, top + Tall - 13), Dot * scale, SoilInk(soil));
            if (OnRow(min, max))
            {
                Widgets.Tooltip($"Bed {beds[i]}: {plugin.Crops.Name(crop.Seed)}\n{plugin.Crops.Name(soil)}");
            }
        }

        y += (((beds.Length + across - 1) / across) * (Tall + Between)) - Between + 9;

        // Which dot is which soil.
        foreach (var soil in soils.OrderBy(s => s == Soils.Potting))
        {
            draw.AddCircleFilled(pen.At(Dot, y + 9.5f), Dot * scale, SoilInk(soil));
            var name = plugin.Crops.Name(soil);
            pen.Write(fonts.Note, 17, y, 18.9f, Theme.Muted, pen.Fit(fonts.Note, soil == Soils.Potting && !next.Grows ? [$"{name}, bed 1 has nothing to cross with yet", $"{name} for bed 1", name] : [name], width - 17));
            y += 20;
        }

        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    private static uint SoilInk(uint soil) => ImGui.GetColorU32(soil == Soils.Potting ? new Vector4(0.70f, 0.56f, 0.42f, 1) : new Vector4(0.91f, 0.64f, 0.38f, 1));

    /// <summary>What the next patch can give, with the player's own results.</summary>
    private void DrawCanGive(CrossUse use, CrossPlanting next, Planter planter, float width)
    {
        const float Row = 36;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = CareHead("What this patch can give", width);
        if (Crops.Find(next.Gives) is not { } gives)
        {
            return;
        }

        var pair = plugin.Crops.Crosses.For(next.Gives).FirstOrDefault(p => (p.One, p.Other) == (next.One, next.Other) || (p.One, p.Other) == (next.Other, next.One)) ?? use.Route.GetValueOrDefault(next.Gives);
        IReadOnlyList<(string Label, string Words)> rows = next.Grows || pair is null
            ? [(plugin.Crops.Names.Many(gives), $"{next.BedsOf(planter.Kind)}, one from each bed"), ("Grows for", CrossPage.Days(gives.Grows))]
            : CrossPage.CanGive(pair, gives, next.UpTo(planter.Kind), Soils.Best, plugin.Store.Data.Harvests, plugin.Crops.Names);
        for (var i = 0; i < rows.Count; i++)
        {
            if (i > 0)
            {
                Widgets.Rule(pen.At(0, i * Row), width * scale);
            }

            var (label, words) = rows[i];
            var wide = Math.Min(pen.Width(fonts.Body, words), width * 0.6f);
            var name = pen.Fit(fonts.Note, label, width - wide - 12);
            pen.Write(fonts.Note, 0, i * Row, Row, Theme.Muted, name);
            pen.Right(fonts.Body, width, i * Row, Row, Theme.Text, pen.Fit(fonts.Body, words, width * 0.6f));
            if (name != label && OnRow(pen.At(0, i * Row), pen.At(width, (i + 1) * Row)))
            {
                Widgets.Tooltip($"{label}: {words}");
            }
        }

        ImGui.Dummy(new Vector2(width, rows.Count * Row) * scale);
    }

    private void DrawOnePlanFoot(CrossUse use, IReadOnlyList<(uint Item, int Kept, int Takes)> needs, int missing, float tall, bool small, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (use.DoneAt is not null)
        {
            DrawPlanFoot("plan", "This plan is completed, and its patches are free.", [new("remove", "Remove plan", () => StopPlan(use, now), Main: true)], tall, small);
            return;
        }

        List<WindowFrame.Button> buttons = [];
        if (missing > 0)
        {
            buttons.Add(ShopButton(ShopListOf(use), [.. needs.Where(n => n.Kept < n.Takes).Select(n => (n.Item, n.Takes))], missing, small));
        }

        buttons.Add(new("pause", use.Paused ? small ? "Resume" : "Resume plan" : small ? "Pause" : "Pause plan", () => TurnPlan(use, now), use.Paused ? "Plants its next steps again." : "Its crops are still watered and harvested, but nothing new is planted.", use.Paused ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, Main: use.Paused && missing == 0));
        var says = use.Paused ? "Paused: crops are still watered and harvested, but nothing new is planted."
            : small ? string.Empty : $"{TendPage.Press} plants each step when its patch is free.";
        DrawPlanFoot("plan", says, buttons, tall, small, (pen, end) =>
        {
            var side = small ? 28f : 36f;
            using var low = new Widgets.Buttons(side);
            using var stands = Theme.OnPanel();
            ImGui.SetCursorScreenPos(pen.At(end - side, (tall - side) / 2));
            var clicked = Widgets.IconButton("##plan-more", FontAwesomeIcon.EllipsisH, filled: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("plan.more", ref clicked);
#endif
            if (clicked)
            {
                ImGui.OpenPopup(PlanMenu);
            }

            using (var menu = Widgets.Popup(PlanMenu))
            {
                if (menu)
                {
                    if (ImGui.Selectable("Plan limits"))
                    {
                        AskPlan(PlanLimits, use);
                    }

                    if (ImGui.Selectable("Stop plan"))
                    {
                        StopPlan(use, now);
                    }
                }
            }

            return end - side - 10;
        });
    }

    private string ShopListOf(CrossUse use) => $"{(Crops.Find(use.Target) is { } crop ? plugin.Crops.Name(crop) : "Growing")} plan";
}
