using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Crossbreeding, the second half of Research: what two crops side by side give, how often, and how sure that is. It can be
/// asked from the seeds or from the crop that's wanted.
/// </summary>
internal sealed partial class MainWindow
{
    private const float PairLine = 50;
    private const string PairPick = "##pair-pick";

    // What the player asks for: a seed, the one beside it, and what they should give. Null means any.
    private readonly int?[] pairAsk = [null, null, OnionCrop];
    private int pairPicks;
    private string pairSearch = string.Empty;
    private uint pairSoil = Soils.Best.Item;
    private bool pairOwned;
    private (int One, int Other)? pairOpen;
    private (string For, long At, IReadOnlyList<PairAnswer> Found)? pairFound;

    private void OpenPairs(int? one, int? gives)
    {
        (pairAsk[0], pairAsk[1], pairAsk[2]) = (one, null, gives);
        (researchPart, researchOpen, pairOpen, pairOwned) = (1, false, null, false);
    }

    // What's wanted comes first, then the likeliest, then what costs most.
    private List<(int Crop, double Chance)> InOrder(PairAnswer answer) =>
        [.. answer.Gives.OrderByDescending(g => g.Crop == pairAsk[2]).ThenByDescending(g => g.Chance).ThenByDescending(g => SeedPrice(Crops.Find(g.Crop)!) ?? 0)];

    private string PairName(CrossPair pair) => InOrder(pair) is var (one, other) ? $"{plugin.Crops.Name(one)} + {plugin.Crops.Name(other)}" : string.Empty;

    private long? PairPrice(CrossPair pair) => SeedPrice(Crops.Find(pair.One)!) + SeedPrice(Crops.Find(pair.Other)!);

    private static string Percent(double share, bool exact = false) => exact ? $"{Math.Round(share * 100, 1):0.#}%" : $"{Math.Round(share * 100, MidpointRounding.AwayFromZero):0}%";

    // The two crops in the order the player asked for them.
    private (Crop One, Crop Other) InOrder(CrossPair pair)
    {
        var (one, other) = (Crops.Find(pair.One)!, Crops.Find(pair.Other)!);
        return (pairAsk[0] == other.Id && pairAsk[0] != pairAsk[1]) || (pairAsk[0] is null && pairAsk[1] == one.Id) ? (other, one) : (one, other);
    }

    // The likeliest first, then those that cost least. When nothing is wanted, what sells for most.
    private IEnumerable<PairAnswer> Answers(IEnumerable<CrossPair> pairs, int? wanted) => pairs
        .Select(p => PairAnswer.Of(p, pairSoil, plugin.Store.Data.Harvests))
        .OrderByDescending(a => wanted is { } g ? a.ChanceOf(g) : a.Gives.Sum(x => x.Chance * (SeedPrice(Crops.Find(x.Crop)!) ?? 0)))
        .ThenBy(a => PairPrice(a.Pair) ?? long.MaxValue);

    private IReadOnlyList<PairAnswer> PairsFound()
    {
        var ticks = Environment.TickCount64;
        var key = $"{pairAsk[0]};{pairAsk[1]};{pairAsk[2]};{pairSoil};{pairOwned}";
        if (pairFound is { } known && known.For == key && ticks - known.At < IdeasAgainMs)
        {
            return known.Found;
        }

        var pairs = PairAnswer.Find(plugin.Crops.Crosses, pairAsk[0], pairAsk[1], pairAsk[2]).Where(p => !pairOwned || (plugin.CrossPlans.Owned(Crops.Find(p.One)!.Seed) > 0 && plugin.CrossPlans.Owned(Crops.Find(p.Other)!.Seed) > 0));
        IReadOnlyList<PairAnswer> found = [.. Answers(pairs, pairAsk[2])];
        pairFound = (key, ticks, found);
        return found;
    }

    private PairAnswer? PairShown(IReadOnlyList<PairAnswer> found) =>
        found.FirstOrDefault(a => (a.Pair.One, a.Pair.Other) == pairOpen) ?? (found.Count > 0 ? found[0] : null);

    private void DrawPairList(float width, bool beside, float bottom, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        DrawResearchParts();
        var parts = Widgets.SegmentSwitchWidth([new("Crops"), new("Crossbreeding")]) / scale;
        var line = width - parts >= 180;
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var under = line ? 0f : 40f;
        pen.Right(fonts.Note, width - 47, under + 5, 22, Theme.Muted, "Only seeds I own");
        ImGui.SetCursorScreenPos(pen.At(width - 38, under + 6));
        Widgets.Toggle("##pair-owned", ref pairOwned);
#if TEST_COMMANDS
        var owns = false;
        Qa.TestHook.Press("research.owned", ref owns, pairOwned);
        pairOwned ^= owns;
#endif

        // Seed + seed = what they give.
        var y = under + 46;
        var row = width >= 650;
        const float Sign = 24, More = 6;
        var tall = row ? 56f : 46f;
        var wide = row ? (width - (Sign * 2)) / 3 : width;
        string[] labels = ["Seed", "Planted beside", "Gives"];
        for (var i = 0; i < 3; i++)
        {
            var (x, top) = row ? ((i * (wide + Sign)) - (i == 2 ? More : i * More / 2), y) : (0, y + (i * (tall + 7)));
            var broad = row ? i == 2 ? wide + More : wide - (More / 2) : wide;
            DrawPairSlot(pen, i, labels[i], x, top, broad, tall);
            if (row && i < 2)
            {
                pen.Icon(i == 0 ? FontAwesomeIcon.Plus : FontAwesomeIcon.Equals, x + broad + (Sign / 2), top + (tall / 2), 13, Theme.Muted);
            }
        }

        DrawPairPicker();
        y += row ? tall + 18 : (3 * (tall + 7)) + 8;
        var found = PairsFound();
        var after = pen.Write(fonts.Stat, 0, y, 24, Theme.Pale, found.Count == 0 ? "Nothing found" : found.Count == 1 ? "1 cross" : $"{found.Count:N0} crosses") + 11;
        pen.Stand(fonts.Note, after, pen.Foot(fonts.Stat, 24) + y, Theme.Muted, pen.Fit(fonts.Note, found.Count == 0 ? [string.Empty] : found.Count == 1 ? [string.Empty] : pairAsk[2] is null ? ["Most valuable first", string.Empty] : ["Likeliest first, then cheapest", "Likeliest first", string.Empty], width - after));
        y += 32;
        var table = width >= 640;
        var (sure, price, ready, chance) = (width - 4, width - 118, width - 218, width - 300);
        if (table && found.Count > 0)
        {
            pen.Write(fonts.Note, 94, y - 4, 20, Theme.Muted, "Side by side");
            pen.Right(fonts.Note, chance, y - 4, 20, Theme.Muted, "Chance");
            pen.Right(fonts.Note, ready, y - 4, 20, Theme.Muted, "Ready in");
            pen.Right(fonts.Note, price, y - 4, 20, Theme.Muted, "Both seeds");
            pen.Right(fonts.Note, sure, y - 4, 20, Theme.Muted, "How sure");
            y += 22;
        }

        var shown = PairShown(found);
        ImGui.SetCursorScreenPos(pen.At(0, y));
        DrawScroll(
            "##pairs",
            bottom,
            () =>
            {
                var inner = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                var at = 0f;
                const float Tall = 56;
                if (found.Count == 0)
                {
                    inner.Write(fonts.Body, 0, 4, 22, Theme.Text, inner.Fit(fonts.Body, NothingWords(), width));
                    at = 40;
                }

                foreach (var answer in found)
                {
                    DrawPairRow(inner, answer, at, Tall, width, table, beside, answer == shown, chance, ready, price, sure);
                    at += Tall;
                }

                if (pairAsk[0] is not null && pairAsk[1] is not null && found.Count == 1)
                {
                    at += 18;
                    var also = found[0].Pair.Gives;
                    var same = also.SelectMany(plugin.Crops.Crosses.For).Distinct().Where(p => p != found[0].Pair).ToList();
                    var more = inner.Write(fonts.Stat, 0, at, 24, Theme.Pale, "Other crosses") + 11;
                    inner.Stand(fonts.Note, more, inner.Foot(fonts.Stat, 24) + at, Theme.Muted, inner.Fit(fonts.Note, [$"that give {string.Join(" or ", InOrder(found[0]).Select(g => g.Crop).Select(g => plugin.Crops.Name(Crops.Find(g)!)))}", "that give the same"], width - more));
                    at += 32;
                    foreach (var answer in Answers(same, null).Take(20))
                    {
                        DrawPairRow(inner, answer, at, Tall, width, table, beside, on: false, chance, ready, price, sure);
                        at += Tall;
                    }
                }

                ImGui.SetCursorScreenPos(inner.At(0, at + 12));
                DrawResearchCredit(width);
                Space(14);
            },
            width * scale);
    }

    private string[] NothingWords()
    {
        if (pairAsk[0] is { } one && pairAsk[1] is { } other)
        {
            var (a, b) = (plugin.Crops.Name(Crops.Find(one)!), plugin.Crops.Name(Crops.Find(other)!));
            return [$"{a} and {b} give no other seeds.", "These two give no other seeds."];
        }

        return pairOwned ? ["None of the seeds you own cross to this.", "Not with your seeds."] : ["Its seeds don't come from crosses.", "No crosses."];
    }

    // One of the three fields. A click chooses a crop, and the cross empties it.
    private void DrawPairSlot(Lettering pen, int slot, string label, float x, float y, float width, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var crop = pairAsk[slot] is { } id ? Crops.Find(id) : null;
        var picture = tall > 50 ? 36f : 30f;
        var (min, max) = (pen.At(x, y), pen.At(x + width, y + tall));
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##pair-slot-{slot}", max - min - new Vector2(crop is null ? 0 : 30 * scale, 0));
        var hovered = ImGui.IsItemHovered();
#if TEST_COMMANDS
        Qa.TestHook.Press($"research.ask.{slot + 1}", ref clicked, crop?.Id.ToString(CultureInfo.InvariantCulture));
#endif
        ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(hovered ? Theme.Surface3 : Theme.Surface2), 9 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        var from = x + 8;
        if (crop is not null)
        {
            Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(from, y + ((tall - picture) / 2)), picture * scale);
        }
        else
        {
            ImGui.GetWindowDrawList().AddRect(pen.At(from, y + ((tall - picture) / 2)), pen.At(from + picture, y + ((tall + picture) / 2)), ImGui.GetColorU32(Theme.Faint), 6 * scale);
            pen.Icon(FontAwesomeIcon.Seedling, from + (picture / 2), y + (tall / 2), 14, Theme.Faint);
        }

        from += picture + 9;
        var end = x + width - 22;
        var name = crop is null ? slot == 2 ? "Anything" : "Any seed" : plugin.Crops.Name(crop);
        if (tall > 50)
        {
            pen.Write(fonts.Note, from, y + 8, 19, Theme.Muted, label);
            WriteSeed(pen, from, y + 27, 22, end - from, crop, name);
        }
        else
        {
            pen.Write(fonts.Note, from, y, tall, Theme.Muted, label);
            WriteSeed(pen, from + 106, y, tall, end - from - 106, crop, name);
        }

        if (crop is null)
        {
            pen.Icon(FontAwesomeIcon.ChevronDown, x + width - 15, y + (tall / 2), 10, Theme.Muted);
        }
        else
        {
            ImGui.SetCursorScreenPos(pen.At(x + width - 28, y + (tall / 2) - 13));
            var empties = ImGui.InvisibleButton($"##pair-empty-{slot}", new Vector2(26, 26) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"research.ask.{slot + 1}.empty", ref empties);
#endif
            pen.Icon(FontAwesomeIcon.Times, x + width - 13, y + (tall / 2), 10, ImGui.IsItemHovered() ? Theme.Text : Theme.Muted);
            if (empties)
            {
                (pairAsk[slot], pairOpen, clicked) = (null, null, false);
            }
        }

        if (clicked)
        {
            (pairPicks, pairSearch) = (slot, string.Empty);
            ImGui.OpenPopup(PairPick);
        }
    }

    private void WriteSeed(Lettering pen, float x, float y, float tall, float room, Crop? crop, string name)
    {
        var font = pen.Width(plugin.Fonts.Strong, name) <= room ? plugin.Fonts.Strong : plugin.Fonts.NoteMedium;
        pen.Write(font, x, y, tall, crop is null ? Theme.Muted : Theme.Text, pen.Fit(font, name, room));
    }

    private void DrawPairPicker()
    {
        using var popup = Widgets.Popup(PairPick);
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
        ImGui.InputTextWithHint("##pair-search", "Search crops", ref pairSearch, 40);
        using var list = ImRaii.Child("##pair-crops", new Vector2(260, 300) * scale);
        if (!list)
        {
            return;
        }

        // Only what still crosses with what's chosen already.
        var others = pairAsk.Select((c, i) => i == pairPicks ? null : c).ToArray();
        var pairs = PairAnswer.Find(plugin.Crops.Crosses, others[0], others[1], others[2]);
        var fits = pairPicks == 2 ? pairs.SelectMany(p => p.Gives) : pairs.SelectMany(p => new[] { p.One, p.Other }).Where(c => c != others[1 - pairPicks]);
        foreach (var crop in fits.Distinct().Select(Crops.Find).OfType<Crop>().OrderBy(plugin.Crops.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var name = plugin.Crops.Name(crop);
            if (!name.Contains(pairSearch.Trim(), StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }

            var picks = ImGui.Selectable($"{name}##pair-{crop.Id}", pairAsk[pairPicks] == crop.Id);
#if TEST_COMMANDS
            Qa.TestHook.MenuLine($"research.pick.{crop.Id}", ref picks);
#endif
            if (picks)
            {
                (pairAsk[pairPicks], pairOpen) = (crop.Id, null);
                ImGui.CloseCurrentPopup();
            }
        }
    }

#if QA_BUILD
    /// <summary>
    /// Gets what Research shows, for DalamudQA: all the crops of the list, or every cross as "36+46: 50 44.5%, 37 44.5%, Assumed". With all
    /// three fields empty those are all of them, to hold against the list pair by pair.
    /// </summary>
    internal object? QaResearch => page != MainTab.Research ? null : new
    {
        part = researchPart == 0 ? "Crops" : "Crossbreeding",
        crop = cropOpen,
        crops = researchPart == 0 ? CropRows().Select(r => new { id = r.Crop.Id, name = r.Name, from = r.Place, seed = r.Seed, sells = r.Sells, owned = r.Owned }) : null,
        asks = pairAsk,
        soil = pairSoil,
        crosses = researchPart == 1 ? PairsFound().Select(a => $"{a.Pair.One}+{a.Pair.Other}: {string.Join(", ", InOrder(a).Select(g => $"{g.Crop} {Percent(g.Chance, exact: true)}"))}, {a.Proof}") : null,
    };

#endif
    private static string ProofWords(PairAnswer answer, int? wanted) => answer.Proof switch
    {
        PairProof.Own => wanted is { } g ? $"yours: {answer.Got.GetValueOrDefault(g)} of {answer.Tried}" : "yours",
        PairProof.Measured => "measured",
        _ => "assumed",
    };

    private static string SureWords(PairAnswer answer) => answer.Proof switch
    {
        PairProof.Own => "The chances above are the game's rule. Your plans count your own results more with each harvest.",
        PairProof.Measured => "Players measured the soil's chance, and this pair gives nothing else.",
        _ => "The cross is known. That each result comes half of the time is the game's rule, not measured for this pair.",
    };

    private void DrawPairPictures(Lettering pen, float x, float y, float side, CrossPair pair)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (one, other) = InOrder(pair);
        Widgets.PiecePicture(plugin.Crops.Icon(one), pen.At(x, y), side * scale);
        Widgets.PiecePicture(plugin.Crops.Icon(other), pen.At(x + side + 4, y), side * scale);
    }

    // The names of a pair with a note under them. Two long names stand in smaller letters, or each on its own line, rather than lose their end.
    private void WritePair(Lettering pen, IFontHandle font, float x, float y, float tall, float room, CrossPair pair, string note)
    {
        var fonts = plugin.Fonts;
        var small = fonts.NoteMedium;
        var name = PairName(pair);
        var fits = pen.Width(font, name) <= room ? font : small;
        if (pen.Width(fits, name) <= room)
        {
            var top = y + ((tall - 41) / 2);
            pen.Write(fits, x, top, 21, Theme.Text, name);
            pen.Write(fonts.Note, x, top + 21, 20, Theme.Muted, note);
            return;
        }

        var line = Math.Min(17, tall / 3);
        var (one, other) = InOrder(pair);
        var first = y + ((tall - (line * 3)) / 2);
        pen.Write(small, x, first, line, Theme.Text, pen.Fit(small, plugin.Crops.Name(one), room));
        pen.Write(small, x, first + line, line, Theme.Text, pen.Fit(small, $"+ {plugin.Crops.Name(other)}", room));
        pen.Write(fonts.Note, x, first + (line * 2), line, Theme.Muted, note);
    }

    private void DrawPairRow(Lettering pen, PairAnswer answer, float y, float tall, float width, bool table, bool beside, bool on, float chance, float ready, float price, float sure)
    {
        const float Picture = 38;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pair = answer.Pair;
        var (min, max) = (pen.At(0, y), pen.At(width, y + tall));

        // There can be thousands of them, so only those in sight are drawn.
        if (max.Y < ImGui.GetWindowPos().Y || min.Y > ImGui.GetWindowPos().Y + ImGui.GetWindowHeight())
        {
            return;
        }

        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##pair-{pair.One}-{pair.Other}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"research.pair.{pair.One}-{pair.Other}", ref clicked, on);
#endif
        on &= beside;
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
            (pairOpen, researchOpen) = ((pair.One, pair.Other), !beside);
        }

        DrawPairPictures(pen, 0, y + ((tall - Picture) / 2), Picture, pair);
        const float Names = (Picture * 2) + 4 + 14;
        var top = y + ((tall - 41) / 2);
        var wanted = pairAsk[2];
        var best = wanted is { } g ? answer.ChanceOf(g) : answer.Gives[0].Chance;
        var gives = string.Join(" or ", InOrder(answer).Select(x => plugin.Crops.Name(Crops.Find(x.Crop)!)));
        var gil = PairPrice(pair) is { } both ? $"{both:N0} gil" : "not for sale";
        if (table)
        {
            var room = chance - 52 - Names;
            WritePair(pen, fonts.Strong, Names, y, tall, room, pair, pen.Fit(fonts.Note, gives, room));
            pen.Right(fonts.Strong, chance, y, tall, Theme.Text, Percent(best));
            pen.Right(fonts.Body, ready, y, tall, Theme.Text, DaysWords(answer.Grows));
            pen.Right(fonts.Body, price, y, tall, Theme.Text, gil);
            pen.Right(fonts.Note, sure, y, tall, answer.Proof == PairProof.Own ? Theme.Good : answer.Proof == PairProof.Measured ? Theme.Text : Theme.Muted, ProofWords(answer, wanted));
            return;
        }

        var left = pen.Right(fonts.Strong, width - 16, top, 21, Theme.Text, Percent(best));
        var under = pen.Right(fonts.Note, width - 16, top + 21, 20, Theme.Muted, DaysWords(answer.Grows));
        pen.Icon(FontAwesomeIcon.ChevronRight, width - 4, y + (tall / 2), 10, Theme.Muted);
        WritePair(pen, fonts.Strong, Names, y, tall, left - Names - 10, pair, pen.Fit(fonts.Note, [$"{gives}, {gil}", gives, gil], under - Names - 10));
    }

    // One pair in a crop's panel.
    private void DrawPairLine(Lettering pen, float y, float width, PairAnswer answer, int wanted)
    {
        const float Picture = 32, Names = (Picture * 2) + 4 + 11;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (min, max) = (pen.At(0, y), pen.At(width, y + PairLine));
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##pair-line-{answer.Pair.One}-{answer.Pair.Other}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"research.line.{answer.Pair.One}-{answer.Pair.Other}", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(min, max);
        }

        DrawPairPictures(pen, 0, y + ((PairLine - Picture) / 2), Picture, answer.Pair);
        var end = pen.Right(fonts.Strong, width, y, PairLine, Theme.Text, Percent(answer.ChanceOf(wanted)));
        var room = end - Names - 9;
        WritePair(pen, fonts.Medium, Names, y, PairLine, room, answer.Pair, pen.Fit(fonts.Note, $"{DaysWords(answer.Grows)}{(PairPrice(answer.Pair) is { } gil ? $", {gil:N0} gil for both" : string.Empty)}", room));
        if (clicked)
        {
            OpenPairs(null, wanted);
            pairOpen = (answer.Pair.One, answer.Pair.Other);
            researchOpen = SmallWindow;
        }
    }

    /// <summary>One pair: every seed it can give with its chance, in the soil the player picks, and how sure that is.</summary>
    private void DrawPairPanel(float width, bool card, DateTimeOffset now)
    {
        var fonts = plugin.Fonts;
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        if (PairShown(PairsFound()) is not { } answer)
        {
            pen.Write(fonts.Stat, 0, 0, 24, Theme.Pale, "No cross chosen");
            return;
        }

        var pair = answer.Pair;
        var (first, second) = InOrder(pair);
        DrawPairPictures(pen, 0, 0, 46, pair);
        const float Names = 110;
        pen.Write(fonts.Stat, Names, 0, 24, Theme.Pale, pen.Fit(fonts.Stat, plugin.Crops.Name(first), width - Names));
        pen.Write(fonts.Stat, Names, 23, 24, Theme.Pale, pen.Fit(fonts.Stat, $"+ {plugin.Crops.Name(second)}", width - Names));
        var y = 62f;
        pen.Write(fonts.Note, 0, y, 28, Theme.Muted, "Thanalan Topsoil");
        var grades = Soils.ForCrossing.Select((s, n) => $"Grade {3 - n}").ToList();
        var grade = Soils.ForCrossing.ToList().FindIndex(s => s.Item == pairSoil);
        var switchWide = Widgets.SegmentSwitchWidth([.. grades.Select(g => new Widgets.Segment(g))]) / scale;
        if (switchWide > width - 118)
        {
            grades = ["Grade 3", "2", "1"];
            switchWide = Widgets.SegmentSwitchWidth([.. grades.Select(g => new Widgets.Segment(g))]) / scale;
        }

        ImGui.SetCursorScreenPos(pen.At(width - switchWide, y - 2));
        if (Widgets.Segmented("pair-soil", grades, ref grade))
        {
            pairSoil = Soils.ForCrossing.ToList()[grade].Item;
        }

        // What a harvest gives, as parts of one bar.
        y += 44;
        var draw = ImGui.GetWindowDrawList();
        Vector4[] inks = [Theme.Good, Theme.Pending, Theme.Pale];
        var x = 0f;
        List<(string Name, double Share, Vector4 Ink, uint Icon)> parts = [.. InOrder(answer).Select((g, i) => (plugin.Crops.Name(Crops.Find(g.Crop)!), g.Chance, inks[Math.Min(i, 2)], plugin.Crops.Icon(Crops.Find(g.Crop)!)))];
        parts.Add(("No new seed", answer.Nothing, Theme.Surface3, 0));
        foreach (var (_, share, ink, _) in parts)
        {
            var wide = (float)(share * width);
            draw.AddRectFilled(pen.At(x, y), pen.At(Math.Max(x + wide - 2, x + 1), y + 9), ImGui.GetColorU32(ink), 4 * scale);
            x += wide;
        }

        y += 18;
        foreach (var (name, share, ink, icon) in parts)
        {
            const float Tall = 40;
            if (icon > 0)
            {
                Widgets.PiecePicture(icon, pen.At(20, y + 5), 30 * scale);
            }

            draw.AddCircleFilled(pen.At(5, y + (Tall / 2)), 5 * scale, ImGui.GetColorU32(ink));
            pen.Right(fonts.Strong, width, y, Tall, icon > 0 ? Theme.Text : Theme.Muted, Percent(share, exact: true));
            pen.Write(icon > 0 ? fonts.Strong : fonts.Body, icon > 0 ? 60 : 20, y, Tall, icon > 0 ? Theme.Text : Theme.Muted, pen.Fit(fonts.Strong, icon > 0 ? name.EndsWith("Seeds", StringComparison.Ordinal) ? name : $"{name} seed" : name, width - 120));
            y += Tall;
        }

        y += 10;
        Fact("How sure", answer.Proof switch
        {
            PairProof.Own => ["Your own harvests"],
            PairProof.Measured => ["Measured by players"],
            _ => ["Assumed half and half"],
        });
        foreach (var line in pen.Wrap(fonts.Note, SureWords(answer), width - 80))
        {
            pen.Write(fonts.Note, 80, y - 3, 19, Theme.Muted, line);
            y += 19;
        }

        y += 5;
        if (answer.Proof == PairProof.Own)
        {
            foreach (var (crop, _) in InOrder(answer))
            {
                Fact(crop == InOrder(answer)[0].Crop ? "You got" : string.Empty, [$"{answer.Got.GetValueOrDefault(crop)} {plugin.Crops.Names.Seeds(Crops.Find(crop)!)} from {answer.Tried}", $"{answer.Got.GetValueOrDefault(crop)} of {answer.Tried}"]);
            }
        }

        Fact("Ready in", [DaysWords(answer.Grows)]);
        Fact("Water", [answer.Wilts is { } wilts ? $"every {wilts.TotalHours:0} hours" : "not needed"]);
        foreach (var crop in new[] { first, second })
        {
            var owned = plugin.CrossPlans.Owned(crop.Seed);
            var words = owned > 0 ? $"you have {owned}" : SeedPrice(crop) is { } gil ? $"{gil:N0} gil" : "not for sale";
            Fact(crop == first ? "Seeds" : string.Empty, [$"{plugin.Crops.Name(crop)}, {words}", words]);
        }

        Widgets.Rule(pen.At(0, y), width * scale);
        ImGui.SetCursorScreenPos(pen.At(0, y));
        ImGui.Dummy(new Vector2(1, 1));
        var target = pairAsk[2] is { } asked && pair.Gives.Contains(asked) ? asked : InOrder(answer)[0].Crop;
        PanelFoot(card, () =>
        {
            var grow = $"Grow {plugin.Crops.Names.Many(Crops.Find(target)!)}";
            var grows = Widgets.PrimaryButton($"{(Widgets.IconTextButtonWidth(FontAwesomeIcon.Seedling, grow) / scale > width ? "Grow it" : grow)}##research", icon: FontAwesomeIcon.Seedling);
#if TEST_COMMANDS
            Qa.TestHook.Press("research.grow", ref grows);
#endif
            if (grows)
            {
                GrowFromResearch(target);
            }
        });

        void Fact(string label, string[] ways)
        {
            const float Tall = 31, Label = 80;
            if (label.Length > 0)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
            }

            pen.Write(fonts.Note, 0, y, Tall, Theme.Muted, label);
            pen.Write(fonts.Body, Label, y, Tall, Theme.Text, pen.Fit(fonts.Body, ways, width - Label));
            y += Tall;
        }
    }
}
