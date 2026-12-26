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
/// What's behind "View details" on a plan's page (Renomaly approved the mock-ups, 2026-12-26): which patch grows what and
/// when, everything it still takes, and how the next patch is planted and what it can give.
/// </summary>
internal sealed partial class MainWindow
{
    private void DrawPlanSchedule(CrossUse use, CrossProgress progress, CrossShares shares, GardenClock clock, float width)
    {
        var calendar = CrossCalendar.Of([(use, progress)], [.. plugin.CrossPlans.Homes], clock.Now, past: width >= CalendarFrom || use.DoneAt is not null);
        if (calendar.Lanes.Count == 0)
        {
            return;
        }

        if (width >= CalendarFrom)
        {
            DrawPlanCalendar(calendar, shares, width, clock.Now, all: false);
        }
        else
        {
            DrawPlanSteps(calendar, clock, width, done: use.DoneAt is not null);
        }
    }

    private void DrawPlanDetails(CrossUse use, CrossProgress progress, CrossShares shares, int place, GardenClock clock, float width)
    {
        const float Gap = 34;
        var scale = ImGuiHelpers.GlobalScale;

        // Seeds it crosses itself aren't among its materials, apart from those it buys to start with.
        var own = use.Strategy.Crosses.Keys.Select(c => Crops.Find(c)?.Seed).ToHashSet();
        var needs = shares.For(use).Select(g => (g.Item, Kept: g.Need - g.Missing, Takes: g.Need)).ToList();
        needs.AddRange(shares.Kept.Where(k => k.Plans[place].Takes > 0 && !own.Contains(k.Item) && !needs.Exists(n => n.Item == k.Item)).Select(k => (k.Item, k.Plans[place].Kept, k.Plans[place].Takes)));
        DrawPlanSchedule(use, progress, shares, clock, width);
        Space(20);
        var next = progress.Next ?? (progress.Later is [var later, ..] ? later : progress.Growing is [var grows, ..] ? grows : null);
        var across = width >= 1000 ? 3 : width >= 620 ? 2 : 1;
        var at = ImGui.GetCursorScreenPos();
        var wide = (width - ((across - 1) * Gap)) / across;
        DrawPlanNeeds("Remaining materials", ShopListOf(use), [.. needs.Select(n => (n.Item, n.Kept, n.Takes, plugin.CrossPlans.Offer(n.Item, n.Kept).For(use.Gathers)))], CrossPage.BuysLater(use, progress, plugin.Crops.Names), wide);
        var low = ImGui.GetCursorScreenPos().Y;
        if (next is null || progress.PlanterOf(next.Home, next.Patch) is not { } planter)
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

        DrawCanGive(use, next, wide);
        if (across > 1)
        {
            ImGui.EndGroup();
            low = Math.Max(low, ImGui.GetItemRectMax().Y);
            ImGui.SetCursorScreenPos(at with { Y = low });
        }
    }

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
            var says = span.Kind == CrossSpanKind.Harvested ? planting.Got is null ? clock.ShortDate(span.To) : CrossCalendar.WordsOf(span, plugin.Crops.Names, clock)[0] : span.Kind == CrossSpanKind.Grows ? CrossCalendar.WordsOf(span, plugin.Crops.Names, clock)[0] : span.From <= clock.Now ? "Now" : clock.Days(span.From) < 7 ? clock.Shortest(span.From) : clock.ShortDate(span.From);
            var end = pen.Right(fonts.Strong, width, y, Row, span.Kind == CrossSpanKind.Next ? Theme.Pending : Theme.Text, says) - 12;
            const float From = Picture + 12;
            var name = crop is null ? "Crops" : planting.Grows ? $"{planting.UpTo} {plugin.Crops.Names.Many(crop)}" : plugin.Crops.Name(crop.Seed);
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
    /// <param name="title">What it's called.</param>
    /// <param name="list">The shopping list that all of it can go on, or null.</param>
    /// <param name="needs">What it takes, how many are there for it, and what one costs.</param>
    /// <param name="later">What's only bought later, or nothing.</param>
    private void DrawPlanNeeds(string title, string? list, IReadOnlyList<(uint Item, int Kept, int Takes, SeedOffer Offer)> needs, string later, float width)
    {
        const float Row = 46, Picture = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var missing = needs.Sum(n => n.Takes - n.Kept);
        var buys = needs.Where(n => n.Kept < n.Takes && !n.Offer.Gathers).ToList();
        var end = width;
        if (list is not null && buys.Count > 0)
        {
            const string All = "Add all to Shopping";
            end -= Widgets.LinkWidth(All) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, 2));
            var clicked = Widgets.LinkText($"{All}##plan-shop-all", "Puts the seeds and soils you don't have for the whole plan on a shopping list of their own.", quiet: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("plan.shop-all", ref clicked);
#endif
            if (clicked)
            {
                ShopFor(list, [.. buys.Select(n => (n.Item, n.Takes))]);
            }

            end -= 12;
        }

        var after = pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, title, end)) + 11;
        var says = missing == 0 ? "You have everything" : $"{Figure(missing)} to get";
        if (after + pen.Width(fonts.Note, says) <= end)
        {
            pen.Stand(fonts.Note, after, pen.Foot(fonts.Stat, 22.5f), Theme.Muted, says);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        var y = 30f;
        if (needs.Count == 0)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            pen.Write(fonts.Note, 0, y, Row, Theme.Muted, "Everything it needs is planted.");
            y += Row;
        }

        foreach (var (item, kept, takes, offer) in needs.OrderByDescending(n => n.Kept < n.Takes))
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            Widgets.PiecePicture(plugin.Crops.Icon(item), pen.At(0, y + ((Row - Picture) / 2)), Picture * scale);
            var done = kept >= takes;
            end = pen.Right(fonts.Body, width, y, Row, done ? Theme.Good : Theme.Text, $"{Figure(kept)} of {Figure(takes)}") - 8;
            if (done)
            {
                pen.Icon(FontAwesomeIcon.Check, end - 5, y + (Row / 2), 11, Theme.Good);
                end -= 20;
            }

            const float From = Picture + 12;
            pen.Write(fonts.Strong, From, y + 4, 20, Theme.Text, pen.Fit(fonts.Strong, plugin.Crops.Name(item), end - From));
            var (icon, ways) = done ? (FontAwesomeIcon.Check, ["Owned"]) : SourceOf(offer, item);
            if (!done)
            {
                pen.Icon(icon, From + 6, y + 33.5f, 11, Theme.Muted);
            }

            pen.Write(fonts.Note, From + (done ? 0 : 18), y + 24, 18.9f, Theme.Muted, pen.Fit(fonts.Note, [.. ways.Select(w => $"{char.ToUpperInvariant(w[0])}{w[1..]}")], end - From - (done ? 0 : 18)));
            y += Row;
        }

        if (later.Length > 0)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            y += 8;
            foreach (var line in pen.Wrap(fonts.Note, later, width))
            {
                pen.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, line);
                y += 18.9f;
            }
        }

        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    /// <summary>How the next patch is planted: the crops by turns, in the order the beds are planted, and the soil of each.</summary>
    private void DrawNextPatch(CrossUse use, CrossProgress progress, CrossSowing next, Planter planter, GardenClock clock, float width)
    {
        const float Between = 8, Tall = 72, Picture = 40, Dot = 5;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var home = progress.HomeOf(next.Home) is { } at ? HomeText.Name(at) : "a patch";
        var grows = next.PlantedAt is not null;
        var from = next.From + progress.Behind;
        var waits = use.Paused || use.Asks is not null || use.Fork is { Stops: true } && next.Gives == use.Fork.Gives;
        var when = grows ? "Growing now" : progress.Next is { } turn && turn.Parts[0] == next.Parts[0] ? "Next: now" : $"Next: {clock.Date(from > clock.Now ? from : clock.Now)}";
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, waits && !grows ? [$"Next in {home}", "Next"] : [$"{when} in {home}", when], width));
        var (beds, across) = BedsOf(planter.Kind);
        var side = (width - ((across - 1) * Between)) / across;
        var y = 33f;
        var soils = new List<uint>();

        // The place of each bed in the order they're planted in, and what stands there already as a partner.
        var order = next.Order(planter.Kind);
        var places = order.Where(t => !t.Temporary).Select((t, n) => (t.Bed, Place: n + 1)).ToDictionary(t => t.Bed, t => t.Place);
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
            var stays = next.CropOf(beds[i]) is null && planter.Beds.Find(b => b.Number == beds[i]) is { Growing: { } stood } && (stood.Id == next.Pair.One || stood.Id == next.Pair.Other) ? stood : null;
            if ((next.CropOf(beds[i]) ?? stays) is not { } crop)
            {
                DashedRect(draw, min, max, 12 * scale, ImGui.GetColorU32(Theme.Middle), scale);
                pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, "Free") / 2), top, Tall, Theme.Muted, "Free");
                continue;
            }

            if (stays is not null)
            {
                // A partner that stands there already.
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale);
                Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(middle - (Picture / 2), top + 6), Picture * scale);
                pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, "Stays") / 2), top + 48, 18.9f, Theme.Muted, "Stays");
                if (OnRow(min, max))
                {
                    Widgets.Tooltip($"Bed {beds[i]}: {plugin.Crops.Name(crop)}\nStays, so that more seeds can cross with it.");
                }

                continue;
            }

            var soil = next.SoilOf(beds[i]);
            if (!soils.Contains(soil))
            {
                soils.Add(soil);
            }

            draw.AddRectFilled(min, max, ImGui.GetColorU32(crop.Id == next.Pair.One ? Theme.Surface : Theme.Surface2), 12 * scale);
            Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(middle - (Picture / 2), top + ((Tall - Picture) / 2)), Picture * scale);
            draw.AddCircle(pen.At(x + 15, top + 15), 9.5f * scale, ImGui.GetColorU32(Theme.Text), 0, 1.25f * scale);
            var number = $"{places.GetValueOrDefault(beds[i], i + 1)}";
            pen.Write(fonts.NoteStrong, x + 15 - (pen.Width(fonts.NoteStrong, number) / 2), top + 5.5f, 18.9f, Theme.Text, number);
            draw.AddCircleFilled(pen.At(x + side - 13, top + Tall - 13), Dot * scale, SoilInk(soil));
            if (OnRow(min, max))
            {
                Widgets.Tooltip($"Bed {beds[i]}: {plugin.Crops.Name(crop.Seed)}\n{plugin.Crops.Name(soil)}{(next.Temporary(beds[i]) ? "\nA temporary seed goes in first, and comes out once its neighbours are planted." : string.Empty)}");
            }
        }

        y += (((beds.Length + across - 1) / across) * (Tall + Between)) - Between + 9;

        // Which dot is which soil.
        foreach (var soil in soils.OrderBy(s => s == Soils.Potting))
        {
            draw.AddCircleFilled(pen.At(Dot, y + 9.5f), Dot * scale, SoilInk(soil));
            var name = plugin.Crops.Name(soil);
            pen.Write(fonts.Note, 17, y, 18.9f, Theme.Muted, pen.Fit(fonts.Note, soil == Soils.Potting && !next.Grows ? [$"{name}, where there's nothing to cross with yet", $"{name} for the first bed", name] : [name], width - 17));
            y += 20;
        }

        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    private static uint SoilInk(uint soil) => ImGui.GetColorU32(soil == Soils.Potting ? new Vector4(0.70f, 0.56f, 0.42f, 1) : new Vector4(0.91f, 0.64f, 0.38f, 1));

    /// <summary>What the next patch can give, with the player's own results.</summary>
    private void DrawCanGive(CrossUse use, CrossSowing next, float width)
    {
        const float Row = 36;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = CareHead("What this patch can give", width);
        if (Crops.Find(next.Gives) is not { } gives)
        {
            return;
        }

        var pair = use.Strategy.Crosses.GetValueOrDefault(next.Gives)?.Pair;
        IReadOnlyList<(string Label, string Words)> rows = next.Grows || pair is null
            ? [(plugin.Crops.Names.Many(gives), $"{next.UpTo}, {HeaderWords.Spelled(next.UpTo / Math.Max(1, next.Beds))} from each bed"), ("Grows for", CrossPage.Days(gives.Grows))]
            : CrossPage.CanGive(pair, gives, next.UpTo, Soils.Crossing(next.Parts[0].Soil) ?? Soils.Best, plugin.Store.Data.Harvests, plugin.Crops.Names);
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
}
