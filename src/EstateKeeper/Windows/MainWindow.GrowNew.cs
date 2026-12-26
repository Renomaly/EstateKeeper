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
/// player says what they want, picks one of the ways there, and sees how it gets there from seeds they can come by.
/// </summary>
internal sealed partial class MainWindow
{
    private const string CropChoice = "##cross-crop";
    private const int GrowAgainMs = 1_000, MostWanted = 99, ChocoboOnions = 10, OnionCrop = 50;

    // What the ways were worked out from, and what is worked out now, beside the game.
    private (string For, CrossAim Aim, CrossChoice Choice)? grown;
    private (string For, CrossAim Aim, Task<CrossChoice> Work)? growing;
    private long growLookedAt = long.MinValue;

    // The way the player picked, or null for the recommended one.
    private CrossWayKind? growWay;
    private string crossSearch = string.Empty;
    private uint[]? crossItems;

    private static HeaderWords GrowNewWords => new("Create growing plan", "Choose a crop and how to grow it", "Choose a crop");

    /// <summary>Gets what the player wants to grow: what they chose last, or the first crop that can be crossed.</summary>
    private CrossAim GrowAim
    {
        get
        {
            var crosses = plugin.Crops.Crosses;
            var chosen = plugin.Configuration.CrossTarget;
            return new(crosses.For(chosen).Count > 0 ? chosen : crosses.Crossed.First(), Math.Clamp(plugin.Configuration.CrossWanted, 1, MostWanted), !plugin.Configuration.CrossSeedsOnly);
        }
    }

    /// <summary>Gets the ways to what's wanted, or null while they're worked out. That takes a moment, so it's done beside the game.</summary>
    private CrossChoice? GrowWays(CrossAim aim, DateTimeOffset now)
    {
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
        var known = grown is { } last && last.Aim == aim ? last.Choice : null;
        if (growing is not null || (known is not null && ticks - growLookedAt < GrowAgainMs))
        {
            return known;
        }

        growLookedAt = ticks;
        var plans = plugin.CrossPlans;
        plans.Prices.Want(crossItems ??= [.. CropBook.Supplies]);
        var finished = Crops.Find(aim.Target)!.Item;
        var shares = plans.Shares(now);
        Dictionary<uint, SeedOffer> offers = [];
        foreach (var item in CropBook.Supplies)
        {
            // Any of the crossing soils will do.
            IEnumerable<uint> kinds = item == Soils.Best.Item ? Soils.ForCrossing.Select(s => s.Item) : [item];
            offers[item] = plans.Offer(item, kinds.Sum(i => Math.Max(0, shares.Free(i))));
        }

        var patches = PatchesToPlan(now);
        var course = plans.Course(now).Knowing(plugin.Crops.Crosses.Crossed, plans.Owned);
        var price = growPrices.Of(finished).ToBuy;
        growPrices.Want([finished]);
        var key = string.Join(";", [$"{aim}", $"{now.Ticks / TimeSpan.TicksPerHour}", course.Basis, $"{price}", .. offers.Select(o => $"{o.Key}:{o.Value.Owned}:{o.Value.Price}"), .. patches.Select(p => $"{p.Home?.Id}{p.Number}{p.Kind}{p.FreeAt?.ToUnixTimeSeconds() / 3600}")]);
        if (known is not null && grown!.Value.For == key)
        {
            return known;
        }

        var (table, chance) = (plugin.Crops.Crosses, (plugin.Store.Data.Harvests ?? new()).Chance(Soils.Best));
        growing = (key, aim, Task.Run(() => CrossWays.Of(table, aim, patches, course, i => offers.GetValueOrDefault(i) ?? new(), price, chance, now)));
        return known;
    }

    // The wanted crop's own price is asked for apart, so that choosing another one doesn't ask about all seeds again.
    private readonly BrowsePrices growPrices;

    /// <summary>Gets the patches a new plan may use: those of the gardens where EstateKeeper may plant. Without one it's worked out for a deluxe patch.</summary>
    private IReadOnlyList<CrossPatch> PatchesToPlan(DateTimeOffset now) =>
        CrossPatch.Of(plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).Where(TendRules.Plants), now) is { Count: > 0 } patches ? patches : [new(null, PlanterKind.Deluxe)];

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
        var aim = GrowAim;
        var choice = GrowWays(aim, now);
        var way = growWay is { } picked ? choice?.All.FirstOrDefault(w => w.Kind == picked && w.Works) ?? choice?.Best : choice?.Best;
        var foot = small ? TendFoot : 58f;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (foot * scale);
        DrawScroll("##grow", bottom, () =>
        {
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
                Widgets.CentredText(Theme.Muted, "The seeds for this can't be bought or gathered right now, and the crop isn't for sale.");
                return;
            }

            DrawGrowWays(choice, way, aim, width, now);
            Space(12);
            DrawGrowAdvice(choice, aim, width);
            if (way.Kind != CrossWayKind.Buy)
            {
                Space(18);
                DrawGrowRoute(way, aim, width);
                if (way.Route.Count > 0)
                {
                    Space(14);
                    DrawCrossCredit();
                }
            }

            Space(16);
        });
        DrawGrowFoot(way, aim, foot, small, now);
        DrawStartPlan(now);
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

    /// <summary>"I want 10 Thavnairian Onions, and I need the crops or only their seeds."</summary>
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
        var wanted = aim.Wanted;
        ImGui.SetCursorScreenPos(pen.At(x, (tall - 26) / 2));
        if (Widgets.Stepper("cross-wanted", ref wanted, 1, MostWanted))
        {
            plugin.Configuration.CrossWanted = wanted;
            plugin.SaveConfigurationSoon();
        }

        x += (Widgets.StepperWidth(aim.Wanted) / scale) + 14;

        // Of what: it opens the list of all that can be crossed.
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

        // The crops, or their seeds.
        string[] kinds = aim.Wanted == 1 ? ["the crop", "only its seed"] : ["the crops", "only their seeds"];
        const string Need = "and I need";
        using (new Widgets.Buttons(small ? 28 : 32))
        {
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
                (plugin.Configuration.CrossTarget, plugin.Configuration.CrossWanted, plugin.Configuration.CrossSeedsOnly) = (OnionCrop, ChocoboOnions, false);
                growWay = null;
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

        foreach (var crop in plugin.Crops.Crosses.Crossed.Select(Crops.Find).OfType<Crop>().OrderBy(plugin.Crops.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var name = plugin.Crops.Name(crop);
            if (!name.Contains(crossSearch.Trim(), StringComparison.CurrentCultureIgnoreCase) || !ImGui.Selectable($"{name}##cross-{crop.Id}", crop == chosen))
            {
                continue;
            }

            plugin.Configuration.CrossTarget = crop.Id;
            growWay = null;
            plugin.SaveConfigurationSoon();
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>The ways side by side: when it's done, what's spent, what the player's own supplies are worth, and both together.</summary>
    private void DrawGrowWays(CrossChoice choice, CrossWay chosen, CrossAim aim, float width, DateTimeOffset now)
    {
        const float Gap = 11, Pad = 16, Row = 26;
        const string Best = "Recommended";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        var across = Math.Min(choice.All.Count, width >= 860 ? 4 : width >= 420 ? 2 : 1);
        var wide = across == 1 && choice.All.Count == 1 ? Math.Min(width, 290) : (width - ((across - 1) * Gap)) / across;
        const float Tall = Pad + 25 + 32 + 7 + (3 * Row) + 25 + 11;
        var top = 10f;
        for (var i = 0; i < choice.All.Count; i++)
        {
            var way = choice.All[i];
            var (x, y) = (i % across * (wide + Gap), top + (i / across * (Tall + Gap + 4)));
            var (min, max, round) = (pen.At(x, y), pen.At(x + wide, y + Tall), 14 * scale);
            var on = way.Kind == chosen.Kind;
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
            if (way == choice.Best && choice.All.Count > 1)
            {
                var pill = pen.Width(fonts.NoteStrong, Best) + 20;
                draw.AddRectFilled(pen.At(x + wide - 16 - pill, y - 11), pen.At(x + wide - 16, y + 11), ImGui.GetColorU32(Theme.Plain), 11 * scale);
                pen.Write(fonts.NoteStrong, x + wide - 16 - pill + 10, y - 11, 22, Theme.OnAccent, Best);
            }

            var (from, to) = (x + Pad, x + wide - Pad);
            pen.Write(fonts.Stat, from, y + Pad, 22.5f, on ? Theme.Text : Theme.Pale, pen.Fit(fonts.Stat, CrossPage.NameOf(way.Kind), to - from));
            var when = way.Kind == CrossWayKind.Buy ? way.Works ? "Today" : "Not for sale" : CrossPage.Range(way.Dates!, clock);
            pen.Write(fonts.Heading, from, y + Pad + 25, 30, Theme.Text, pen.Fit(fonts.Heading, when, to - from));
            var line = y + Pad + 25 + 32 + 7;
            foreach (var (label, gil, strong) in new[] { ("To spend", way.Spend, false), ("Your supplies used", way.Supplies, false), ("Full cost", way.Full, true) })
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
            var same = way.Kind is CrossWayKind.Supplies or CrossWayKind.Fastest && choice.All.First(w => w.Route.Count == way.Route.Count && w.Route.All(p => way.Route.TryGetValue(p.Key, out var pair) && pair == p.Value)) is var twin && twin.Kind != way.Kind ? twin : null;
            var about = same is null ? CrossPage.About(way, aim) : $"Same plan as {CrossPage.NameOf(same.Kind)}";
            var fits = pen.Fit(fonts.Note, same is null ? [about, about.Split(", ")[0]] : [about, "Same plan"], to - from);
            pen.Write(fonts.Note, from, line + 2, 25, Theme.Text, fits);
            if (hovered && fits != about)
            {
                Widgets.Tooltip(about);
            }

            if (clicked)
            {
                growWay = way.Kind;
            }
        }

        var rows = (choice.All.Count + across - 1) / across;
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, top + (rows * (Tall + Gap + 4)) - Gap - 4) * scale);
    }

    private void DrawGrowAdvice(CrossChoice choice, CrossAim aim, float width)
    {
        if (choice.Best is not { } best)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var (why, hurry) = CrossPage.Advice(choice, aim);
        var title = $"Why {CrossPage.NameOf(best.Kind)}: ";
        var y = 0f;

        // The words after the title go on behind it.
        var indent = pen.Width(fonts.Strong, title);
        if (pen.Width(fonts.Body, why) <= width - indent)
        {
            pen.Write(fonts.Strong, 0, 0, 21, Theme.Text, title);
            pen.Write(fonts.Body, indent, 0, 21, Theme.Text, why);
            y = 21;
        }
        else
        {
            pen.Write(fonts.Strong, 0, 0, 21, Theme.Text, title.TrimEnd());
            y = Lines(pen, HeaderWords.Capital(why), 21, Theme.Text, width);
        }

        if (hurry.Length > 0)
        {
            y = Lines(pen, hurry, y + 1, Theme.Muted, width);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);

        float Lines(Lettering on, string text, float from, Vector4 ink, float room)
        {
            foreach (var line in on.Wrap(fonts.Body, text, room))
            {
                on.Write(fonts.Body, 0, from, 21, ink, line);
                from += 21;
            }

            return from;
        }
    }

    /// <summary>A crop on the way: what it's crossed from, or null for seeds that are bought or gathered.</summary>
    private sealed class RouteStep(int crop, CrossPair? pair, bool grows)
    {
        public int Crop => crop;

        public CrossPair? Pair => pair;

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
            if (!way.Route.TryGetValue(crop, out var pair) || !seen.Add(crop))
            {
                return new(crop, null, grows: false);
            }

            RouteStep step = new(crop, pair, grows: false);
            step.From.Add(Of(pair.One));
            step.From.Add(Of(pair.Other));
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
        var says = $"from seeds you can get to {HeaderWords.Spelled(aim.Wanted)} {CrossPage.Thing(aim, names)}";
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
                DrawRouteCard(pen, step, aim, x, middle, card, whole);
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
        if (way.Route.ContainsKey(crop))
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
        if (offer.Gathered)
        {
            return (FontAwesomeIcon.MapMarkerAlt, plugin.Crops.GatheredAt(item) is { } place ? [$"Gather, {place}", "Gather"] : ["Gather"]);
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
    private string RouteWords(RouteStep step)
    {
        if (step.Grows)
        {
            return $"{Math.Ceiling(Crops.Find(step.Crop)!.Grows.TotalDays):0} days, 1 a bed";
        }

        var chance = (plugin.Store.Data.Harvests ?? new()).Chance(Soils.Best);
        var beds = PatchesToPlan(DateTimeOffset.UtcNow).Max(p => p.UpTo);
        return $"{Math.Ceiling(CrossPlanner.Grows(step.Pair!).TotalDays):0} days, {CrossPage.Likely(beds * chance(step.Pair!, step.Crop)).Replace(" seeds", string.Empty, StringComparison.Ordinal).Replace(" seed", string.Empty, StringComparison.Ordinal)} a patch";
    }

    private string RouteName(RouteStep step, CrossAim aim) =>
        step.Grows ? CrossPage.TitleOf(aim, plugin.Crops.Names) : plugin.Crops.Name(Crops.Find(step.Crop)!.Seed);

    private const float RouteCardPicture = 40;

    // The room for words on a card, beside its picture.
    private static float RouteCardRoom(float width) => width - 9 - RouteCardPicture - 10 - 9;

    private void DrawRouteCard(Lettering pen, RouteStep step, CrossAim aim, float x, float middle, float width, bool whole)
    {
        const float Tall = 58, Picture = RouteCardPicture;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        ImGui.GetWindowDrawList().AddRectFilled(pen.At(x, middle - (Tall / 2)), pen.At(x + width, middle + (Tall / 2)), ImGui.GetColorU32(Theme.Surface), 12 * scale);
        Widgets.PiecePicture(plugin.Crops.Icon(Crops.Find(step.Crop)!), pen.At(x + 9, middle - (Picture / 2)), Picture * scale);
        var (from, room) = (x + 9 + Picture + 10, RouteCardRoom(width));
        var (name, says) = (RouteName(step, aim), RouteWords(step));
        var brief = plugin.Crops.Name(Crops.Find(step.Crop)!);
        string[] names = step.Grows ? [name, $"{aim.Wanted} {CrossPage.Thing(aim, plugin.Crops.Names)}", brief] : whole ? [name, brief] : [brief];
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
        pen.Write(fonts.Note, x, middle, 18.9f, Theme.Muted, pen.Fit(fonts.Note, RouteWords(step), width - x - 10));
        return Tall;
    }

    /// <summary>When it starts, what's missing, and the button that starts it.</summary>
    private void DrawGrowFoot(CrossWay? way, CrossAim aim, float tall, bool small, DateTimeOffset now)
    {
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        List<WindowFrame.Button> buttons = [];
        var says = string.Empty;
        if (way is { Kind: CrossWayKind.Buy })
        {
            says = "Nothing has to be planted for this.";
            buttons.Add(new("buy", small ? "Add to Shopping" : $"Add {Figure(aim.Wanted)} to Shopping", () => ShopFor($"{plugin.Crops.Name(Crops.Find(aim.Target)!)} plan", [(Crops.Find(aim.Target)!.Item, aim.Wanted)]), "Puts them on a shopping list of their own.", FontAwesomeIcon.ShoppingCart, Main: true));
        }
        else if (way is not null)
        {
            var grows = way.Dates!.Growths.All(g => g.Patch.Home is not null);
            says = !grows ? "Shown for a deluxe patch. To start it you need a garden patch where EstateKeeper may plant."
                : $"{CrossPage.Starts(way.Dates!, clock)}{(way.Dates!.Early.Date == way.Dates.Late.Date ? string.Empty : " The dates are likely ones: not every seed crosses.")}";
            buttons.Add(new("start", "Start plan", () => AskToStart(way, aim, now), $"{TendPage.Press} then plants each step when its patch is free, with seeds and soil from your bags.", FontAwesomeIcon.Seedling, Main: true, On: grows));
            if (way.ToGet > 0)
            {
                buttons.Add(new("shop", small ? $"Add {Figure(way.ToGet)}" : $"Add {Figure(way.ToGet)} to Shopping", () => ShopFor($"{plugin.Crops.Name(Crops.Find(aim.Target)!)} plan", [.. way.Needs.Where(n => n.ToGet > 0).Select(n => (n.Item, n.Need))]), "Puts the seeds and soils you don't have on a shopping list of their own.", FontAwesomeIcon.ShoppingCart));
            }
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
        var data = plugin.Store.Data;
        var list = data.DecorProjects.Find(p => p.IsShoppingList && p.Name == title) ?? NewShoppingList(title);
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
        SelectShoppingAlone(ShoppingSource.Of(list));
        ShowShoppingView(0);
        OpenPage(MainTab.Shopping);
    }
}
