using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// Create growing plan (Renomaly approved the mock-ups, 2026-12-25: "That's the experience I want to build around"): the
/// player says what they want and reads one plan. The other ways, and how it gets there, are folded.
/// </summary>
internal sealed partial class MainWindow
{
    private const string CropChoice = "##cross-crop";
    private const int GrowAgainMs = 1_000, ChocoboOnions = 10, OnionCrop = 50;

    // What the ways were worked out from, and what is worked out now, beside the game.
    private bool growOthers, growDetails;
    private (string For, CrossAim Aim, CrossFed Ways)? grown;
    private (string For, CrossAim Aim, Task<CrossFed> Work)? growing;
    private long growLookedAt = long.MinValue;

    // The way the player picked, or null for the recommended one.
    private CrossWayKind? growWay;
    private string crossSearch = string.Empty;

    // Whether something has changed since the shown ways were worked out, such as a bed or a price, and new ones are on their way.
    private bool GrowsAnew => growing is { } now && grown is { } last && now.For != last.For;

    private static HeaderWords GrowNewWords => new("Create growing plan", "Choose a crop and how to grow it", "Choose a crop");

    /// <summary>
    /// Gets what the player wants to grow: what they chose last, or the first crop that can be crossed. It may be any crop
    /// that grows in a garden patch. The seeds alone only come of a cross.
    /// </summary>
    private CrossAim GrowAim
    {
        get
        {
            var crosses = plugin.Crops.Crosses;
            var chosen = plugin.Configuration.CrossTarget;
            var target = Crops.Find(chosen) is { PotOnly: false } ? chosen : crosses.Crossed.First();
            var crops = !plugin.Configuration.CrossSeedsOnly || crosses.For(target).Count == 0;
            return plugin.Configuration.CrossKeeps ? new(target, 0, crops) { Keeps = true }
                : new(target, Math.Clamp(plugin.Configuration.CrossWanted, 1, CrossAim.MostOf(Crops.Find(target)!, crops)), crops);
        }
    }

    /// <summary>
    /// Opens Create growing plan with a completed plan's goal. How to grow it is worked out anew from today's prices and
    /// supplies, and nothing starts before the player has seen it (specification approved by Renomaly, 2026-12-26).
    /// </summary>
    private void RepeatPlan(CrossUse use, DateTimeOffset now)
    {
        var aim = plugin.CrossPlans.Again(use, now);
        (plugin.Configuration.CrossTarget, plugin.Configuration.CrossSeedsOnly, plugin.Configuration.CrossKeeps) = (aim.Target, !aim.Crops, aim.Keeps);
        if (aim.Keeps)
        {
            plugin.Configuration.CrossPots = use.Pots;
            (growEnough, growPauses) = (use.Enough > 0 ? use.Enough : null, use.Enough > 0);
        }
        else
        {
            plugin.Configuration.CrossWanted = aim.Wanted;
        }

        (plugin.Configuration.CrossGathers, plugin.Configuration.CrossGathersForMe, plugin.Configuration.CrossFeeds) = (use.Gathers, use.GathersForMe, use.Feeds);
        (growWay, growLimit) = (null, null);
        plugin.SaveConfigurationSoon();
        OpenPage(MainTab.GrowNew);
    }

    /// <summary>Gets the ways to what's wanted, or null while they're worked out. That takes a moment, so it's done beside the game.</summary>
    private CrossChoice? GrowWays(GrowWish wish, DateTimeOffset now)
    {
        var aim = wish.Aim;
        if (growing is { Work.IsCompleted: true } ready)
        {
            growing = null;
            if (ready.Work.IsCompletedSuccessfully)
            {
                grown = (ready.For, ready.Aim, ready.Work.Result);
            }
            else
            {
                Plugin.Log.Warning(ready.Work.Exception!, "Couldn't work out how to grow a crop");
            }
        }

        var ticks = Environment.TickCount64;
        var known = grown is { } last && last.Aim == aim ? GrowFed(last.Ways, wish.Feeds) : null;
        if (growing is not null || (known is not null && ticks - growLookedAt < GrowAgainMs))
        {
            return known;
        }

        growLookedAt = ticks;
        var (from, ways) = plugin.CrossPlans.Ask(wish, now);
        if (grown is { } same && same.Aim == aim && same.For == from)
        {
            return known;
        }

        growing = (from, aim, Task.Run(ways));
        return known;
    }

    // Starts what the player has seen, unless something has changed in the moment before. Then the new figures come first.
    private void StartGrowing(CrossWay way, double day, GrowWish wish, DateTimeOffset now)
    {
        growLookedAt = Environment.TickCount64 - GrowAgainMs;
        GrowWays(wish, now);
        if (!GrowsAnew)
        {
            AskToStart(way, day, wish with { Limit = GrowLimitOf(way) }, now);
        }
    }

    private void DrawGrowNew(DateTimeOffset now)
    {
        if (!plugin.Crops.Crosses.Crossed.Any())
        {
            // Another version may have been left on this page.
            OpenPage(MainTab.Gardens);
            return;
        }

        if (!GoesOn("grow"))
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var small = SmallWindow || width < 860;
        var wish = GrowsFor;
        var aim = wish.Aim;
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        var choice = GrowWays(wish, now);
        var way = growWay is { } picked ? choice?.All.FirstOrDefault(w => w.Kind == picked && w.Works) ?? choice?.Best : choice?.Best;

        // When the player can't pay for any of them, the cheapest is shown, and it says what's missing.
        way ??= choice?.All.Where(w => w.Works).MinBy(w => w.Dates?.Flow?.Monthly ?? w.Spend);
        var foot = small ? TendFoot : 58f;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (foot * scale);
        DrawScroll("##grow", bottom, () =>
        {
            DrawGrowKind(aim, width);
            Space(small ? 10 : 12);
            DrawGrowWish(aim, width, small);
            Space(small ? 12 : 16);
            if (choice is null)
            {
                Space(26);
                Widgets.CentredText(Theme.Muted, "Working out the ways there…");
                return;
            }

            if (way is null)
            {
                Space(26);
                Widgets.CentredText(Theme.Muted, !aim.Keeps ? "The seeds for this can't be bought or gathered right now, and the crop isn't for sale."
                    : plugin.CrossPlans.All.Any(u => u is { Keeps: true, DoneAt: null }) ? "No garden is free for this: another plan that keeps growing uses them, or its seeds can't be bought or gathered right now."
                    : "The seeds for this can't be bought or gathered right now.");
                return;
            }

            DrawGrowCards(choice, way, wish, width, clock);
            Space(16);
            if ((aim.Keeps ? KeepPage.Others(choice, way) : GrowPage.Others(choice, way)) is { Count: > 0 } others && DrawDetailsFold("others", "Compare alternatives", others, ref growOthers, width))
            {
                Space(8);
                DrawGrowWays(choice, way, aim, width, clock);
                Space(14);
            }

            if (way.Kind != CrossWayKind.Buy && DrawDetailsFold("cross", "View details", way.Strategy.Crosses.Count == 0 ? ["The seeds and the soils", "Seeds and soils"] : ["Every cross, the seeds and the soils", "Crosses, seeds and soils"], ref growDetails, width))
            {
                Space(10);
                DrawGrowRoute(way, aim, width);
                Space(18);

                // What a plan that keeps growing takes is counted for a year.
                DrawPlanNeeds(
                    aim.Keeps ? "Seeds and soils for a month" : "Seeds and soils",
                    [.. way.Needs.Select(n => aim.Keeps && (int)Math.Ceiling(n.Need / 12.0) is var month ? (n.Item, Math.Min(month, Math.Max(0, PlansNow(now).Free(n.Item))), month, n.Offer) : (n.Item, n.Have, n.Need, n.Offer))],
                    string.Empty,
                    Math.Min(width, 600));
                Space(6);
            }

            if (way.Strategy.Crosses.Count > 0)
            {
                Space(12);
                DrawCrossCredit();
            }

            Space(16);
        });
        DrawGrowFoot(way, choice?.Day ?? 0, wish, foot, small, clock);
        DrawStartPlan(now);
        DrawGatherNotice();
        DrawUndo();
    }

    /// <summary>Whose work the seed pairs are, with the way to their site.</summary>
    private void DrawCrossCredit()
    {
        const string Site = "FFXIV Gardening", Address = "https://www.ffxivgardening.com";
        var font = plugin.Fonts.Note;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var x = pen.Write(font, 0, 0, 18, Theme.Muted, "Seed pairs from") + 4;
        var room = new Vector2(pen.Width(font, Site), 18);
        ImGui.SetCursorScreenPos(pen.At(x, 0));
        var clicked = ImGui.InvisibleButton("##cross-credit", room * ImGuiHelpers.GlobalScale);
        var hovered = ImGui.IsItemHovered();
        pen.Link(font, x, 0, 18, Site, hovered);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(Address);
        }

        if (clicked)
        {
            Dalamud.Utility.Util.OpenLink(Address);
        }
    }

    /// <summary>"I want 10 Thavnairian Onions, and I need the crops or only their seeds." Without an end there's no number.</summary>
    private void DrawGrowWish(CrossAim aim, float width, bool small)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var crop = Crops.Find(aim.Target)!;
        var names = plugin.Crops.Names;
        var (tall, font) = small ? (30f, fonts.Stat) : (36f, fonts.Heading);
        var (x, y) = (0f, 0f);

        // How many.
        x = pen.Write(font, 0, 0, tall, Theme.Text, "I want") + 11;
        if (!aim.Keeps)
        {
            var wanted = aim.Wanted;
            ImGui.SetCursorScreenPos(pen.At(x, (tall - 26) / 2));
            if (Widgets.Stepper("cross-wanted", ref wanted, 1, CrossAim.MostOf(crop, aim.Crops)))
            {
                plugin.Configuration.CrossWanted = wanted;
                growLimit = null;
                plugin.SaveConfigurationSoon();
            }

            x += (Widgets.StepperWidth(aim.Wanted) / scale) + 14;
        }

        // Of what: it opens the list of all that grow in a garden patch.
        var says = aim.Wanted == 1 ? names.One(crop) : names.Many(crop);
        var name = pen.Fit(font, says, width - x - tall - 9 - 22);
        var end = x + tall + 9 + pen.Width(font, name) + 22;
        ImGui.SetCursorScreenPos(pen.At(x, 0));
        var clicked = ImGui.InvisibleButton("##cross-target", new Vector2(end - x, tall) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press("cross.target", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(pen.At(x, 0), pen.At(end, tall), 8 * scale);
        Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(x, 0), tall * scale);
        pen.Write(font, x + tall + 9, 0, tall, Theme.Pale, name);
        pen.Icon(FontAwesomeIcon.ChevronDown, end - 6, (tall / 2) + 1, 12, hovered ? Theme.Text : Theme.Muted);
        if (clicked)
        {
            crossSearch = string.Empty;
            ImGui.OpenPopup(CropChoice);
        }

        DrawCropChoice(crop);

        // The crops, or their seeds when a cross gives them.
        string[] kinds = aim.Wanted == 1 ? ["the crop", "only its seed"] : ["the crops", "only their seeds"];
        const string Need = "and I need";
        x = end + 20;
        if (plugin.Crops.Crosses.For(aim.Target).Count > 0)
        {
            using var buttons = new Widgets.Buttons(small ? 28 : 32);
            var switchWide = Widgets.SegmentSwitchWidth([.. kinds.Select(k => new Widgets.Segment(k))]) / scale;
            var needWide = pen.Width(font, Need);
            if (end + 18 + needWide + 11 + switchWide > width)
            {
                (x, y) = (0, tall + 10);
            }
            else
            {
                x = end + 18;
            }

            x = pen.Write(font, x, y, tall, Theme.Text, Need) + 11;
            ImGui.SetCursorScreenPos(pen.At(x, y + ((tall - (small ? 28 : 32)) / 2)));
            var only = aim.Crops ? 0 : 1;
            if (Widgets.Segmented("cross-kind", kinds, ref only))
            {
                plugin.Configuration.CrossSeedsOnly = only == 1;
                growLimit = null;
                plugin.SaveConfigurationSoon();
            }

            x += switchWide + 20;
        }

        // What most players grow them for.
        const string Chocobo = "Raise my chocobo to rank 20";
        if (plugin.Crops.Crosses.For(OnionCrop).Count > 0)
        {
            var on = aim == new CrossAim(OnionCrop, ChocoboOnions, Crops: true);
            var wide = Widgets.ChipWidth(Chocobo) / scale;
            if (x + wide > width)
            {
                (x, y) = (0, y + tall + 10);
            }

            ImGui.SetCursorScreenPos(pen.At(x, y + ((tall - (Widgets.ChipHeight / scale)) / 2)));
            var picks = Widgets.Chip(Chocobo, on);
#if TEST_COMMANDS
            Qa.TestHook.Press("cross.chocobo", ref picks, on);
#endif
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"It takes one {names.One(Crops.Find(OnionCrop)!)} for each rank after the tenth.");
            }

            if (picks && !on)
            {
                (plugin.Configuration.CrossTarget, plugin.Configuration.CrossWanted, plugin.Configuration.CrossSeedsOnly, plugin.Configuration.CrossKeeps) = (OnionCrop, ChocoboOnions, false, false);
                (growWay, growLimit) = (null, null);
                plugin.SaveConfigurationSoon();
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + tall) * scale);
    }

    private void DrawCropChoice(Crop chosen)
    {
        using var popup = Widgets.Popup(CropChoice);
        if (!popup)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        if (ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(260 * scale);
        ImGui.InputTextWithHint("##cross-search", "Search crops", ref crossSearch, 40);
        using var list = ImRaii.Child("##cross-crops", new Vector2(260, 300) * scale);
        if (!list)
        {
            return;
        }

        foreach (var crop in Crops.All.Where(c => !c.PotOnly).OrderBy(plugin.Crops.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var name = plugin.Crops.Name(crop);
            if (!name.Contains(crossSearch.Trim(), StringComparison.CurrentCultureIgnoreCase) || !ImGui.Selectable($"{name}##cross-{crop.Id}", crop == chosen))
            {
                continue;
            }

            plugin.Configuration.CrossTarget = crop.Id;
            (growWay, growLimit, growEnough) = (null, null, null);
            plugin.SaveConfigurationSoon();
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>The ways side by side: when it's done, what's spent, what the player's own supplies are worth, and both together.</summary>
    private void DrawGrowWays(CrossChoice choice, CrossWay chosen, CrossAim aim, float width, GardenClock clock)
    {
        const float Gap = 11, Pad = 16, Row = 26;
        const string Best = "Recommended";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var ways = choice.Shown;
        var across = width >= 860 ? ways.Count : width >= 420 ? 2 : 1;
        var wide = Math.Min(400, (width - ((across - 1) * Gap)) / across);
        const float Tall = Pad + 25 + 32 + 7 + (3 * Row) + 25 + 11;
        var top = 10f;
        for (var i = 0; i < ways.Count; i++)
        {
            var (way, also) = ways[i];
            var (x, y) = (i % across * (wide + Gap), top + (i / across * (Tall + Gap + 4)));
            var (min, max, round) = (pen.At(x, y), pen.At(x + wide, y + Tall), 14 * scale);
            var on = CrossChoice.Same(way, chosen);
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##way-{way.Kind}", max - min) && way.Works;
#if TEST_COMMANDS
            Qa.TestHook.Press($"cross.way.{way.Kind}", ref clicked, on);
#endif
            var hovered = ImGui.IsItemHovered() && way.Works;
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            draw.AddRectFilled(min, max, ImGui.GetColorU32(on || hovered ? Theme.Surface2 : Theme.Surface), round);
            if (on)
            {
                draw.AddRect(min, max, ImGui.GetColorU32(Theme.Plain), round, ImDrawFlags.None, 2 * scale);
            }

            Widgets.Outline(min, max, round);
            if (CrossChoice.Same(way, choice.Best))
            {
                var pill = pen.Width(fonts.NoteStrong, Best) + 20;
                draw.AddRectFilled(pen.At(x + wide - 16 - pill, y - 11), pen.At(x + wide - 16, y + 11), ImGui.GetColorU32(Theme.Plain), 11 * scale);
                pen.Write(fonts.NoteStrong, x + wide - 16 - pill + 10, y - 11, 22, Theme.OnAccent, Best);
            }

            var (from, to) = (x + Pad, x + wide - Pad);
            var flow = way.Dates?.Flow;
            pen.Write(fonts.Stat, from, y + Pad, 22.5f, on ? Theme.Text : Theme.Pale, pen.Fit(fonts.Stat, flow is null ? [GrowPage.NameOf(way, also), CrossPage.NameOf(way.Kind)] : [KeepPage.NameOf(way.Kind)], to - from));
            var when = flow is not null ? HeaderWords.Capital(KeepPage.Pace(flow.Weekly)) : way.Kind == CrossWayKind.Buy ? way.Works ? "Today" : "Not for sale" : CrossPage.Range(way.Dates!, clock);
            pen.Write(fonts.Heading, from, y + Pad + 25, 30, way.Kind == CrossWayKind.Buy ? Theme.Text : Theme.Estimate, pen.Fit(fonts.Heading, when, to - from));
            var line = y + Pad + 25 + 32 + 7;
            foreach (var (label, words) in flow is null ? [] : KeepPage.Compares(way, clock))
            {
                Widgets.Rule(pen.At(from, line), (to - from) * scale);
                var ends = pen.Right(fonts.Note, to, line, Row, Theme.Text, words) - 8;
                pen.Write(fonts.Note, from, line, Row, Theme.Muted, pen.Fit(fonts.Note, label, ends - from));
                line += Row;
            }

            foreach (var (label, gil, strong) in flow is not null ? [] : new[] { ("To spend", way.Spend, false), ("Your supplies used", way.Supplies, false), ("Full cost", way.Full, true) })
            {
                Widgets.Rule(pen.At(from, line), (to - from) * scale);
                var known = way.Works || way.Kind != CrossWayKind.Buy;
                var font = strong ? fonts.NoteStrong : fonts.Note;
                var amount = !known ? "unknown" : gil == 0 ? "none" : $"{(way.Unpriced > 0 && label != "Your supplies used" ? "over " : string.Empty)}{Figure(gil)} {Lettering.Coin}";
                var ends = pen.Right(font, to, line, Row, gil == 0 || !known ? Theme.Muted : Theme.Text, amount) - 8;
                pen.Write(font, from, line, Row, strong ? Theme.Text : Theme.Muted, pen.Fit(font, [label, label == "Your supplies used" ? "Yours" : label], ends - from));
                line += Row;
            }

            Widgets.Rule(pen.At(from, line), (to - from) * scale);
            var about = flow is null ? CrossPage.About(way, aim, choice) : KeepPage.About(way);
            var fits = pen.Fit(fonts.Note, [about, about.Split(", ")[0]], to - from);
            pen.Write(fonts.Note, from, line + 2, 25, Theme.Text, fits);
            if (hovered && fits != about)
            {
                Widgets.Tooltip(about);
            }

            if (clicked)
            {
                growWay = CrossChoice.Same(way, choice.Best) ? null : way.Kind;
            }
        }

        var rows = (ways.Count + across - 1) / across;
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, top + (rows * (Tall + Gap + 4)) - Gap - 4) * scale);
    }

    /// <summary>A crop on the way: what it's crossed from, or null for seeds that are bought or gathered.</summary>
    private sealed class RouteStep(int crop, CrossRule? rule, bool grows)
    {
        public int Crop => crop;

        public CrossRule? Rule => rule;

        /// <summary>Gets a value indicating whether the wanted crop itself grows from the seeds before it.</summary>
        public bool Grows => grows;

        public List<RouteStep> From { get; } = [];

        // How many rows it takes, and how many columns stand before it.
        public int Rows => Math.Max(1, From.Sum(f => f.Rows));

        public int Depth => From.Count == 0 ? 0 : 1 + From.Max(f => f.Depth);
    }

    private static RouteStep RouteOf(CrossWay way, CrossAim aim)
    {
        HashSet<int> seen = [];
        var seeds = Of(aim.Target);
        if (!aim.Crops)
        {
            return seeds;
        }

        RouteStep crops = new(aim.Target, null, grows: true);
        crops.From.Add(seeds);
        return crops;

        RouteStep Of(int crop)
        {
            // What's crossed for two others is shown with the first.
            if (!way.Strategy.Crosses.TryGetValue(crop, out var rule) || !seen.Add(crop))
            {
                return new(crop, null, grows: false);
            }

            RouteStep step = new(crop, rule, grows: false);
            step.From.Add(Of(rule.One));
            step.From.Add(Of(rule.Other));
            return step;
        }
    }

    /// <summary>From seeds the player can get to what they want: as a tree where there's room, or else step by step.</summary>
    private void DrawGrowRoute(CrossWay way, CrossAim aim, float width)
    {
        const float Row = 46, Arrow = 58;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var names = plugin.Crops.Names;
        var last = RouteOf(way, aim);
        var after = pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, "How it gets there") + 11;
        var says = CrossPage.LeadsTo(way, aim, names);
        pen.Stand(fonts.Note, after, pen.Foot(fonts.Stat, 22.5f), Theme.Muted, pen.Fit(fonts.Note, says, width - after));
        const float Top = 32;
        var columns = last.Depth;
        var tree = columns is >= 1 and <= 4 && last.Rows <= 8 && width >= 200 + (columns * (150 + Arrow));
        if (tree)
        {
            // The first column holds the names of seeds, the others cards.
            var card = Math.Min(226, (width - 230 - (columns * Arrow)) / columns);
            var first = Math.Min(260, width - (columns * (card + Arrow)));
            var whole = Whole(last);
            Draw(last, Top, last.Rows * Row, columns);
            ImGui.SetCursorScreenPos(pen.At(0, 0));
            ImGui.Dummy(new Vector2(width, Top + (last.Rows * Row)) * scale);
            return;

            // Whether every seed that's crossed can have its whole name. Otherwise none has, so that they read alike.
            bool Whole(RouteStep step) =>
                step.From.Count == 0 || ((step.Grows || pen.Width(fonts.Strong, RouteName(step, aim)) <= RouteCardRoom(card)) && step.From.TrueForAll(Whole));

            // Draws a step and what leads to it. Returns the height of its middle.
            float Draw(RouteStep step, float y, float tall, int column)
            {
                if (step.From.Count == 0)
                {
                    // Seeds stand before what they're crossed for, wherever that is.
                    var at = column == 0 ? 0 : first + Arrow + ((column - 1) * (card + Arrow));
                    var seed = y + (tall / 2);
                    DrawRouteSeed(pen, step.Crop, at, seed, column == 0 ? first - 8 : card, way);
                    return seed;
                }

                var x = first + Arrow + ((column - 1) * (card + Arrow));
                List<float> middles = [];
                var from = y;
                foreach (var part in step.From)
                {
                    var rows = part.Rows * Row * (tall / (step.Rows * Row));
                    middles.Add(Draw(part, from, rows, column - 1));
                    from += rows;
                }

                var middle = middles.Average();
                DrawRouteCard(pen, step, way, aim, x, middle, card, whole);
                var ink = ImGui.GetColorU32(Theme.Middle);
                var draw = ImGui.GetWindowDrawList();
                var (left, right) = (x - Arrow + 8, x - 8);
                foreach (var start in middles)
                {
                    draw.AddBezierCubic(pen.At(left, start), pen.At(left + 24, start), pen.At(right - 24, middle), pen.At(right, middle), ink, 1.75f * scale);
                }

                draw.AddLine(pen.At(right - 5, middle - 5), pen.At(right, middle), ink, 1.75f * scale);
                draw.AddLine(pen.At(right - 5, middle + 5), pen.At(right, middle), ink, 1.75f * scale);
                return middle;
            }
        }

        // One row for each cross, the seeds in front.
        List<RouteStep> steps = [];
        Collect(last);
        var line = Top;
        foreach (var step in steps)
        {
            line += DrawRouteRow(pen, step, aim, line, width, way) + 7;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, line - 7) * scale);

        void Collect(RouteStep step)
        {
            foreach (var part in step.From)
            {
                Collect(part);
            }

            if (step.From.Count > 0)
            {
                steps.Add(step);
            }
        }
    }

    // How the player comes by seeds that aren't crossed on the way.
    private (FontAwesomeIcon Icon, string[] Ways) RouteSource(int crop, CrossWay way)
    {
        var seed = Crops.Find(crop)!.Seed;
        if (way.Strategy.Crosses.TryGetValue(crop, out var rule) && rule.One != crop && rule.Other != crop)
        {
            return (FontAwesomeIcon.Seedling, ["Crossed on the way"]);
        }

        if (way.Needs.FirstOrDefault(n => n.Item == seed) is not { } need || need.ToGet == 0)
        {
            return (FontAwesomeIcon.Check, ["Owned"]);
        }

        return SourceOf(need.Offer, seed);
    }

    private (FontAwesomeIcon Icon, string[] Ways) SourceOf(SeedOffer offer, uint item)
    {
        if (offer.Gathers || offer is { Price: null, CanGather: true })
        {
            return (FontAwesomeIcon.MapMarkerAlt, plugin.Crops.GatheredAt(item) is { } place ? [$"Gather, {place}", "Gather"] : ["Gather"]);
        }

        if (offer.Trades)
        {
            return (FontAwesomeIcon.ExchangeAlt, [$"{offer.Trade} each", offer.Trade!]);
        }

        var merchant = plugin.Sources.GilPrice(item) is { } gil && offer.Price == gil;
        return offer.Price is not { } each ? (FontAwesomeIcon.Question, ["Not for sale"])
            : merchant ? (FontAwesomeIcon.Store, [$"Merchant, {Figure(each)} each", $"{Figure(each)} each"])
            : (FontAwesomeIcon.ShoppingCart, [$"Market board, {Figure(each)} each", $"{Figure(each)} each"]);
    }

    private void DrawRouteSeed(Lettering pen, int crop, float x, float middle, float width, CrossWay way)
    {
        const float Picture = 38;
        var fonts = plugin.Fonts;
        var found = Crops.Find(crop)!;
        Widgets.PiecePicture(plugin.Crops.Icon(found), pen.At(x, middle - (Picture / 2)), Picture * ImGuiHelpers.GlobalScale);
        var from = x + Picture + 10;
        pen.Write(fonts.Strong, from, middle - 19, 19.5f, Theme.Text, pen.Fit(fonts.Strong, plugin.Crops.Name(found), x + width - from));
        var (icon, words) = RouteSource(crop, way);
        pen.Icon(icon, from + 6, middle + 9.5f, 11, Theme.Muted);
        pen.Write(fonts.Note, from + 18, middle, 18.9f, Theme.Muted, pen.Fit(fonts.Note, words, x + width - from - 18));
    }

    // How long it grows, and how much a patch gives.
    private string RouteWords(RouteStep step, CrossWay way)
    {
        if (step.Grows)
        {
            return $"{HeaderWords.Counted((int)Math.Ceiling(Crops.Find(step.Crop)!.Grows.TotalDays), "day")}, {Crops.Find(step.Crop)!.YieldIn(way.Strategy.LastSoil)} a bed";
        }

        // The biggest patch it may use, with all of its beds planted.
        var rule = step.Rule!;
        var kind = plugin.CrossPlans.Patches(plugin.GardenTime.Now).MaxBy(p => p.Beds)!.Kind;
        var beds = CrossBeds.Fill(kind, rule.Layout, default, default, BedSet.All(kind), (8, 8), 8, rule.Temporary).Crosses;
        var chance = (plugin.Store.Data.Harvests ?? new()).Odds()(rule.Pair, rule.Soil, step.Crop);
        var grows = Math.Max(Crops.Find(rule.One)!.GrowHours, Crops.Find(rule.Other)!.GrowHours) / 24.0;
        return $"{HeaderWords.Counted((int)Math.Ceiling(grows), "day")}, {CrossPage.Likely(beds * chance).Replace(" seeds", string.Empty, StringComparison.Ordinal).Replace(" seed", string.Empty, StringComparison.Ordinal)} a patch";
    }

    private string RouteName(RouteStep step, CrossAim aim) =>
        step.Grows ? CrossPage.TitleOf(aim, plugin.Crops.Names) : plugin.Crops.Name(Crops.Find(step.Crop)!.Seed);

    private const float RouteCardPicture = 40;

    // The room for words on a card, beside its picture.
    private static float RouteCardRoom(float width) => width - 9 - RouteCardPicture - 10 - 9;

    private void DrawRouteCard(Lettering pen, RouteStep step, CrossWay way, CrossAim aim, float x, float middle, float width, bool whole)
    {
        const float Tall = 58, Picture = RouteCardPicture;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        ImGui.GetWindowDrawList().AddRectFilled(pen.At(x, middle - (Tall / 2)), pen.At(x + width, middle + (Tall / 2)), ImGui.GetColorU32(Theme.Surface), 12 * scale);
        Widgets.PiecePicture(plugin.Crops.Icon(Crops.Find(step.Crop)!), pen.At(x + 9, middle - (Picture / 2)), Picture * scale);
        var (from, room) = (x + 9 + Picture + 10, RouteCardRoom(width));
        var (name, says) = (RouteName(step, aim), RouteWords(step, way));
        var brief = plugin.Crops.Name(Crops.Find(step.Crop)!);
        string[] names = step.Grows ? [name, aim.Keeps ? brief : $"{aim.Wanted} {CrossPage.Thing(aim, plugin.Crops.Names)}", brief] : whole ? [name, brief] : [brief];
        var (first, second) = (pen.Fit(fonts.Strong, names, room), pen.Fit(fonts.Note, says, room));
        pen.Write(fonts.Strong, from, middle - 19.5f, 19.5f, Theme.Text, first);
        pen.Write(fonts.Note, from, middle, 18.9f, Theme.Muted, second);
        if ((first != name || second != says) && OnRow(pen.At(x, middle - (Tall / 2)), pen.At(x + width, middle + (Tall / 2))))
        {
            Widgets.Tooltip($"{name}\n{says}");
        }
    }

    // A cross on one line, where there's no room for the tree: its two seeds, and what they give.
    private float DrawRouteRow(Lettering pen, RouteStep step, CrossAim aim, float y, float width, CrossWay way)
    {
        const float Tall = 54, Picture = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        ImGui.GetWindowDrawList().AddRectFilled(pen.At(0, y), pen.At(width, y + Tall), ImGui.GetColorU32(Theme.Surface), 12 * scale);
        var middle = y + (Tall / 2);
        var x = 10f;
        for (var i = 0; i < step.From.Count; i++)
        {
            var crop = step.From[i].Crop;
            Widgets.PiecePicture(plugin.Crops.Icon(Crops.Find(crop)!), pen.At(x, middle - (Picture / 2)), Picture * scale);
            if (OnRow(pen.At(x, middle - (Picture / 2)), pen.At(x + Picture, middle + (Picture / 2))))
            {
                Widgets.Tooltip($"{plugin.Crops.Name(Crops.Find(crop)!.Seed)}\n{RouteSource(crop, way).Ways[0]}");
            }

            x += Picture;
            pen.Icon(i < step.From.Count - 1 ? FontAwesomeIcon.Plus : FontAwesomeIcon.ArrowRight, x + 11, middle, i < step.From.Count - 1 ? 9 : 11, Theme.Muted);
            x += 22;
        }

        Widgets.PiecePicture(plugin.Crops.Icon(Crops.Find(step.Crop)!), pen.At(x, middle - (Picture / 2)), Picture * scale);
        x += Picture + 11;
        pen.Write(fonts.Strong, x, middle - 19.5f, 19.5f, Theme.Text, pen.Fit(fonts.Strong, RouteName(step, aim), width - x - 10));
        pen.Write(fonts.Note, x, middle, 18.9f, Theme.Muted, pen.Fit(fonts.Note, RouteWords(step, way), width - x - 10));
        return Tall;
    }

    /// <summary>When it starts, what's missing, and the button that starts it.</summary>
    private void DrawGrowFoot(CrossWay? way, double day, GrowWish wish, float tall, bool small, GardenClock clock)
    {
        var aim = wish.Aim;
        List<WindowFrame.Button> buttons = [];
        var says = string.Empty;
        if (way is { Kind: CrossWayKind.Buy })
        {
            says = "Nothing is bought until you start shopping.";
            buttons.Add(new("buy", small ? "Add to Shopping" : $"Add {Figure(aim.Wanted)} to Shopping", () => ShopFor($"{plugin.Crops.Name(Crops.Find(aim.Target)!)} plan", [(Crops.Find(aim.Target)!.Item, aim.Wanted)]), "Puts them on a shopping list of their own.", FontAwesomeIcon.ShoppingCart, Main: true));
        }
        else if (way is not null)
        {
            var grows = way.Dates!.Growths.All(g => g.Patch.Home is not null);
            says = GrowsAnew ? "Something has changed. Working out the new figures…"
                : !grows ? "The dates count from the day you plant."
                : $"{(way.From > clock.Now ? $"{CrossPage.Starts(way.Dates!, clock)} " : string.Empty)}Nothing is bought or planted before you start the plan.";
            buttons.Add(new("start", "Start plan", () => StartGrowing(way, day, wish, clock.Now), !grows ? "You need a garden patch first." : GrowsAnew ? "The figures on this page are being worked out again." : "Keeps the beds for it, and shows you what to do first.", FontAwesomeIcon.Seedling, Main: true, On: grows && !GrowsAnew));
        }

        DrawPlanFoot("cross", says, buttons, tall, small);
    }

    /// <summary>The bar at the foot of the plans' pages: a few words, and buttons from the right with the main one last.</summary>
    /// <param name="own">Draws more at the right end, and returns where it starts.</param>
    private void DrawPlanFoot(string id, string says, List<WindowFrame.Button> buttons, float tall, bool small, Func<Lettering, float, float>? own = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var window = ImGui.GetWindowPos();
        var side = SmallWindow ? 18f : 32f;
        var width = ImGui.GetWindowWidth() / scale;
        var min = new Vector2(window.X, window.Y + ImGui.GetWindowHeight() - (tall * scale));
        var max = min + (new Vector2(width, tall) * scale);
        draw.PushClipRect(min, max, false);
        draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottom);
        Widgets.Rule(min, width * scale);
        draw.PopClipRect();
        footFrame = ImGui.GetFrameCount();
        var pen = new Lettering(draw, min);
        var end = own?.Invoke(pen, width - side) ?? (width - side);
        var frame = new WindowFrame(id, Low: small);
        using (Theme.OnPanel())
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, frame.ButtonPad))
        {
            foreach (var button in buttons)
            {
                end -= WindowFrame.WidthOf(button) / scale;
                ImGui.SetCursorScreenPos(pen.At(end, (tall - (small ? 28 : 36)) / 2));
                frame.Draw(button);
                end -= 10;
            }
        }

        end -= 14;
        if (says.Length == 0 || end - side < 90)
        {
            return;
        }

        // On two lines where one is too short.
        var lines = pen.Wrap(fonts.Note, says, end - side);
        if (lines.Count > 2 || (small && lines.Count > 1 && tall < 50))
        {
            var first = says.Split(". ")[0].TrimEnd('.');
            lines = [pen.Fit(fonts.Note, [says, first, first.Split(" in ")[0], first.Split(", ")[0]], end - side)];
        }

        var y = (tall - (lines.Count * 18.9f)) / 2;
        foreach (var line in lines)
        {
            pen.Write(fonts.Note, side, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }
    }

    /// <summary>Puts seeds, soils or crops on a shopping list, and opens it.</summary>
    private void ShopFor(string title, IReadOnlyList<(uint Item, int Need)> needs)
    {
        var list = PutOnList(title, needs);
        SelectShoppingAlone(ShoppingSource.Of(list));
        ShowShoppingView(0);
        OpenPage(MainTab.Shopping);
    }

    /// <summary>Puts items on a shopping list of their own, or on the one that has that name already.</summary>
    private DecorProject PutOnList(string title, IReadOnlyList<(uint Item, int Need)> needs)
    {
        var data = plugin.Store.Data;
        var list = data.DecorProjects.Find(p => p.IsOwnList && p.Name == title) ?? NewShoppingList(title);
        foreach (var (item, need) in needs)
        {
            // A list counts what the player has by itself, so it gets all that the plan takes.
            if (data.Wishlist.FirstOrDefault(w => w.ProjectId == list.Id && w.ItemId == item) is { } line)
            {
                line.Quantity = need;
            }
            else if (plugin.Market.Find(item) is { } found)
            {
                AddLine(list, found, need, ItemQuality.Any);
            }
        }

        SaveListChange();
        return list;
    }
}
