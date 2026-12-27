using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>
/// "How to garden" in the Guide: eight topics, from the first seed on (Renomaly approved the mock-ups, 2026-12-26). Their words
/// are <see cref="GuideTopics"/>.
/// </summary>
internal sealed partial class MainWindow
{
    // The topic to start with.
    private const string FirstTopic = "first";

    private string guideTopic = FirstTopic;
    private (long? Onion, bool Tends, IReadOnlyList<GuideTopic> Topics)? guideTopics;

    // How tall a topic was when it was drawn last, for the ground under it.
    private readonly Dictionary<string, float> guideTalls = [];

    private IReadOnlyList<GuideTopic> TopicsNow
    {
        get
        {
            var item = Crops.Find(OnionCrop)!.Item;
            plugin.CrossPlans.CropPrices.Want([item]);
            var (onion, tends) = (plugin.CrossPlans.CropPrices.Of(item).ToBuy, plugin.Gardener.Possible);
            if (guideTopics is not { } known || known.Onion != onion || known.Tends != tends)
            {
                guideTopics = known = (onion, tends, GuideTopics.All(plugin.Crops.Names, onion, tends));
            }

            return known.Topics;
        }
    }

    private static FontAwesomeIcon IconOf(GuideTopic topic) => topic.Name switch
    {
        FirstTopic => FontAwesomeIcon.Flag,
        "patches" => FontAwesomeIcon.Th,
        "watering" => FontAwesomeIcon.Tint,
        "soils" => FontAwesomeIcon.LayerGroup,
        "flowerpots" => FontAwesomeIcon.Leaf,
        "fertiliser" => FontAwesomeIcon.Clock,
        "crossbreeding" => FontAwesomeIcon.Seedling,
        _ => FontAwesomeIcon.Coins,
    };

    private void DrawGuideTopics(float width, bool small)
    {
        const float Row = 58;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var y = 0f;
        var before = false;
        foreach (var topic in TopicsNow)
        {
            var (min, max) = (pen.At(small ? 0 : -10, y), pen.At(width, y + Row));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##guide-topic-{topic.Name}", max - min);
            var chosen = !small && topic.Name == guideTopic;
#if TEST_COMMANDS
            Qa.TestHook.Press($"guide.topic.{topic.Name}", ref clicked, chosen);
#endif
            var hovered = ImGui.IsItemHovered();
            if (chosen || hovered)
            {
                ImGui.SetMouseCursor(hovered ? ImGuiMouseCursor.Hand : ImGui.GetMouseCursor());
                draw.AddRectFilled(min, max, ImGui.GetColorU32(chosen ? Theme.Surface2 : Theme.Surface), 10 * scale);
            }

            if (!chosen && !before)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
            }

            Widgets.Outline(min, max, 10 * scale);
            pen.Icon(IconOf(topic), 11, y + (Row / 2), 15, chosen ? Theme.Text : Theme.Muted);
            pen.Write(fonts.Strong, 36, y + 9, 21, Theme.Text, pen.Fit(fonts.Strong, topic.Title, width - 60));
            pen.Write(fonts.Note, 36, y + 30, 18.9f, Theme.Muted, pen.Fit(fonts.Note, topic.About, width - 60));
            pen.Icon(FontAwesomeIcon.ChevronRight, width - 12, y + (Row / 2), 10, Theme.Muted);
            if (clicked)
            {
                (guideTopic, guideOpen) = (topic.Name, small);
            }

            before = chosen;
            y += Row;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    /// <summary>One topic, in words for someone who has never planted anything.</summary>
    private void DrawGuideTopic(float width, bool card)
    {
        var pad = card ? 24f : 0;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var topic = TopicsNow.FirstOrDefault(t => t.Name == guideTopic) ?? TopicsNow[0];
        if (!card)
        {
            DrawGuideBack("All topics");
        }

        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        if (card)
        {
            CardGround(pen, width, guideTalls.GetValueOrDefault(topic.Name, 560));
        }

        using var panel = card ? Theme.OnPanel() : null;
        var end = width - pad;
        var y = card ? 20f : 0;
        pen.Write(fonts.Heading, pad, y, 30, Theme.Pale, topic.Title);
        y += 36;
        y = Lines(fonts.Body, topic.Intro, pad, y, end - pad, 21, Theme.Text) + 14;
        var beside = 0f;
        var low = y;
        foreach (var block in topic.Blocks)
        {
            if (block is GuidePatch patch)
            {
                (beside, low) = DrawGuidePatch(pen, patch, pad, y);
                if (width < 620)
                {
                    (beside, y) = (0, low + 18);
                }

                continue;
            }

            var from = pad + beside;
            if (block.Head.Length > 0)
            {
                pen.Write(fonts.Stat, from, y, 24, Theme.Pale, block.Head);
                y += 29;
            }

            y = block switch
            {
                GuideSteps steps => Steps(steps, from, y),
                GuidePoints points => Points(points, from, y),
                GuideTable table => Table(table, from, y),
                _ => y,
            } + 12;
        }

        // What EstateKeeper does about it.
        y = Math.Max(y, low + 14);
        var box = 20 + (pen.Wrap(fonts.Body, topic.Keeper, end - pad - 52).Count * 21f);
        draw.AddRectFilled(pen.At(pad, y), pen.At(end, y + box), ImGui.GetColorU32(Theme.Surface2), 10 * scale);
        pen.Icon(FontAwesomeIcon.Seedling, pad + 20, y + 20.5f, 14, Theme.Good);
        Lines(fonts.Body, topic.Keeper, pad + 40, y + 10, end - pad - 52, 21, Theme.Text);
        y += box;

        guideTalls[topic.Name] = y + pad;
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + pad) * scale);

        float Lines(Dalamud.Interface.ManagedFontAtlas.IFontHandle font, string words, float x, float top, float room, float line, Vector4 ink)
        {
            foreach (var part in pen.Wrap(font, words, room))
            {
                pen.Write(font, x, top, line, ink, part);
                top += line;
            }

            return top;
        }

        float Steps(GuideSteps steps, float from, float top)
        {
            var number = 1;
            foreach (var (title, words) in steps.Rows)
            {
                draw.AddCircleFilled(pen.At(from + 12, top + 12), 12 * scale, ImGui.GetColorU32(Theme.Surface3));
                pen.Write(fonts.NoteStrong, from + 12 - (pen.Width(fonts.NoteStrong, $"{number}") / 2), top, 24, Theme.Text, $"{number++}");
                pen.Write(fonts.Strong, from + 36, top + 1, 22, Theme.Text, pen.Fit(fonts.Strong, title, end - from - 36));
                top = Lines(fonts.Note, words, from + 36, top + 24, end - from - 36, 19.5f, Theme.Muted) + 11;
            }

            return top;
        }

        float Points(GuidePoints points, float from, float top)
        {
            foreach (var (title, words) in points.Rows)
            {
                Widgets.Rule(pen.At(from, top), (end - from) * scale);
                pen.Write(fonts.Strong, from, top + 9, 21, Theme.Text, title);
                top = card && end - from > 600 ? Lines(fonts.Note, words, from + 230, top + 10, end - from - 230, 19.5f, Theme.Text) + 9 : Lines(fonts.Note, words, from, top + 32, end - from, 19.5f, Theme.Muted) + 9;
            }

            return top;
        }

        float Table(GuideTable table, float from, float top)
        {
            var room = end - from;
            if (table.Columns.Count > 0)
            {
                var at = from;
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    pen.Write(fonts.Note, at, top, 20, Theme.Muted, table.Columns[i]);
                    at += table.Shares[i] * room;
                }

                top += 24;
            }

            var picture = table.Rows.Any(r => r.Item > 0) ? 42f : 0;
            foreach (var row in table.Rows)
            {
                Widgets.Rule(pen.At(from, top), room * scale);
                if (row.Item > 0)
                {
                    Widgets.PiecePicture(plugin.Crops.Icon(row.Item), pen.At(from, top + 7), 30 * scale);
                }

                var (x, tall) = (from, 0f);
                for (var i = 0; i < row.Cells.Length; i++)
                {
                    var cell = table.Shares[i] * room;
                    var into = i == 0 ? picture : 0;
                    var font = i == 0 ? fonts.Strong : fonts.Body;
                    var lines = pen.Wrap(font, row.Cells[i], cell - into - 10);
                    var first = top + (lines.Count == 1 && picture > 0 ? 12 : 9);
                    foreach (var line in lines)
                    {
                        pen.Write(font, x + into, first, 21, Theme.Text, line);
                        first += 21;
                    }

                    tall = Math.Max(tall, first - top + 9);
                    x += cell;
                }

                top += Math.Max(tall, picture > 0 ? 45 : 0);
            }

            return top + 3;
        }
    }

    // A patch planted for a new seed, with each bed's chance. Returns the room it takes and where it ends.
    private (float Wide, float Foot) DrawGuidePatch(Lettering pen, GuidePatch patch, float left, float top)
    {
        const float Tile = 82, Between = 7, Wide = (3 * Tile) + (2 * Between);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();

        // Round the patch, the way the game numbers its beds. What it gives is in the middle.
        int[] order = [1, 2, 3, 8, 0, 4, 7, 6, 5];
        for (var i = 0; i < order.Length; i++)
        {
            var bed = order[i];
            var (x, at) = (left + (i % 3 * (Tile + Between)), top + (i / 3 * (Tile + Between)));
            if (bed == 0)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(patch.Gives), pen.At(x + 20, at + 8), 42 * scale);
                var seeds = $"about {Math.Round(patch.Beds * patch.Chance):0}";
                pen.Write(fonts.Note, x + ((Tile - pen.Width(fonts.Note, seeds)) / 2), at + 54, 18.9f, Theme.Estimate, seeds);
                continue;
            }

            var first = bed == 1;
            draw.AddRectFilled(pen.At(x, at), pen.At(x + Tile, at + Tile), ImGui.GetColorU32(Theme.Surface2), 10 * scale);
            pen.Write(fonts.Note, x + 8, at + 4, 18, Theme.Muted, $"{bed}");
            Widgets.PiecePicture(plugin.Crops.Icon(bed % 2 == 1 ? patch.One : patch.Other), pen.At(x + 22, at + 14), 38 * scale);
            var says = first ? "first" : GuidePage.Percent(patch.Chance);
            var font = first ? fonts.Note : fonts.NoteStrong;
            pen.Write(font, x + ((Tile - pen.Width(font, says)) / 2), at + 57, 18.9f, first ? Theme.Muted : Theme.Good, says);
        }

        var y = top + Wide + 10;
        foreach (var line in pen.Wrap(fonts.Note, patch.Words, Wide + 14))
        {
            pen.Write(fonts.Note, left, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        return (Wide + 34, y);
    }

    /// <summary>The way back to the list in a small window.</summary>
    private void DrawGuideBack(string words)
    {
        bool back;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8 * ImGuiHelpers.GlobalScale, 0)))
        {
            back = Widgets.BackLink(words);
        }

#if TEST_COMMANDS
        Qa.TestHook.Press("guide.back", ref back);
#endif
        guideOpen = !back;
        Space(8);
    }
}
