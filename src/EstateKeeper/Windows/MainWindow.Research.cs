using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Research: every crop with what it needs, where its seeds come from and what it sells for. The crossbreeding lookup beside
/// it is in MainWindow.ResearchPairs.cs. It needs no garden.
/// </summary>
internal sealed partial class MainWindow
{
    private const float ResearchBeside = 900, ResearchPanel = 380, ResearchGap = 32;

    private int researchPart;
    private string cropFind = string.Empty;
    private CropShelf cropShelf;
    private CropOrder cropOrder = CropOrder.SeedPrice;
    private bool cropUp;
    private int cropOpen = OnionCrop;

    // In a small window a crop or a pair opens over the list.
    private bool researchOpen;
    private (string For, long At, IReadOnlyList<CropRow> Rows)? cropRows;
    private (long At, Dictionary<int, long?> Of)? seedPrices;

    private enum CropShelf
    {
        All,
        Crossed,
        Gathered,
        Flowerpot,
    }

    private enum CropOrder
    {
        Name,
        Grows,
        Water,
        SeedPrice,
        CropPrice,
    }

    private sealed record CropRow(Crop Crop, string Name, SeedSource Source, string Place, long? Seed, long? Sells, int Owned);

    private static HeaderWords ResearchWords => new("Research", "Every crop, and what two of them give", "Crops and crosses");

    private static string KindWords(Crop crop) => crop.Kind switch
    {
        CropKind.Vegetable => "Vegetable",
        CropKind.Herb => "Herb",
        CropKind.Fruit => "Fruit",
        CropKind.ChocoboFood => "Chocobo food",
        CropKind.Shard => "Shard shrub",
        _ => "Flower",
    };

    private static string DaysWords(TimeSpan time) => time.TotalDays switch
    {
        < 1 => $"{time.TotalHours:0} hours",
        1 => "1 day",
        var days => $"{days:0.#} days",
    };

    private void DrawResearch(DateTimeOffset now)
    {
        if (!GoesOn("research"))
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var beside = !SmallWindow && width >= ResearchBeside;
        plugin.CrossPlans.WantCatalogue();
        DrawGardenActionsHere();
        if (!beside && researchOpen)
        {
            var back = Widgets.BackLink(researchPart == 0 ? "All crops" : "All crosses");
#if TEST_COMMANDS
            Qa.TestHook.Press("research.back", ref back);
#endif
            if (back)
            {
                researchOpen = false;
            }

            Space(8);
            DrawScroll("##research-open", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (14 * scale), () => DrawResearchPanel(width, card: false, now));
            return;
        }

        var at = ImGui.GetCursorScreenPos();
        var left = beside ? width - ResearchPanel - ResearchGap : width;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (18 * scale);
        if (researchPart == 0)
        {
            DrawCropList(left, beside, bottom, now);
        }
        else
        {
            DrawPairList(left, beside, bottom, now);
        }

        if (!beside)
        {
            return;
        }

        // The panel stands still while the list scrolls.
        var (min, max) = (at + new Vector2((left + ResearchGap) * scale, 0), new Vector2(at.X + (width * scale), bottom));
        ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale);
        ImGui.SetCursorScreenPos(min + (new Vector2(20, 18) * scale));
        using var panel = ImRaii.Child("##research-panel", max - min - (new Vector2(40, 30) * scale));
        if (panel)
        {
            using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            DrawResearchPanel(ResearchPanel - 40, card: true, now);
        }
    }

    private void DrawResearchPanel(float width, bool card, DateTimeOffset now)
    {
        if (researchPart == 0)
        {
            DrawCropPanel(width, card, now);
        }
        else
        {
            DrawPairPanel(width, card, now);
        }
    }

    // Crops and crosses: the two halves of Research.
    private void DrawResearchParts()
    {
        if (Widgets.Segmented("research-part", ["Crops", "Crossbreeding"], ref researchPart))
        {
            researchOpen = false;
        }
    }

    private SeedSource SourceOf(Crop crop) =>
        SeedSources.Of(plugin.CrossPlans.Offer(crop.Seed, 0), plugin.Sources.GilPrice(crop.Seed) is not null, plugin.Crops.Crosses.For(crop.Id).Count > 0);

    private string PlaceOf(Crop crop) => SourceOf(crop) switch
    {
        SeedSource.Gathered => plugin.Crops.GatheredAt(crop.Seed) ?? "Gathered",
        SeedSource.Merchant => "Merchant",
        SeedSource.Crossed => "Crossbreeding",
        SeedSource.Traded => plugin.Sources.SpecialCost(crop.Seed)!,
        _ => "Not known",
    };

    // What a seed costs today, the same as in a plan. Thousands of pairs ask for it, so it's only looked up now and then.
    private long? SeedPrice(Crop crop)
    {
        var ticks = Environment.TickCount64;
        if (seedPrices is not { } known || ticks - known.At >= IdeasAgainMs)
        {
            seedPrices = known = (ticks, Crops.All.ToDictionary(c => c.Id, c => plugin.CrossPlans.Offer(c.Seed, 0).Price));
        }

        return known.Of[crop.Id];
    }

    private IReadOnlyList<CropRow> CropRows()
    {
        var ticks = Environment.TickCount64;
        var key = $"{cropFind.Trim()};{cropShelf};{cropOrder};{cropUp}";
        if (cropRows is { } known && known.For == key && ticks - known.At < IdeasAgainMs)
        {
            return known.Rows;
        }

        var rows = Crops.All
            .Where(c => cropShelf switch
            {
                CropShelf.Crossed => plugin.Crops.Crosses.For(c.Id).Count > 0,
                CropShelf.Gathered => plugin.Crops.Gathered(c.Seed),
                CropShelf.Flowerpot => c.PotOnly,
                _ => true,
            })
            .Select(c => new CropRow(c, plugin.Crops.Name(c), SourceOf(c), PlaceOf(c), SeedPrice(c), plugin.CrossPlans.CropPrices.Of(c.Item).ToBuy, plugin.CrossPlans.Owned(c.Seed)))
            .Where(r => r.Name.Contains(cropFind.Trim(), StringComparison.CurrentCultureIgnoreCase) || r.Place.Contains(cropFind.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
        double Of(CropRow r) => cropOrder switch
        {
            CropOrder.Grows => r.Crop.GrowHours,
            CropOrder.Water => r.Crop.WiltHours ?? (cropUp ? 999 : 0),
            CropOrder.SeedPrice => r.Seed ?? (cropUp ? 1e12 : -1),
            _ => r.Sells ?? (cropUp ? 1e12 : -1),
        };
        IReadOnlyList<CropRow> sorted = cropOrder == CropOrder.Name ? cropUp ? [.. rows] : [.. rows.Reverse()] : cropUp ? [.. rows.OrderBy(Of)] : [.. rows.OrderByDescending(Of)];
        cropRows = (key, ticks, sorted);
        return sorted;
    }

    private void DrawCropList(float width, bool beside, float bottom, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        DrawResearchParts();
        var parts = Widgets.SegmentSwitchWidth([new("Crops"), new("Crossbreeding")]) / scale;
        var line = width - parts >= 220;
        ImGui.SetCursorScreenPos(line ? start + new Vector2((parts + 14) * scale, 0) : start + new Vector2(0, 42 * scale));
        ImGui.SetNextItemWidth(line ? Math.Min(290, width - parts - 14) * scale : width * scale);
        Widgets.SearchField("##crop-find", "Search crops or areas", ref cropFind, 40, shorter: "Search crops");
#if TEST_COMMANDS
        var entered = false;
        Qa.TestHook.Text("research.find", ref cropFind, ref entered, 40);
#endif
        ImGui.SetCursorScreenPos(start + new Vector2(0, (line ? 44 : 84) * scale));
        var crosses = plugin.Crops.Crosses;
        (string Words, CropShelf Shelf)[] shelves =
        [
            ($"All {Crops.All.Count}", CropShelf.All),
            ($"Crossbred {crosses.Crossed.Count()}", CropShelf.Crossed),
            ($"Gathered {Crops.All.Count(c => plugin.Crops.Gathered(c.Seed))}", CropShelf.Gathered),
            ($"Flowerpot {Crops.All.Count(c => c.PotOnly)}", CropShelf.Flowerpot),
        ];
        for (var i = 0; i < shelves.Length; i++)
        {
            if (i > 0)
            {
                Widgets.Beside(Widgets.ChipWidth(shelves[i].Words, tick: false), 7 * scale);
            }

            var picks = Widgets.Chip(shelves[i].Words, cropShelf == shelves[i].Shelf, tick: false);
#if TEST_COMMANDS
            Qa.TestHook.Press($"research.shelf.{shelves[i].Shelf}", ref picks, cropShelf == shelves[i].Shelf);
#endif
            if (picks)
            {
                cropShelf = shelves[i].Shelf;
            }
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, (line ? 84 : 124) * scale));
        var rows = CropRows();
        var table = width >= 640;
        var ends = new { Grows = width - 450, Water = width - 380, From = width - 358, Seed = width - 100, Crop = width - 4 };
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        if (table)
        {
            Head(pen, "Crop", CropOrder.Name, 47, right: false);
            Head(pen, "Grows", CropOrder.Grows, ends.Grows, right: true);
            Head(pen, "Water", CropOrder.Water, ends.Water, right: true);
            pen.Write(fonts.Note, ends.From + 12, 0, 20, Theme.Muted, "Seeds from");
            Head(pen, "Seed price", CropOrder.SeedPrice, ends.Seed, right: true);
            Head(pen, "Crop price", CropOrder.CropPrice, ends.Crop, right: true);
            ImGui.SetCursorScreenPos(pen.At(0, 26));
        }

        DrawScroll(
            "##crops",
            bottom,
            () =>
            {
                var tall = table ? 43f : 56f;
                var inner = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                var y = 0f;
                foreach (var row in rows)
                {
                    DrawCropRow(inner, row, y, tall, width, table, beside, ends.Grows, ends.Water, ends.From, ends.Seed, ends.Crop);
                    y += tall;
                }

                if (rows.Count == 0)
                {
                    inner.Write(fonts.Note, 0, 8, 20, Theme.Muted, "No crop matches.");
                    y = 40;
                }

                ImGui.SetCursorScreenPos(inner.At(0, y + 12));
                DrawResearchCredit(width);
                Space(14);
            },
            width * scale);

        void Head(Lettering to, string words, CropOrder order, float x, bool right)
        {
            var on = cropOrder == order;
            var wide = to.Width(on ? fonts.NoteStrong : fonts.Note, words) + (on ? 14 : 0);
            var from = right ? x - wide : x;
            ImGui.SetCursorScreenPos(to.At(from, 0));
            var sorts = ImGui.InvisibleButton($"##crop-by-{words}", new Vector2(wide, 20) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"research.by.{order}", ref sorts, on ? cropUp ? "up" : "down" : null);
#endif
            if (sorts)
            {
                (cropUp, cropOrder) = (on ? !cropUp : order == CropOrder.Name, order);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(order switch { CropOrder.SeedPrice => "What one seed costs today", CropOrder.CropPrice => "What one crop sells for today", CropOrder.Water => "How long a bed goes without water", _ => null });
            }

            to.Write(on ? fonts.NoteStrong : fonts.Note, from, 0, 20, on ? Theme.Text : Theme.Muted, words);
            if (on)
            {
                to.Icon(cropUp ? FontAwesomeIcon.CaretUp : FontAwesomeIcon.CaretDown, from + wide - 5, 10, 11, Theme.Text);
            }
        }
    }

    private void DrawCropRow(Lettering pen, CropRow row, float y, float tall, float width, bool table, bool beside, float grows, float water, float from, float seed, float crop)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var picture = table ? 33f : 40f;
        var (min, max) = (pen.At(0, y), pen.At(width, y + tall));
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##crop-{row.Crop.Id}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"research.crop.{row.Crop.Id}", ref clicked, row.Crop.Id == cropOpen);
#endif
        var on = beside && row.Crop.Id == cropOpen;
        if (on)
        {
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(-9, y), pen.At(width + 9, y + tall), ImGui.GetColorU32(Theme.Surface2), 9 * scale);
        }
        else
        {
            Widgets.Rule(pen.At(0, y), width * scale);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (!on)
            {
                Widgets.LightRow(min, max);
            }
        }

        if (clicked)
        {
            (cropOpen, researchOpen) = (row.Crop.Id, !beside);
        }

        Widgets.PiecePicture(plugin.Crops.Icon(row.Crop), pen.At(0, y + ((tall - picture) / 2)), picture * scale);
        var names = picture + 14;
        var time = DaysWords(row.Crop.Grows);
        var wilts = row.Crop.WiltHours is { } hours ? $"{hours}h" : "–";
        if (table)
        {
            pen.Write(fonts.Strong, names, y, tall, Theme.Text, pen.Fit(fonts.Strong, row.Name, grows - 62 - names));
            pen.Right(fonts.Body, grows, y, tall, Theme.Text, time);
            pen.Right(fonts.Body, water, y, tall, Theme.Text, wilts);
            var icon = row.Source switch { SeedSource.Gathered => FontAwesomeIcon.MapMarkerAlt, SeedSource.Merchant => FontAwesomeIcon.Store, SeedSource.Crossed => FontAwesomeIcon.Seedling, SeedSource.Traded => FontAwesomeIcon.ExchangeAlt, _ => FontAwesomeIcon.Question };
            pen.Icon(icon, from + 18, y + (tall / 2), 11, Theme.Muted);
            var room = seed - 66 - (from + 30);
            if (pen.Wrap(fonts.Note, row.Place, room) is { Count: 2 } lines)
            {
                pen.Write(fonts.Note, from + 30, y + (tall / 2) - 17, 17, Theme.Muted, lines[0]);
                pen.Write(fonts.Note, from + 30, y + (tall / 2), 17, Theme.Muted, lines[1]);
            }
            else
            {
                pen.Write(fonts.Note, from + 30, y, tall, Theme.Muted, pen.Fit(fonts.Note, row.Place, room));
            }

            pen.Right(fonts.Body, seed, y, tall, row.Seed is null ? Theme.Muted : Theme.Text, row.Seed is { } a ? $"{a:N0}" : "–");
            pen.Right(fonts.Body, crop, y, tall, row.Sells is null ? Theme.Muted : Theme.Text, row.Sells is { } b ? $"{b:N0}" : "–");
            return;
        }

        var top = y + ((tall - 40) / 2);
        var left = pen.Right(fonts.Strong, width - 16, top, 21, Theme.Text, row.Seed is { } gil ? $"{gil:N0} gil" : "not for sale");
        var under = pen.Right(fonts.Note, width - 16, top + 21, 19, Theme.Muted, "each seed");
        pen.Icon(FontAwesomeIcon.ChevronRight, width - 4, y + (tall / 2), 10, Theme.Muted);
        pen.Write(fonts.Strong, names, top, 21, Theme.Text, pen.Fit(fonts.Strong, row.Name, left - names - 10));
        pen.Write(fonts.Note, names, top + 21, 19, Theme.Muted, pen.Fit(fonts.Note, [$"{time}, {(row.Crop.WiltHours is null ? "no watering" : $"water every {wilts}")}, {row.Place}", $"{time}, {row.Place}", time], under - names - 10));
    }

    // Whose measurements the pages show.
    private void DrawResearchCredit(float width)
    {
        const string Site = "FFXIV Gardening", Address = "https://www.ffxivgardening.com";
        var font = plugin.Fonts.Note;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var x = pen.Write(font, 0, 0, 18, Theme.Muted, pen.Fit(font, ["Growing times and crosses from", "Times and crosses from"], width - pen.Width(font, Site) - 4)) + 4;
        var room = new Vector2(pen.Width(font, Site), 18);
        ImGui.SetCursorScreenPos(pen.At(x, 0));
        var clicked = ImGui.InvisibleButton("##research-credit", room * ImGuiHelpers.GlobalScale);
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

    /// <summary>One crop: what it needs, where its seeds come from, what it sells for, and the crosses that give it.</summary>
    private void DrawCropPanel(float width, bool card, DateTimeOffset now)
    {
        const float Picture = 58;
        var crop = Crops.Find(cropOpen)!;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(0, 0), Picture * ImGuiHelpers.GlobalScale);
        pen.Write(fonts.Stat, Picture + 14, 7, 24, Theme.Pale, pen.Fit(fonts.Stat, plugin.Crops.Name(crop), width - Picture - 14));
        pen.Write(fonts.Note, Picture + 14, 31, 20, Theme.Muted, crop.PotOnly ? "Flower, only in a flowerpot" : KindWords(crop));
        var y = Picture + 12f;
        var yields = crop.Yields;
        var (seeds, crops) = (plugin.CrossPlans.Owned(crop.Seed), plugin.CrossPlans.Owned(crop.Item));
        var source = SourceOf(crop);
        Fact("Grows", DaysWords(crop.Grows));
        Fact("Water", crop.WiltHours is { } hours ? $"every {hours} hours" : "not needed");
        Fact("Gives", yields.Distinct().Count() == 1 ? $"{yields[0]} a bed in any soil" : $"{yields[0]} a bed, {yields[3]} in Grade 3 Shroud Topsoil", $"{yields[0]} to {yields[3]} a bed");
        Fact("Seeds from", source switch { SeedSource.Gathered => PlaceOf(crop), SeedSource.Merchant => "a merchant", SeedSource.Crossed => "crossbreeding only", SeedSource.Traded => PlaceOf(crop), _ => "not known" });
        Fact("Seed price", SeedPrice(crop) is { } each ? $"{each:N0} {Lettering.Coin}" : "not for sale");
        Fact("Crop price", plugin.CrossPlans.CropPrices.Of(crop.Item).ToBuy is { } sells ? $"{sells:N0} {Lettering.Coin}" : "not for sale");
        if (seeds + crops > 0)
        {
            Fact("You have", $"{HeaderWords.Counted(seeds, "seed")}{(crops > 0 ? $" and {HeaderWords.Counted(crops, "crop")}" : string.Empty)}");
        }

        Widgets.Rule(pen.At(0, y), width * ImGuiHelpers.GlobalScale);
        y += 16;
        var given = plugin.Crops.Crosses.For(crop.Id);
        var with = plugin.Crops.Crosses.With(crop.Id).ToList();
        if (given.Count > 0)
        {
            var best = Answers(given, crop.Id).Take(3).ToList();
            y = Section(pen, y, "Crosses that give it", $"See all {given.Count}", () => OpenPairs(null, crop.Id));
            foreach (var answer in best)
            {
                Widgets.Rule(pen.At(0, y), width * ImGuiHelpers.GlobalScale);
                DrawPairLine(pen, y, width, answer, crop.Id);
                y += PairLine;
            }

            y += 14;
        }

        if (with.Count > 0)
        {
            y = Section(pen, y, "What it gives with others", $"See all {with.Count}", () => OpenPairs(crop.Id, null));
            Widgets.Rule(pen.At(0, y), width * ImGuiHelpers.GlobalScale);
            var gives = with.SelectMany(p => p.Gives).Distinct().Where(g => g != crop.Id).Select(g => Crops.Find(g)!).OrderByDescending(g => SeedPrice(g) ?? 0).ToList();
            var x = 0f;
            foreach (var one in gives.Take((int)((width + 7) / 45)))
            {
                Widgets.PiecePicture(plugin.Crops.Icon(one), pen.At(x, y + 9), 38 * ImGuiHelpers.GlobalScale);
                ImGui.SetCursorScreenPos(pen.At(x, y + 9));
                ImGui.Dummy(new Vector2(38, 38) * ImGuiHelpers.GlobalScale);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(plugin.Crops.Name(one));
                }

                x += 45;
            }

            y += 58;
        }

        ImGui.SetCursorScreenPos(pen.At(0, y));
        ImGui.Dummy(new Vector2(1, 1));
        if (!crop.PotOnly)
        {
            PanelFoot(card, () =>
            {
                var grows = Widgets.PrimaryButton("Grow this crop##research", icon: FontAwesomeIcon.Seedling);
#if TEST_COMMANDS
                Qa.TestHook.Press("research.grow", ref grows);
#endif
                if (grows)
                {
                    GrowFromResearch(crop.Id);
                }
            });
        }

        void Fact(string label, params string[] ways)
        {
            const float Tall = 31, Label = 96;
            Widgets.Rule(pen.At(0, y), width * ImGuiHelpers.GlobalScale);
            pen.Write(fonts.Note, 0, y, Tall, Theme.Muted, label);
            pen.Write(fonts.Body, Label, y, Tall, Theme.Text, pen.Fit(fonts.Body, ways, width - Label));
            y += Tall;
        }

        float Section(Lettering to, float top, string words, string link, Action open)
        {
            to.Write(fonts.Stat, 0, top, 24, Theme.Pale, words);
            var wide = to.Width(fonts.Note, link);
            ImGui.SetCursorScreenPos(to.At(width - wide, top + 2));
            var clicked = ImGui.InvisibleButton($"##research-{words}", new Vector2(wide, 21) * ImGuiHelpers.GlobalScale);
#if TEST_COMMANDS
            Qa.TestHook.Press(words.StartsWith("Crosses", StringComparison.Ordinal) ? "research.all.gives" : "research.all.with", ref clicked);
#endif
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            to.Link(fonts.Note, width - wide, top + 2, 21, link, hovered);
            if (clicked)
            {
                open();
            }

            return top + 30;
        }
    }

    // The buttons stand at the foot of the panel, and after the words in a small window.
    private static void PanelFoot(bool card, Action draw)
    {
        var scale = ImGuiHelpers.GlobalScale;
        Space(8);
        if (card)
        {
            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), ImGui.GetWindowHeight() - ImGui.GetFrameHeight() - (6 * scale)));
        }

        draw();
        Space(6);
    }

    private void GrowFromResearch(int crop)
    {
        plugin.Configuration.CrossTarget = crop;
        (growWay, growLimit) = (null, null);
        plugin.SaveConfigurationSoon();
        OpenPage(MainTab.GrowNew);
    }
}
