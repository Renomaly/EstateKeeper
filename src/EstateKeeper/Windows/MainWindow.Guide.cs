using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>
/// Gardening's Guide: what the player's own gardens could do better, how gardening works, and what every choice does
/// ("players would benefit from an ingame explanation (not hidden away in settings)", Renomaly, 2026-12-26, who approved the
/// mock-ups the same day). The topics are in MainWindow.GuideTopics.cs, the choices in MainWindow.GuideChoices.cs.
/// </summary>
internal sealed partial class MainWindow
{
    // How long the Guide says what it has just done, in milliseconds.
    private const long GuideDidMs = 8_000;

    private enum GuidePart
    {
        Gardens,
        Topics,
        Choices,
    }

    // Which part is open, or null until the page was. Someone without a garden starts with how it works.
    private GuidePart? guidePart;

    // In a small window a topic or a choice opens over the list.
    private bool guideOpen;
    private (string Words, long At)? guideDid;

    private static HeaderWords GuideWords => new("Guide", "Get the most from your gardens", "Your gardens");

    private static FontAwesomeIcon IconOf(GardenAdvice advice) => advice.Kind switch
    {
        AdviceKind.Larger => advice.Here ? FontAwesomeIcon.ExchangeAlt : FontAwesomeIcon.ShoppingCart,
        AdviceKind.Patch => FontAwesomeIcon.ShoppingCart,
        AdviceKind.Harvest => FontAwesomeIcon.Bell,
        AdviceKind.Fertilise => FontAwesomeIcon.Flask,
        _ => FontAwesomeIcon.Seedling,
    };

    private void DrawGuide(DateTimeOffset now)
    {
        if (!GoesOn("guide"))
        {
            return;
        }

        const float Gap = 32;
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var small = SmallWindow || width < 900;
        var part = guidePart ??= plugin.CrossPlans.Homes.Any(h => h.Garden is { Any: true }) ? GuidePart.Gardens : GuidePart.Topics;
        if (!(small && guideOpen))
        {
            part = DrawGuideParts(part, small);
        }

        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (14 * scale);
        if (part == GuidePart.Choices)
        {
            DrawGuideChoicesPart(width, small, bottom, now);
            return;
        }

        // Each topic is scrolled by itself.
        DrawScroll($"##guide-{part}-{(part == GuidePart.Topics && (guideOpen || !small) ? guideTopic : string.Empty)}", bottom, () =>
        {
            if (small)
            {
                if (part == GuidePart.Gardens)
                {
                    DrawGuideAdvice(width, true, now);
                    Space(18);
                    DrawGuideSpace(width, now);
                }
                else if (guideOpen)
                {
                    DrawGuideTopic(width, card: false);
                }
                else
                {
                    DrawGuideTopics(width, small);
                }

                Space(12);
                return;
            }

            var at = ImGui.GetCursorScreenPos();
            var left = part == GuidePart.Topics ? Math.Clamp(width * 0.27f, 304, 330) : width - 380 - Gap;
            ImGui.BeginGroup();
            if (part == GuidePart.Topics)
            {
                DrawGuideTopics(left, small);
            }
            else
            {
                DrawGuideAdvice(left, false, now);
            }

            ImGui.EndGroup();
            ImGui.SetCursorScreenPos(at + new Vector2((left + Gap) * scale, 0));
            ImGui.BeginGroup();
            if (part == GuidePart.Topics)
            {
                DrawGuideTopic(width - left - Gap, card: true);
            }
            else
            {
                DrawGuideSpace(380, now);
            }

            ImGui.EndGroup();
            Space(12);
        });
    }

    /// <summary>The Guide's three parts, and beside them what the open one is about, or the search among the choices.</summary>
    private GuidePart DrawGuideParts(GuidePart part, bool small)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        string[] parts = small ? ["Your gardens", "How to garden", "Choices"] : ["For your gardens", "How to garden", "Every choice"];
        var chosen = (int)part;
        Widgets.Segmented("guide-part", parts, ref chosen);
#if TEST_COMMANDS
        for (var i = 0; i < parts.Length; i++)
        {
            var clicked = false;
            Qa.TestHook.Press($"guide.part.{(GuidePart)i}".ToLowerInvariant(), ref clicked, selected: chosen == i);
            chosen = clicked ? i : chosen;
        }
#endif
        if (chosen != (int)part)
        {
            (guidePart, guideOpen) = ((GuidePart)chosen, false);
        }

        var after = (Widgets.SegmentSwitchWidth([.. parts.Select(p => new Widgets.Segment(p))]) / scale) + 14;
        if (!small && part == GuidePart.Choices)
        {
            ImGui.SetCursorScreenPos(start + new Vector2(after * scale, 0));
            ImGui.SetNextItemWidth(290 * scale);
            Widgets.SearchField("##guide-find", "Search choices", ref guideFind, 40);
        }
        else if (!small)
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), start);
            var room = (ImGui.GetContentRegionAvail().X / scale) - after;
            pen.Write(plugin.Fonts.Note, after, 0, 32, Theme.Muted, pen.Fit(plugin.Fonts.Note, part == GuidePart.Gardens ? "Worked out from your own gardens, supplies and plans" : "Everything about gardening, from your first seed on", room));
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, 46 * scale));
        return (GuidePart)chosen;
    }

    /// <summary>What would help most, the best first.</summary>
    private void DrawGuideAdvice(float width, bool small, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var (_, advice, hidden) = plugin.Adviser.Now(now);
        var after = pen.Write(fonts.Stat, 0, 0, 24, Theme.Pale, "Suggestions") + 13;
        if (guideDid is { } did && Environment.TickCount64 - did.At < GuideDidMs)
        {
            pen.Icon(FontAwesomeIcon.Check, after + 6, 12.5f, 11, Theme.Good);
            pen.Write(fonts.NoteStrong, after + 18, 1, 24, Theme.Good, pen.Fit(fonts.NoteStrong, did.Words, width - after - 18));
        }
        else if (advice is { Count: > 1 })
        {
            pen.Write(fonts.Note, after, 1, 24, Theme.Muted, pen.Fit(fonts.Note, ["The most helpful comes first", "Most helpful first"], width - after));
        }

        var y = 32f;
        GardenAdvice? hides = null;
        for (var i = 0; i < (advice?.Count ?? 0); i++)
        {
            y = DrawGuideRow(pen, advice![i], i, y, width, small, now, ref hides);
        }

        if (hides is not null)
        {
            plugin.Adviser.Hide(hides);
            plugin.SaveConfigurationSoon();
        }

        Widgets.Rule(pen.At(0, y), width * scale);
        y += 10;
        var known = plugin.CrossPlans.Homes.Any(h => h.Garden is { Any: true });
        if (advice is not { Count: > 0 })
        {
            var says = !known ? "EstateKeeper doesn't know a garden of yours yet. Once it does, you'll find suggestions here." : advice is null ? "Looking at your gardens…" : "Nothing to suggest. Your gardens are in good use.";
            Write(says, fonts.Body, 21, Theme.Text);
            y += 6;
        }
        else
        {
            Write("Nothing changes until you choose it.", fonts.Note, 18.9f, Theme.Muted);
        }

        if (!known)
        {
            ImGui.SetCursorScreenPos(pen.At(0, y));
            var first = Widgets.LinkText("Start with your first garden##guide-first");
#if TEST_COMMANDS
            Qa.TestHook.Press("guide.first", ref first);
#endif
            if (first)
            {
                OpenGuide(GuidePart.Topics);
                guideTopic = FirstTopic;
            }

            y += 24;
        }

        if (hidden > 0)
        {
            ImGui.SetCursorScreenPos(pen.At(0, y + 3));
            var show = Widgets.LinkText($"Show {HeaderWords.Counted(hidden, "hidden suggestion")}##guide-hidden", quiet: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("guide.hidden", ref show);
#endif
            if (show)
            {
                plugin.Adviser.ShowAll();
                plugin.SaveConfigurationSoon();
            }

            y += 27;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);

        void Write(string words, Dalamud.Interface.ManagedFontAtlas.IFontHandle font, float line, Vector4 ink)
        {
            foreach (var part in pen.Wrap(font, words, width))
            {
                pen.Write(font, 0, y, line, ink, part);
                y += line;
            }
        }
    }

    // One suggestion: the home, what to do, what it's worth, and the button that does it. Returns where it ends.
    private float DrawGuideRow(Lettering pen, GardenAdvice advice, int i, float y, float width, bool small, DateTimeOffset now, ref GardenAdvice? hides)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var says = GuidePage.Says(advice, plugin.Crops.Names, plugin.Crops.Name);
        Widgets.Rule(pen.At(0, y), width * scale);
        var picture = small ? new Vector2(45, 29) : new Vector2(76, 50);
        var top = y + 15;
        DrawHomePicture(advice.Home, pen.At(0, top + 1), picture);
        var from = picture.X + (small ? 12 : 18);
        var gains = small ? 0 : 150f;
        var room = width - from - gains - (small ? 0 : 22);
        foreach (var line in pen.Wrap(fonts.Strong, says.Title, room))
        {
            pen.Write(fonts.Strong, from, top - 2, 21, Theme.Text, line);
            top += 21;
        }

        if (small)
        {
            var x = pen.Write(fonts.NoteStrong, from, top, 20, Theme.Estimate, says.Gain) + 5;
            pen.Write(fonts.Note, x, top, 20, Theme.Muted, pen.Fit(fonts.Note, says.Of, width - x));
            top += 24;
        }
        else
        {
            pen.Right(fonts.Stat, width, y + 13, 24, Theme.Estimate, pen.Fit(fonts.Stat, says.Gain, gains + 16));
            pen.Right(fonts.Note, width, y + 37, 18.9f, Theme.Muted, pen.Fit(fonts.Note, says.Of, gains + 16));
        }

        foreach (var line in pen.Wrap(fonts.Note, says.Why, room))
        {
            pen.Write(fonts.Note, from, top, 19.5f, Theme.Muted, line);
            top += 19.5f;
        }

        top = Math.Max(top, y + 15 + (small ? 0 : picture.Y - 14)) + 9;
        using (new Widgets.Buttons(28))
        {
            ImGui.SetCursorScreenPos(pen.At(from, top));
            var clicked = i == 0 ? Widgets.PrimaryButton($"{says.Does}##guide-{advice.Key}", new Vector2(0, 28 * scale), IconOf(advice)) : Widgets.IconTextButton(IconOf(advice), $"{says.Does}##guide-{advice.Key}");
#if TEST_COMMANDS
            Qa.TestHook.Press($"guide.does.{advice.Kind}.{HomeText.Name(advice.Home)}".ToLowerInvariant(), ref clicked, $"{says.Title}: {says.Gain}");
#endif
            var next = from + (ImGui.GetItemRectSize().X / scale) + 16;
            var tall = ImGui.GetItemRectSize().Y / scale;
            ImGui.SetCursorScreenPos(pen.At(next, top + 4));
            var not = Widgets.LinkText($"Not for me##guide-{advice.Key}", quiet: true);
#if TEST_COMMANDS
            Qa.TestHook.Press($"guide.not.{advice.Kind}.{HomeText.Name(advice.Home)}".ToLowerInvariant(), ref not);
#endif
            hides = not ? advice : hides;
            top += tall;
            if (clicked)
            {
                Follow(advice, now);
            }
        }

        return top + 16;
    }

    /// <summary>Does what a suggestion says.</summary>
    private void Follow(GardenAdvice advice, DateTimeOffset now)
    {
        switch (advice)
        {
            case { Kind: AdviceKind.Beds, Use: { } use }:
                use.AlsoIn(advice.Home.Id);
                plugin.CrossPlans.Changed(now);
                GardenChanged();
                Did($"Added to {CrossPage.TitleOf(use, plugin.Crops.Names)}");
                break;
            case { Kind: AdviceKind.Beds }:
                OpenPage(MainTab.GrowNew);
                break;
            case { Kind: AdviceKind.Pots }:
                OpenGarden(advice.Home);
                break;
            case { Kind: AdviceKind.Larger, Here: true }:
                OpenGarden(advice.Home);
                AskSwap(advice);
                break;
            case { Kind: AdviceKind.Patch or AdviceKind.Larger }:
                ShopFor("Garden patch", [(GrowPage.DeluxePatch, 1)]);
                break;
            case { Kind: AdviceKind.Harvest }:
                if (plugin.Configuration.GardenHarvest == HarvestReminder.Off)
                {
                    plugin.Configuration.GardenHarvest = HarvestReminder.EachCrop;
                    plugin.SaveConfiguration();
                }

                if (advice.Home.Garden is { NoReminders: true } garden)
                {
                    garden.NoReminders = false;
                    GardenChanged();
                }

                Did("You'll be reminded when a crop is ready");
                break;
            default:
                plugin.Configuration.GardeningFertilizes = true;
                plugin.SaveConfiguration();
                Did("Each round now fertilises too");
                break;
        }

        plugin.Adviser.Changed();

        void Did(string words) => guideDid = (words, Environment.TickCount64);
    }

    private void OpenGuide(GuidePart part)
    {
        (guidePart, guideOpen) = (part, part != GuidePart.Gardens);
        OpenPage(MainTab.Guide);
    }

#if QA_BUILD
    /// <summary>Gets what the Guide shows, for DalamudQA: its part, the topic and the choice that are open, every suggestion with what it's worth, and how well each home's beds were used.</summary>
    internal object? QaGuide => page != MainTab.Guide ? null : plugin.Adviser.Now(plugin.GardenTime.Now) is var now ? new
    {
        part = $"{guidePart}",
        topic = guideTopic,
        choice = $"{guideChoice}",
        suggestions = now.Advice?.Select(a => (a, GuidePage.Says(a, plugin.Crops.Names, plugin.Crops.Name))).Select(s => new { kind = $"{s.a.Kind}", home = HomeText.Name(s.a.Home), title = s.Item2.Title, why = s.Item2.Why, gain = $"{s.Item2.Gain} {s.Item2.Of[0]}", does = s.Item2.Does }),
        hidden = now.Hidden,
        used = GuidePage.Percent(now.Facts.Space.Share),
        homes = now.Facts.Space.Homes.Select(h => new { name = HomeText.Name(h.Home), has = GuidePage.Has(h), used = GuidePage.Percent(h.Share), harvests = h.Harvests, waitedHours = Math.Round(h.Wait.TotalHours, 1) }),
    }
    : null;

#endif
    /// <summary>How much of the time something grew in the player's beds, home by home.</summary>
    private void DrawGuideSpace(float width, DateTimeOffset now)
    {
        const float Pad = 20;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var space = plugin.Adviser.Now(now).Facts.Space;
        var end = width - Pad;
        var note = pen.Wrap(fonts.Note, space.Homes.Count == 0
            ? "Once your beds have been known for a few days, you'll see here how much of the time something grew in them."
            : "Counts the days something was growing in each bed and flowerpot. A ripe crop that waits doesn't count, because the bed could be growing the next one.", end - Pad);
        var tall = (space.Homes.Count == 0 ? 52 : 98 + (space.Homes.Count * 55) + 11) + (note.Count * 19.5f) + Pad;
        CardGround(pen, width, tall);
        using var panel = Theme.OnPanel();
        pen.Write(fonts.Stat, Pad, 18, 24, Theme.Pale, "Growing space");
        var y = 52f;
        if (space.Homes.Count > 0)
        {
            pen.Right(fonts.Note, end, 18, 24, Theme.Muted, $"last {HeaderWords.Counted(space.Days, "day")}");
            var after = pen.Write(fonts.Heading, Pad, 52, 32, Theme.Text, GuidePage.Percent(space.Share)) + 10;
            pen.Write(fonts.Body, after, 54, 32, Theme.Text, pen.Fit(fonts.Body, ["of the time something grew", "in use"], end - after));
            y = 98;
        }

        foreach (var home in space.Homes)
        {
            var share = GuidePage.Percent(home.Share);
            Widgets.Rule(pen.At(Pad, y), (end - Pad) * scale);
            var to = pen.Right(fonts.NoteStrong, end, y + 8, 21, home.Share <= 0 ? Theme.Attention : Theme.Text, share) - 10;
            var name = pen.Write(fonts.Strong, Pad, y + 8, 21, Theme.Text, pen.Fit(fonts.Strong, HomeText.Name(home.Home), to - Pad)) + 9;
            if (to - name > 40)
            {
                pen.Write(fonts.Note, name, y + 8, 21, Theme.Muted, pen.Fit(fonts.Note, GuidePage.Has(home), to - name));
            }

            draw.AddRectFilled(pen.At(Pad, y + 36), pen.At(end, y + 42), ImGui.GetColorU32(Theme.Surface2), 3 * scale);
            if (home.Share > 0)
            {
                draw.AddRectFilled(pen.At(Pad, y + 36), pen.At(Pad + Math.Max(6, (float)((end - Pad) * home.Share)), y + 42), ImGui.GetColorU32(Theme.Good), 3 * scale);
            }

            y += 55;
        }

        if (space.Homes.Count > 0)
        {
            Widgets.Rule(pen.At(Pad, y), (end - Pad) * scale);
            y += 11;
        }

        foreach (var line in note)
        {
            pen.Write(fonts.Note, Pad, y, 19.5f, Theme.Muted, line);
            y += 19.5f;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    /// <summary>The best suggestion, under what's due today (Renomaly approved the mock-up, 2026-12-26).</summary>
    private void DrawGuideHint(float width, DateTimeOffset now)
    {
        if (plugin.Adviser.Now(now).Advice is not [var advice, ..] all)
        {
            return;
        }

        const float Pad = 17;
        Space(18);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var room = width - (2 * Pad) - 24;
        var says = GuidePage.Says(advice, plugin.Crops.Names, plugin.Crops.Name);
        var title = pen.Wrap(fonts.Strong, says.Title, room);
        var lines = pen.Wrap(fonts.Note, says.Brief, room);
        var link = all.Count == 1 ? "Open the Guide" : $"All {all.Count} suggestions";
        using var buttons = new Widgets.Buttons(28);
        var beside = Widgets.IconTextButtonWidth(IconOf(advice), says.Does) + Widgets.LinkWidth(link) + (14 * scale) <= room * scale;
        var tall = 14 + (title.Count * 22) + 1 + (lines.Count * 19.5f) + 10 + 28 + (beside ? 0 : 27) + 15;
        CardGround(pen, width, tall);
        using var panel = Theme.OnPanel();
        var y = 14f;
        pen.Icon(FontAwesomeIcon.Lightbulb, Pad + 7, y + 11, 14, Theme.Estimate);
        foreach (var line in title)
        {
            pen.Write(fonts.Strong, Pad + 24, y, 22, Theme.Text, line);
            y += 22;
        }

        y += 1;
        foreach (var line in lines)
        {
            pen.Write(fonts.Note, Pad + 24, y, 19.5f, Theme.Muted, line);
            y += 19.5f;
        }

        y += 10;
        ImGui.SetCursorScreenPos(pen.At(Pad + 24, y));
        var clicked = Widgets.IconTextButton(IconOf(advice), $"{says.Does}##guide-hint");
        ImGui.SetCursorScreenPos(beside ? pen.At(width - Pad - (Widgets.LinkWidth(link) / scale), y + 4) : pen.At(Pad + 24, y + 33));
        var opens = Widgets.LinkText($"{link}##guide-hint", quiet: true);
#if TEST_COMMANDS
        Qa.TestHook.Press("gardens.hint", ref clicked, says.Title);
        Qa.TestHook.Press("gardens.hint-all", ref opens);
#endif
        if (clicked)
        {
            Follow(advice, now);
        }
        else if (opens)
        {
            OpenGuide(GuidePart.Gardens);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall) * scale);
    }
}
