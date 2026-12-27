using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The one plan that Create growing plan shows (Renomaly approved the mock-ups, 2026-12-26): when it's done, what it costs
/// and saves, what the player has to do and why it's recommended. Beside it are its spending limit and how the supplies
/// come in, or what a player without a garden patch needs first.
/// </summary>
internal sealed partial class MainWindow
{
    private const float GrowPad = 21, GrowRow = 38;

    // The spending limit the player typed, or null for the one that follows from the plan. And what they're typing now.
    private long? growLimit, growTyped;

    // What the first stage of the shown plan takes, worked out beside the game: for what, the plan, and its stage once it's known.
    private (string For, CrossUse Use, Task<CrossPlanned> Work)? growBegins;
    private (string For, PlanStage? Stage)? growFirst;

    // The shown plan with the other choice about Fish Meal, worked out beside the game too, so that the page can say what that does.
    private (string For, Task<CrossWay?> Work)? growOtherwise;
    private (string For, CrossWay? Way)? grownOther;

    // Whether Shopping buys the next plan's supplies, or null for how the player shops otherwise.
    private bool? growShops;

    // Shopping's own switch goes first. While that's off nothing is bought, whatever was chosen here.
    private bool GrowShops => (growShops ?? true) && plugin.Supplies.CanBuy;

    // Without its plugins nothing gathers for the player, whatever was chosen before.
    private bool GrowForMe => plugin.Configuration is { CrossGathers: true, CrossGathersForMe: true } && plugin.Gathering.Missing is null;

    // "EstateKeeper should Fertilise as well" (Renomaly, 2026-12-26). Whoever gardens themselves chooses it, because it's more to do.
    private CrossFeeding GrowFeeds => plugin.Configuration.CrossFeeds ?? (plugin.Gardener.On && plugin.Configuration.GardeningFertilizes ? CrossFeeding.Worth : CrossFeeding.None);

    /// <summary>Gets what the player wants to grow, and how.</summary>
    private GrowWish GrowsFor => new(GrowAim, plugin.Configuration.CrossGathers, growLimit, GrowFeeds, plugin.Configuration is { CrossKeeps: true, CrossPots: true });

    /// <summary>Gets the most the shown plan may cost, or may cost in a month when it keeps growing: what the player typed, or a third above what it's likely to take.</summary>
    private long GrowLimitOf(CrossWay way) => growLimit ?? GrowRoomOf(way);

    private static long GrowRoomOf(CrossWay way) => CrossLimits.Room(way.Dates?.Flow is { } flow ? (long)Math.Max(flow.Monthly, flow.First) : way.Spend);

    /// <summary>Gets the first stage of a plan as it will be once it's started, or null while that's worked out.</summary>
    private PlanStage? GrowStage(CrossChoice choice, CrossWay way, GrowWish wish, DateTimeOffset now)
    {
        var plans = plugin.CrossPlans;
        var key = $"{grown!.Value.For};{way.Kind};{way.Strategy.Key}";
        if (growBegins is { Work.IsCompleted: true } ready)
        {
            growBegins = null;
            if (ready.Work.IsCompletedSuccessfully)
            {
                // The plan isn't one of the player's, so nothing else notices.
                ready.Work.Result.Apply();
                CrossShares shares = new([.. plans.All, ready.Use], plans.Homes, plans.Owned, now, plugin.Store.Data.Harvests);
                growFirst = (ready.For, new PlanToday(ready.Use, shares.Plans[^1].Progress, plugin.Crops.Names, new(now, TimeZoneInfo.Local)).Next(item => shares.Of(ready.Use, item), shares.For(ready.Use)));
            }
            else
            {
                growFirst = (ready.For, null);
                Plugin.Log.Warning(ready.Work.Exception!, "Couldn't work out what a plan's first stage takes");
            }
        }

        if (growFirst is { } known && known.For == key)
        {
            return known.Stage;
        }

        if (growBegins is null)
        {
            var use = plans.New(way, choice.Day, wish, GrowHomes(now), now);
            growBegins = (key, use, Task.Run(plans.Begins(use, now)));
        }

        return null;
    }

    /// <summary>Gets what a way would be with the other choice about Fish Meal (<see cref="CrossWays.Other"/>), or null while that's worked out.</summary>
    private CrossWay? GrowOther(CrossWay way, GrowWish wish, DateTimeOffset now)
    {
        var key = $"{grown!.Value.For};{way.Kind};{way.Strategy.Key}";
        if (growOtherwise is { Work.IsCompleted: true } ready)
        {
            growOtherwise = null;
            grownOther = (ready.For, ready.Work.IsCompletedSuccessfully ? ready.Work.Result : null);
            if (ready.Work.Exception is { } wrong)
            {
                Plugin.Log.Warning(wrong, "Couldn't work out what Fish Meal does for a plan");
            }
        }

        if (grownOther is { } known && known.For == key)
        {
            return known.Way;
        }

        // The plan itself goes first.
        if (growOtherwise is null && growing is null)
        {
            var other = plugin.CrossPlans.Ask(wish, now).Other;
            growOtherwise = (key, Task.Run(() => other(way)));
        }

        return null;
    }

    // The homes a new plan may grow in.
    private List<Estate> GrowHomes(DateTimeOffset now) => [.. plugin.CrossPlans.Patches(now).Select(p => p.Home).OfType<Estate>().Distinct()];

    /// <summary>The plan, and beside it its limit and supplies, or what's needed first. Under each other where there's no room.</summary>
    private void DrawGrowCards(CrossChoice choice, CrossWay way, GrowWish wish, float width, GardenClock clock)
    {
        const float Gap = 14.5f;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var terms = GrowTerms(choice, way, clock.Now);
        var beside = terms is not null && width >= 820;
        var left = beside ? MathF.Round((width - Gap) * 0.674f) : width;

        // How tall they are follows from what's on them, so their ground is drawn last and lies under it.
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        var pen = new Lettering(draw, at);
        var tall = way.Dates?.Flow is null ? DrawGrowPlan(pen, choice, way, wish.Aim, left, clock) : DrawKeepPlan(pen, choice, way, wish.Aim, left, clock);
        var side = pen;
        if (terms is not null)
        {
            side = new Lettering(draw, at + (beside ? new Vector2(left + Gap, 0) : new Vector2(0, tall + 16)) * scale);
            using (Theme.OnPanel())
            {
                var under = terms(side, beside ? width - left - Gap : width);
                (tall, var other) = beside ? (Math.Max(tall, under), Math.Max(tall, under)) : (tall, under);
                draw.ChannelsSetCurrent(0);
                CardGround(side, beside ? width - left - Gap : width, other);
                CardGround(pen, left, tall);
                tall = beside ? tall : tall + 16 + under;
            }
        }
        else
        {
            draw.ChannelsSetCurrent(0);
            CardGround(pen, left, tall);
        }

        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(width, tall) * scale);

        // What stands beside a plan, or nothing.
        Func<Lettering, float, float>? GrowTerms(CrossChoice all, CrossWay shown, DateTimeOffset now)
        {
            if (shown.Kind == CrossWayKind.Buy)
            {
                // Growing them may be worth it all the same when the player gathers what it takes, or allows more.
                var grows = all.All.FirstOrDefault(w => w.Kind == CrossWayKind.Balanced);
                return grows is null || (growLimit is null && !wish.Gathers && !all.All.Any(w => w.CanGather.Count > 0)) ? null : (on, wide) => DrawGrowTerms(on, all, grows, wish, wide, now, bought: true);
            }

            return shown.Dates!.Growths.Any(g => g.Patch.Home is null) ? DrawGrowFirst : (on, wide) => DrawGrowTerms(on, all, shown, wish, wide, now);
        }
    }

    /// <summary>When it's done, what it costs and saves, and what it means for the player. Returns how tall it is.</summary>
    private float DrawGrowPlan(Lettering pen, CrossChoice choice, CrossWay way, CrossAim aim, float width, GardenClock clock)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (from, end) = (GrowPad + 1, width - GrowPad);
        var (title, about) = GrowPage.Stands(choice, way);
        var y = DrawGrowFigures(pen, choice, way, title, [about], GrowPage.Figures(choice, way, aim, clock), GrowPage.Why(choice, way, aim), width);
        Widgets.Rule(pen.At(from, y), (end - from) * scale);
        y += 12;
        foreach (var line in pen.Wrap(fonts.Body, GrowPage.EachDay(way, plugin.Gardener.On), end - from))
        {
            pen.Write(fonts.Body, from, y, 21, Theme.Text, line);
            y += 21;
        }

        var names = plugin.Crops.Names;
        List<(FontAwesomeIcon Icon, string Name, string Says)> rows = way.Kind == CrossWayKind.Buy ? [] :
        [
            (FontAwesomeIcon.Seedling, "Gardens", GrowPage.GardensOf(way)),
            (FontAwesomeIcon.LayerGroup, "Stages", GrowPage.StagesOf(way, aim, names)),
            (FontAwesomeIcon.Tint, "Your part", GrowPage.PartOf(way, aim, names)),
        ];
        rows.Add((FontAwesomeIcon.ThumbsUp, WhyOf(choice, way), GrowPage.Why(choice, way, aim)));
        return DrawGrowRows(pen, rows, y + 10, width);
    }

    private static string WhyOf(CrossChoice choice, CrossWay way) => CrossChoice.Same(way, choice.Best) ? "Why this" : choice.Best is null ? "Why none" : "Compared";

    /// <summary>What a plan is, the recommended one or another that the player picked, and its figures. Returns where that ends.</summary>
    private float DrawGrowFigures(Lettering pen, CrossChoice choice, CrossWay way, string title, IReadOnlyList<string> about, IReadOnlyList<GrowFigure> figures, string why, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var (from, end) = (GrowPad + 1, width - GrowPad);
        var recommended = CrossChoice.Same(way, choice.Best);
        var pill = pen.Width(fonts.NoteStrong, title) + 20;
        draw.AddRectFilled(pen.At(from, GrowPad), pen.At(from + pill, GrowPad + 23), ImGui.GetColorU32(recommended ? Theme.Plain : Theme.Surface2), 11.5f * scale);
        pen.Write(fonts.NoteStrong, from + 10, GrowPad, 23, recommended ? Theme.OnAccent : choice.Best is null ? Theme.Attention : Theme.Text, title);
        var ends = end;
        if (!recommended && choice.Best is not null)
        {
            const string Back = "Show recommended";
            ends -= Widgets.LinkWidth(Back) / scale;
            ImGui.SetCursorScreenPos(pen.At(ends, GrowPad + 1));
            var back = Widgets.LinkText($"{Back}##grow-back", quiet: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("cross.back", ref back);
#endif
            growWay = back ? null : growWay;
            ends -= 12;
        }

        var says = from + pill + 11;
        if (ends - says > 110)
        {
            says = pen.Write(fonts.Note, says, GrowPad, 23, Theme.Muted, pen.Fit(fonts.Note, about, ends - says - 28)) + 5;
        }

        // What the ways are, and why this is the one that's shown.
        DrawGuideMark(pen, says + 11, GrowPad + 11.5f, GardenChoice.Way);
        DrawGuideAnswer(GardenChoice.Way, why);

        // Its figures, two across where three don't fit.
        var across = width >= 560 ? 3 : width >= 330 ? 2 : 1;
        var column = (end - from) / across;
        var y = GrowPad + 36f;
        for (var i = 0; i < figures.Count; i++)
        {
            var (label, words, tone, gil) = figures[i];
            var (x, top) = (from + (i % across * column), y + (i / across * 68));
            pen.Write(fonts.Note, x, top, 18.9f, Theme.Muted, pen.Fit(fonts.Note, label, (i == figures.Count - 1 ? end - x : column) - 10));
            pen.Write(fonts.Heading, x, top + 20, 30, tone == Tone.Plain ? Theme.Text : Theme.Of(tone), pen.Fit(fonts.Heading, gil ? $"{words} {Lettering.Coin}" : words, column - 10));
        }

        return y + (((figures.Count + across - 1) / across) * 68) - 2;
    }

    /// <summary>What a plan means for the player, line by line. Returns how tall the card is with them.</summary>
    private float DrawGrowRows(Lettering pen, IReadOnlyList<(FontAwesomeIcon Icon, string Name, string Says)> rows, float y, float width)
    {
        const float Words = 109;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (from, end) = (GrowPad + 1, width - GrowPad);
        foreach (var (icon, name, words) in rows.Where(r => r.Says.Length > 0))
        {
            Widgets.Rule(pen.At(from, y), (end - from) * scale);
            var lines = pen.Wrap(fonts.Body, words, end - from - Words);
            pen.Icon(icon, from + 7, y + (GrowRow / 2), 12, Theme.Muted);
            pen.Write(fonts.Note, from + 27, y + ((GrowRow - 21) / 2), 21, Theme.Muted, name);
            var line = y + ((GrowRow - 21) / 2);
            foreach (var part in lines)
            {
                pen.Write(fonts.Body, from + Words, line, 21, Theme.Text, part);
                line += 21;
            }

            y += GrowRow + ((lines.Count - 1) * 21);
        }

        return y + 10;
    }

    // What the player chose on a page while the notice about gathering was still to be read, and on which.
    private (string Id, int Choice)? gathersOnce;

    /// <summary>
    /// Who gets the seeds and soils that can be gathered. "Gather for me" is there only with the plugins it needs, and its
    /// notice comes first the first time. Returns the choice when it has changed: 0 for buying them, 1 for the player, 2 for the plugin.
    /// </summary>
    /// <param name="id">The switch's id.</param>
    /// <param name="chosen">What's chosen now.</param>
    /// <param name="buys">What buying them is called, or null where that's no choice any more.</param>
    private int? DrawGatherChoice(string id, int chosen, string? buys)
    {
        if (gathersOnce is { } waits && waits.Id == id && plugin.Configuration.GatheringNoticed)
        {
            gathersOnce = null;
            return waits.Choice;
        }

        var missing = plugin.Gathering.Missing;
        var skips = buys is null ? 1 : 0;
        var which = chosen - skips;
        List<Widgets.Segment> choices = [.. buys is null ? Array.Empty<Widgets.Segment>() : [new(buys)], new("I'll gather"), new("Gather for me", Tip: missing is null ? null : $"Needs {missing}.", Off: missing is not null)];
        if (!Widgets.SegmentSwitch(id, choices, ref which))
        {
            return null;
        }

        if (which + skips == 2 && !plugin.Configuration.GatheringNoticed)
        {
            gathersOnce = (id, 2);
            Question.Open(GatherNotice);
            return null;
        }

        return which + skips;
    }

    private const string GatherNotice = "gather-notice";

    /// <summary>What the player reads the first time they let another plugin gather for them. It counts for every plan after that.</summary>
    private void DrawGatherNotice()
    {
        var open = true;
        using var question = Question.Ask(GatherNotice, GatherPage.Title, 460, ref open);
        if (!question)
        {
            // Closed without an answer.
            gathersOnce = plugin.Configuration.GatheringNoticed ? gathersOnce : null;
            return;
        }

        Question.Tell(GatherPage.Does);
        ImGuiHelpers.ScaledDummy(2f);
        Question.Tell(GatherPage.WayBack);
        if (Question.Answers(("Cancel", Answer.Plain), ("Gather for me", Answer.Next)) is not { } answer)
        {
            return;
        }

        Question.Close();
        if (answer == 0)
        {
            gathersOnce = null;
            return;
        }

        plugin.Configuration.GatheringNoticed = true;
        plugin.SaveConfiguration();
    }

    /// <summary>
    /// Who buys a plan's supplies. Without automatic shopping its own notice comes first, and whoever doesn't agree to that
    /// keeps buying themselves. Returns the choice when it has changed.
    /// </summary>
    private bool? DrawSupplyChoice(string id, bool shops)
    {
        var which = shops ? 1 : 0;
        if (!Widgets.Segmented(id, ["I'll buy them", "Buy them for me"], ref which) || (which == 1) == shops)
        {
            return null;
        }

        if (which == 1 && !plugin.Supplies.CanBuy)
        {
            plugin.ShowShoppingBeta(fromSwitch: true);
        }

        return which == 1;
    }

    /// <summary>How a plan fertilises its crops. Returns the choice when it has changed.</summary>
    private CrossFeeding? DrawFeedChoice(string id, CrossFeeding feeds)
    {
        var meal = plugin.Crops.Name(TendPlan.Fertilizer);
        var which = (int)feeds;
        return !Widgets.SegmentSwitch(id, FeedChoices(meal), ref which) || which == (int)feeds ? null : (CrossFeeding)which;
    }

    // In the order of CrossFeeding.
    private static Widgets.Segment[] FeedChoices(string meal) =>
    [
        new("None"),
        new("Each visit", Tip: $"One {meal} for each crop when it's watered, at most one a day."),
        new("First 10 hours", Tip: $"One {meal} an hour in a crop's first ten hours. That saves the most time, but someone has to be there every hour."),
    ];

    /// <summary>What the plan may cost, and how its supplies come in. Returns how tall it is.</summary>
    /// <param name="bought">Whether buying the crops is shown, and this is about growing them instead.</param>
    private float DrawGrowTerms(Lettering pen, CrossChoice choice, CrossWay way, GrowWish wish, float width, DateTimeOffset now, bool bought = false)
    {
        const float Pad = 20;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var room = width - (2 * Pad);
        var y = Pad;
        var any = false;

        // One that keeps growing has its limit, its lists and its figures by the month and the week.
        var flow = way.Dates?.Flow;
        var field = flow is null ? 150f : 130f;

        // The player's own limit counts for buying too.
        if (!bought || growLimit is not null)
        {
            any = true;
            Ask(pen.Write(fonts.Stat, Pad, y - 1, 22.5f, Theme.Pale, "Spending limit"), y + 10.5f, GardenChoice.Limit);
            y += 31;
            var gil = growTyped ?? GrowLimitOf(way);
            ImGui.SetCursorScreenPos(pen.At(Pad, y));
            using (new Widgets.Buttons(31))
            {
                if (Widgets.GilInput("##grow-limit", ref gil, field * scale))
                {
                    growTyped = gil;
                }
            }

            // The ways are only worked out again once it's all typed. Nothing typed, or the same, means the plan's own.
            if (growTyped is { } typed && !ImGui.IsItemActive())
            {
                growLimit = typed == 0 || typed == GrowRoomOf(way) ? null : typed;
                growTyped = null;
            }

            var tall = ImGui.GetItemRectSize().Y / scale;
            pen.Write(fonts.Body, Pad + field + 11, y, tall, Theme.Text, flow is null ? "gil in all" : "gil a month");
            y += tall + 6;
            var says = flow is not null ? KeepPage.Spends(flow, GrowLimitOf(way))
                : !bought && GrowLimitOf(way) < way.Spend ? new("Less than the estimated cost, so the plan will soon need your OK.", Tone.Attention)
                : new StatusText("The plan asks you before it goes over.", Tone.Plain);
            y = Lines(says.Words, y, says.Tone == Tone.Plain ? Theme.Muted : Theme.Of(says.Tone)) + 13;
            DrawGuideAnswer(GardenChoice.Limit, flow is not null ? says.Words : $"It's likely to cost {CrossPage.Nearly(way.Spend)} gil, so its limit starts at {GrowRoomOf(way):N0}.");
        }

        if (!bought)
        {
            Section("Supplies", GardenChoice.Supplies);
            using (new Widgets.Buttons(28))
            {
                ImGui.SetCursorScreenPos(pen.At(Pad, y + 1));
                if (DrawSupplyChoice("grow-supplies", GrowShops) is { } shops)
                {
                    growShops = shops;
                }

                y += (ImGui.GetItemRectSize().Y / scale) + 8;
            }

            var stage = GrowStage(choice, way, wish with { Limit = GrowLimitOf(way) }, now);
            var supplies = flow is null ? GrowPage.Supplies(stage, Offers) : KeepPage.Supplies(stage, Offers);
            y = Lines(supplies, y, Theme.Muted) + 13;
            DrawGuideAnswer(GardenChoice.Supplies, supplies);

            SeedOffer Offers(uint item) => plugin.CrossPlans.Offer(item, 0).For(wish.Gathers);
        }

        if (flow is not null)
        {
            Section("Pause by itself", GardenChoice.Enough);
            using (new Widgets.Buttons(28))
            {
                DrawEnough("grow-enough", wish.Aim, ref growPauses, GrowEnoughOf(flow), n => growEnough = n, pen, Pad, y + 1, room);
                y += 36;
            }

            y = Lines(KeepPage.Pauses, y, Theme.Muted) + 13;
            DrawGuideAnswer(GardenChoice.Enough, string.Empty);
        }

        if (!bought)
        {
            Section("Fertiliser", GardenChoice.Feeds);
            var known = choice.Feeds == wish.Feeds;
            using (new Widgets.Buttons(28))
            {
                ImGui.SetCursorScreenPos(pen.At(Pad, y + 1));
                if (DrawFeedChoice("grow-feeds", known || wish.Feeds == CrossFeeding.Worth ? way.Strategy.Feeds : wish.Feeds) is { } feeds)
                {
                    plugin.Configuration.CrossFeeds = feeds;
                    plugin.SaveConfigurationSoon();
                }

                y += (ImGui.GetItemRectSize().Y / scale) + 8;
            }

            var meal = plugin.Crops.Name(TendPlan.Fertilizer);
            var does = known && GrowOther(way, wish, now) is { } other ? flow is null ? GrowPage.Feeding(way, other, meal) : KeepPage.Feeding(way, other, meal) : "Calculating dates…";
            y = Lines(does, y, Theme.Muted) + 13;
            DrawGuideAnswer(GardenChoice.Feeds, does);
        }

        var (title, about) = GrowPage.Gathering(choice, way, wish.Gathers, GrowForMe ? [.. way.CanGather.Select(n => (n.Item, plugin.Crops.Name(n.Item), plugin.Crops.AppearsAt(n.Item)))] : null);
        if (title.Length > 0)
        {
            Section(bought ? "Growing them instead" : title, GardenChoice.Gather);
            using (new Widgets.Buttons(28))
            {
                ImGui.SetCursorScreenPos(pen.At(Pad, y + 1));
                if (DrawGatherChoice("cross-gather", !wish.Gathers ? 0 : GrowForMe ? 2 : 1, way.CanGather.Count == 1 ? "Buy it" : "Buy them") is { } gathers)
                {
                    (plugin.Configuration.CrossGathers, plugin.Configuration.CrossGathersForMe) = (gathers > 0, gathers == 2);
                    plugin.SaveConfigurationSoon();
                }

                y += (ImGui.GetItemRectSize().Y / scale) + 8;
            }

            y = Lines(bought ? $"{title}. {about}" : about, y, Theme.Muted) + 13;
            DrawGuideAnswer(GardenChoice.Gather, about);
        }

        return y + Pad - 13;

        // What it does and when it's worth it, right beside it.
        void Ask(float after, float middle, GardenChoice what) => DrawGuideMark(pen, after + 17, middle, what);

        void Section(string name, GardenChoice what)
        {
            if (any)
            {
                Widgets.Rule(pen.At(Pad, y), room * scale);
                y += 13;
            }

            // The first one is the card's title.
            Ask(pen.Write(any ? fonts.Strong : fonts.Stat, Pad, y - (any ? 0 : 1), any ? 21 : 22.5f, any ? Theme.Text : Theme.Pale, pen.Fit(any ? fonts.Strong : fonts.Stat, name, room - 28)), y + 10.5f, what);
            y += any ? 24 : 30;
            any = true;
        }

        float Lines(string words, float from, Vector4 ink)
        {
            foreach (var line in pen.Wrap(fonts.Note, words, room))
            {
                pen.Write(fonts.Note, Pad, from, 18.9f, ink, line);
                from += 18.9f;
            }

            return from;
        }
    }

    /// <summary>Today without any garden: what's needed for one, and that a plan can be made before.</summary>
    private void DrawNoGarden()
    {
        const float Card = 400;
        if (!GoesOn("gardens"))
        {
            return;
        }

        plugin.CrossPlans.CropPrices.Want([Crops.Find(GrowAim.Target)!.Item, GrowPage.DeluxePatch]);
        var scale = ImGuiHelpers.GlobalScale;
        DrawScroll("##no-garden", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            Space(26);
            using (plugin.Fonts.Heading.Push())
            {
                Widgets.CentredText(Theme.Pale, "No garden yet");
            }

            Space(6);
            Widgets.CentredText(Theme.Muted, "Stand in the yard of a home with a garden patch, or go inside one with a flowerpot, and it shows up here. You can plan before that.");
            if (plugin.Crops.Crosses.Crossed.Any())
            {
                Space(14);
                DrawFirstPlan();
            }

            Space(22);
            var room = ImGui.GetContentRegionAvail().X / scale;
            var wide = Math.Min(room, Card);
            var at = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            var pen = new Lettering(draw, at + new Vector2(MathF.Round((room - wide) / 2 * scale), 0));
            draw.ChannelsSplit(2);
            draw.ChannelsSetCurrent(1);
            float tall;
            using (Theme.OnPanel())
            {
                tall = DrawGrowFirst(pen, wide);
            }

            draw.ChannelsSetCurrent(0);
            CardGround(pen, wide, tall);
            draw.ChannelsMerge();
            ImGui.SetCursorScreenPos(at);
            ImGui.Dummy(new Vector2(room, tall + 16) * scale);
        });
    }

    /// <summary>What a player needs before they can plant their first cross. Returns how tall it is.</summary>
    private float DrawGrowFirst(Lettering pen, float width)
    {
        const float Pad = 20, Circle = 22, Shop = 28;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var plans = plugin.CrossPlans;
        var (from, room) = (Pad + Circle + 11, width - (2 * Pad) - Circle - 11);
        var y = Pad;

        // They have a patch, but automatic gardening isn't to plant there.
        var closed = plans.Homes.Where(h => h.Garden is { } garden && garden.Planters.Exists(p => p.Kind != PlanterKind.Flowerpot)).ToList();
        if (closed.Count > 0)
        {
            pen.Write(fonts.Stat, Pad, y - 1, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, "No garden to plant in", width - (2 * Pad)));
            y = Lines(fonts.Body, $"Automatic gardening may not plant in {GoalWords.Listed([.. closed.Select(h => HomeText.Name(h))])}. You can change that on the garden's page.", Pad, y + 31, width - (2 * Pad), 21, Theme.Text) + 10;
            using var low = new Widgets.Buttons(Shop);
            ImGui.SetCursorScreenPos(pen.At(Pad, y));
            if (Widgets.IconTextButton(FontAwesomeIcon.Seedling, $"Open {HomeText.Name(closed[0])}##grow-open"))
            {
                OpenGarden(closed[0]);
            }

            return y + Shop + Pad;
        }

        pen.Write(fonts.Stat, Pad, y - 1, 22.5f, Theme.Pale, "First, a garden patch");
        y += 33;
        var steps = GrowPage.First(plans.Homes, HouseSize, plugin.Sources.GilPrice(GrowPage.DeluxePatch), plans.CropPrices.Of(GrowPage.DeluxePatch).ToBuy, plans.Owned(GrowPage.DeluxePatch));
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (i > 0)
            {
                Widgets.Rule(pen.At(Pad, y), (width - (2 * Pad)) * scale);
                y += 12;
            }

            var middle = pen.At(Pad + (Circle / 2), y + (Circle / 2));
            if (step.Done)
            {
                draw.AddCircleFilled(middle, Circle / 2 * scale, ImGui.GetColorU32(Theme.Good));
                pen.Icon(FontAwesomeIcon.Check, Pad + (Circle / 2), y + (Circle / 2), 10, Theme.OnAccent);
            }
            else
            {
                var number = $"{i + 1}";
                draw.AddCircle(middle, (Circle / 2 * scale) - (scale / 2), ImGui.GetColorU32(Theme.Middle), 0, 1.5f * scale);
                pen.Write(fonts.NoteStrong, Pad + ((Circle - pen.Width(fonts.NoteStrong, number)) / 2), y, Circle, Theme.Text, number);
            }

            pen.Write(fonts.Strong, from, y, Circle, Theme.Text, pen.Fit(fonts.Strong, step.Title, room));
            y = Lines(fonts.Note, step.About, from, y + Circle, room, 18.9f, Theme.Muted) + 13;
            if (i == 1 && !step.Done)
            {
                const string Add = "Add to Shopping";
                using var low = new Widgets.Buttons(Shop);
                ImGui.SetCursorScreenPos(pen.At(from, y - 6));
                var clicked = Widgets.IconTextButton(FontAwesomeIcon.ShoppingCart, $"{Add}##grow-patch");
#if TEST_COMMANDS
                Qa.TestHook.Press("cross.patch", ref clicked);
#endif
                if (clicked)
                {
                    ShopFor("Garden patch", [(GrowPage.DeluxePatch, 1)]);
                }

                y += Shop + 6;
            }
        }

        Widgets.Rule(pen.At(Pad, y), (width - (2 * Pad)) * scale);
        return Lines(fonts.Note, "Flowerpots can't crossbreed, so a room or an apartment alone isn't enough. A shared or Free Company garden works too.", Pad, y + 11, width - (2 * Pad), 18.9f, Theme.Muted) + Pad - 6;

        float Lines(Dalamud.Interface.ManagedFontAtlas.IFontHandle font, string words, float x, float top, float wide, float line, Vector4 ink)
        {
            foreach (var part in pen.Wrap(font, words, wide))
            {
                pen.Write(font, x, top, line, ink, part);
                top += line;
            }

            return top;
        }
    }
}
