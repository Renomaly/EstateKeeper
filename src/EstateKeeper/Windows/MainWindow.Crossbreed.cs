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
/// Crossbreeding (Renomaly approved the mock-ups, 2026-12-24): from the seeds the player wants back to seeds they can come
/// by, step by step, with what that takes and how each patch is planted.
/// </summary>
internal sealed partial class MainWindow
{
    private const string CropChoice = "##cross-crop";
    private const int CrossAgainMs = 1_000, MostSeeds = 99;

    // In the order of CrossGoal.
    private static readonly string[] CrossGoals = ["Fewest days", "Lowest cost", "Most I already have"];

    // The patch the player chose for a crop, by its home and its number there.
    private readonly Dictionary<int, (Guid? Home, int Number)> crossWhere = [];
    private Crossing? crossing;
    private (int Step, int Bed) crossOpen;
    private string crossSearch = string.Empty;

    /// <summary>The plan, and what it was made from.</summary>
    /// <param name="At">When that was last looked at, in the system's ticks.</param>
    /// <param name="From">What it was made from: when that is still the same, so is the plan.</param>
    /// <param name="Patches">The patches to choose from.</param>
    /// <param name="Page">The plan and its words, or null when there's no way to the seeds.</param>
    private sealed record Crossing(long At, CrossBasis From, IReadOnlyList<CrossPatch> Patches, CrossPage? Page);

    /// <summary>What a plan is made from.</summary>
    private sealed record CrossBasis(int Target, int Wanted, CrossGoal Goal, long Hour, Dictionary<uint, SeedOffer> Offers, IReadOnlyList<CrossPatch> Patches, (int, Guid?, int)[] Where)
    {
        public bool Same(CrossBasis other) =>
            (Target, Wanted, Goal, Hour) == (other.Target, other.Wanted, other.Goal, other.Hour)
            && Patches.SequenceEqual(other.Patches)
            && Where.SequenceEqual(other.Where)
            && Offers.All(o => other.Offers.GetValueOrDefault(o.Key) == o.Value);
    }

    /// <summary>Gets the crop whose seeds are planned: the one the player chose last, or the first that can be crossed.</summary>
    private Crop CrossTarget
    {
        get
        {
            var crosses = plugin.Crops.Crosses;
            var chosen = plugin.Configuration.CrossTarget;
            return Crops.Find(crosses.For(chosen).Count > 0 ? chosen : crosses.Crossed.First())!;
        }
    }

    private Crossing CrossingNow()
    {
        var ticks = Environment.TickCount64;
        if (crossing is { } known && ticks - known.At < CrossAgainMs)
        {
            return known;
        }

        var now = DateTimeOffset.UtcNow;
        var configuration = plugin.Configuration;
        var patches = CrossPatch.Of(plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared), now);
        if (patches.Count == 0)
        {
            patches = [new CrossPatch(null, PlanterKind.Deluxe)];
        }

        browsePrices.Want(crossItems ??= [.. CropBook.Supplies]);
        var basis = new CrossBasis(
            CrossTarget.Id,
            Math.Clamp(configuration.CrossWanted, 1, MostSeeds),
            configuration.CrossGoal,
            now.Ticks / TimeSpan.TicksPerHour,
            CropBook.Supplies.ToDictionary(i => i, OfferOfSeed),
            patches,
            [.. crossWhere.Select(w => (w.Key, w.Value.Home, w.Value.Number))]);
        // The plan in use stays as it is, whatever prices do.
        if (plugin.Store.Data.Crossbreeding is [var use, ..] && (use.Target, use.Wanted, use.Goal) == (basis.Target, basis.Wanted, basis.Goal)
            && plugin.Gardener.Plans(now).Plans[0].Progress is var progress && progress.Plan(plugin.Crops.Crosses, SeedOf, SoilOf) is { } mine)
        {
            crossOpen = crossOpen.Step < mine.Steps.Count && crossOpen.Bed < mine.Steps[crossOpen.Step].Beds.Count ? crossOpen : default;
            return crossing = new Crossing(ticks, basis with { Hour = 0 }, patches, new CrossPage(mine, new GardenClock(now, TimeZoneInfo.Local), c => plugin.Crops.Name(c.Seed), plugin.Crops.Name, progress));
        }

        if (crossing is { } last && last.From.Same(basis))
        {
            return crossing = last with { At = ticks };
        }

        var request = new CrossRequest(basis.Target, basis.Wanted, basis.Goal, patches, SeedOf, SoilOf, now)
        {
            Where = crossWhere
                .Select(w => (Crop: w.Key, Patch: patches.FirstOrDefault(p => (p.Home?.Id, p.Number) == w.Value)))
                .Where(w => w.Patch is not null)
                .ToDictionary(w => w.Crop, w => w.Patch!),
        };
        var plan = CrossPlanner.Plan(plugin.Crops.Crosses, request);
        crossOpen = plan is not null && crossOpen.Step < plan.Steps.Count && crossOpen.Bed < plan.Steps[crossOpen.Step].Beds.Count ? crossOpen : default;
        return crossing = new Crossing(ticks, basis, patches, plan is null ? null : new CrossPage(plan, new GardenClock(now, TimeZoneInfo.Local), c => plugin.Crops.Name(c.Seed), plugin.Crops.Name));

        SeedOffer SeedOf(int crop) => SoilOf(Crops.Find(crop)!.Seed);
        SeedOffer SoilOf(uint item) => basis.Offers.GetValueOrDefault(item) ?? new SeedOffer();
    }

    private uint[]? crossItems;

    private SeedOffer OfferOfSeed(uint item)
    {
        var merchant = plugin.Sources.GilPrice(item);
        var board = browsePrices.Of(item).ToBuy;
        return new SeedOffer(plugin.MaterialHave(item, BagCount(item)), merchant is { } gil && !(board < gil) ? gil : board, merchant is not null || plugin.Crops.Gathered(item));
    }

    /// <summary>Gets the words on the page's picture.</summary>
    private HeaderWords CrossWords => plugin.Crops.Crosses.Crossed.Any() && CrossingNow().Page is { } page ? page.Heading : new(CrossPage.Title, "No way to these seeds yet", "No way to these yet");

    /// <summary>Has the plan made again, after the player chose something else.</summary>
    private void PlanCrossAgain() => crossing = crossing is null ? null : crossing with { At = 0 };

    private void DrawCrossbreed()
    {
        if (!plugin.Crops.Crosses.Crossed.Any())
        {
            // Another version may have been left on this page.
            OpenPage(MainTab.Gardens);
            return;
        }

        const float Side = 392, Between = 30, Least = 900;
        var scale = ImGuiHelpers.GlobalScale;
        var now = CrossingNow();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var small = SmallWindow || width < Least;
        DrawCrossBar(width, small);
        if (now.Page is not { } page)
        {
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, "None of the seeds that lead to these can be bought or gathered right now, and you don't have enough of them.");
            return;
        }

        var foot = page.Plan.ToGet > 0 || page.InUse || CanUse(page) || !small ? small ? 52f : 58f : 0;
        var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - (foot * scale);
        var at = ImGui.GetCursorScreenPos();
        var left = small ? width : width - Side - Between;
        DrawScroll("##cross-steps", bottom, () => DrawCrossSteps(page, left, small), left * scale);
        if (!small)
        {
            var middle = at.X + ((left + Between) * scale);
            ImGui.GetWindowDrawList().AddLine(at with { X = middle }, new Vector2(middle, bottom), ImGui.GetColorU32(Theme.Border), scale);
            ImGui.SetCursorScreenPos(new Vector2(middle + (Between * scale), at.Y));
            DrawScroll("##cross-patch", bottom, () => DrawCrossPatch(page, page.InUse ? [] : now.Patches, Side - Between), (Side - Between) * scale);
        }

        if (foot > 0)
        {
            DrawCrossFoot(page, foot, small);
        }

        DrawUndo();
    }

    // Tend the garden can plant it: all of its patches are there.
    private bool CanUse(CrossPage page) =>
        !page.InUse && plugin.Gardener.On && plugin.Configuration.GardeningPlants && page.Plan.Steps.All(s => s.Beds.All(b => b.Patch.Home is not null));

    /// <summary>Uses another plan, or none. The one before can be brought back for a few seconds.</summary>
    private void UseCross(CrossUse? use, string said)
    {
        var before = plugin.Store.Data.Crossbreeding;
        Put(use is null ? null : [use]);
        if (before is not null)
        {
            OfferUndo(said, () => Put(before));
        }

        void Put(List<CrossUse>? now)
        {
            plugin.Store.Data.Crossbreeding = now;
            crossing = null;
            tendWays.Clear();
            GardenChanged();
        }
    }

    /// <summary>What the plan is for, and what it should be best at.</summary>
    private void DrawCrossBar(float width, bool small)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var target = CrossTarget;
        var (picture, font) = small ? (30f, fonts.Stat) : (36f, fonts.Heading);
        var wanted = plugin.Configuration.CrossWanted;
        var label = small ? "Seeds" : "Seeds wanted";
        var count = pen.Width(fonts.Body, label) + 10 + (Widgets.StepperWidth(wanted) / scale);

        // The crop, which opens the list of all that can be crossed.
        var goals = small ? 0 : (Widgets.TabsWidth(CrossGoals) / scale) + 24;
        var name = pen.Fit(font, plugin.Crops.Name(target), width - picture - 11 - 22 - 24 - count - goals);
        var end = picture + 11 + pen.Width(font, name) + 22;
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        var clicked = ImGui.InvisibleButton("##cross-target", new Vector2(end, picture) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press("cross.target", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(pen.At(0, 0), pen.At(end, picture), 8 * scale);
        Widgets.PiecePicture(plugin.Crops.Icon(target), pen.At(0, 0), picture * scale);
        pen.Write(font, picture + 11, 0, picture, Theme.Pale, name);
        pen.Icon(FontAwesomeIcon.ChevronDown, end - 6, (picture / 2) + 1, 12, hovered ? Theme.Text : Theme.Muted);
        if (clicked)
        {
            crossSearch = string.Empty;
            ImGui.OpenPopup(CropChoice);
        }

        DrawCrossChoice();

        // How many.
        var x = small ? width - count : end + 24;
        pen.Write(fonts.Body, x, 0, picture, Theme.Muted, label);
        ImGui.SetCursorScreenPos(pen.At(x + count - (Widgets.StepperWidth(wanted) / scale), (picture - 26) / 2));
        if (Widgets.Stepper("cross-wanted", ref wanted, 1, MostSeeds))
        {
            plugin.Configuration.CrossWanted = wanted;
            plugin.SaveConfigurationSoon();
            PlanCrossAgain();
        }

        if (!small)
        {
            ImGui.SetCursorScreenPos(pen.At(width - goals + 24, (picture - 28) / 2));
            var goal = (int)plugin.Configuration.CrossGoal;
            if (Widgets.UnderlineTabs("cross-goal", CrossGoals, ref goal))
            {
                ChooseCrossGoal((CrossGoal)goal);
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, picture + (small ? 10 : 14)));
    }

    private void ChooseCrossGoal(CrossGoal goal)
    {
        plugin.Configuration.CrossGoal = goal;
        plugin.SaveConfigurationSoon();
        PlanCrossAgain();
    }

    private void DrawCrossChoice()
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
            if (!name.Contains(crossSearch.Trim(), StringComparison.CurrentCultureIgnoreCase) || !ImGui.Selectable($"{name}##cross-{crop.Id}", crop == CrossTarget))
            {
                continue;
            }

            plugin.Configuration.CrossTarget = crop.Id;
            plugin.SaveConfigurationSoon();
            crossWhere.Clear();
            crossOpen = default;
            PlanCrossAgain();
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>The steps of a round with their patches, whether it's done again, and what it takes.</summary>
    private void DrawCrossSteps(CrossPage page, float width, bool small)
    {
        const float Title = 22.5f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var y = 0f;
        for (var s = 0; s < page.Plan.Steps.Count; s++)
        {
            var step = page.Plan.Steps[s];
            y += s == 0 ? 0 : small ? 9 : 12;
            var after = pen.Write(fonts.Stat, 0, y, Title, Theme.Pale, $"Step {s + 1}") + 10;
            var goal = CrossGoals[(int)plugin.Configuration.CrossGoal];
            var room = width;
            if (small && s == 0)
            {
                // There's no room for the three of them beside the crop.
                room -= (Widgets.PlainComboWidth(goal) / scale) + 12;
                ImGui.SetCursorScreenPos(pen.At(room + 12, y + ((Title - (ImGui.GetFrameHeight() / scale)) / 2)));
                using var goals = Widgets.PlainCombo("##cross-goals", goal);
                for (var g = 0; goals && g < CrossGoals.Length; g++)
                {
                    if (ImGui.Selectable(CrossGoals[g], goal == CrossGoals[g]))
                    {
                        ChooseCrossGoal((CrossGoal)g);
                    }
                }
            }

            pen.Stand(fonts.Note, after, y + pen.Foot(fonts.Stat, Title), Theme.Muted, pen.Fit(fonts.Note, page.Dates(step), room - after));
            y += Title + (small ? 4 : 6);
            for (var b = 0; b < step.Beds.Count; b++)
            {
                y += DrawCrossPair(page, (s, b), pen, y, width, small) + 5;
            }
        }

        if ((small ? page.AgainBriefly : page.Again) is { } again)
        {
            y += small ? 4 : 6;
            pen.Icon(FontAwesomeIcon.Redo, 6, y + 10, 12, Theme.Muted);
            pen.Write(fonts.Note, 22, y, 18.9f, Theme.Muted, pen.Fit(fonts.Note, [again, page.AgainBriefly!], width - 22));
            y += 18.9f;
        }

        y = DrawCrossNeeds(page, pen, y + (small ? 10 : 15), width, small);
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 8) * scale);
    }

    /// <summary>The two crops of a patch and what they give. Returns how tall it is.</summary>
    private float DrawCrossPair(CrossPage page, (int Step, int Bed) place, Lettering pen, float y, float width, bool small)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var bed = page.Plan.Steps[place.Step].Beds[place.Bed];
        var (tall, picture) = Theme.Display switch
        {
            _ when small => (50f, 32f),
            DisplayOption.Immersive => (62f, 42f),
            DisplayOption.Compact => (54f, 36f),
            _ => (48f, 30f),
        };
        var open = !small && place == crossOpen;
        var (min, max) = (pen.At(0, y), pen.At(width, y + tall));
        var hovered = false;
        if (!small)
        {
            // A small window has no room for how the patch is planted.
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##cross-{place.Step}-{place.Bed}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"cross.{place.Step + 1}.{place.Bed + 1}", ref clicked);
#endif
            hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            crossOpen = clicked ? place : crossOpen;
        }

        ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(open || hovered ? Theme.Surface2 : Theme.Surface), 12 * scale);
        Widgets.Outline(min, max, 12 * scale);
        var middle = y + (tall / 2);
        var x = 10f;
        Picture(bed.Pair.One);
        Between(FontAwesomeIcon.Plus, 9);
        Picture(bed.Pair.Other);
        Between(FontAwesomeIcon.ArrowRight, 12);
        Picture(bed.Gives.Id);
        x += 14;

        var end = width - 14;
        var upTo = CrossPage.UpTo(bed, small);
        var where = CrossPage.Place(bed.Patch, crossing!.Patches);
        var (top, line) = (middle - 19.5f, 19.5f);
        var name = plugin.Crops.Name(bed.Gives);
        var (first, second) = (0f, 0f);
        if (small)
        {
            first = second = pen.Right(fonts.Note, end, y, tall, Theme.Muted, upTo) - 10;
        }
        else
        {
            // The home without the patch's number where there's no room for both.
            var room = Math.Max(end - x - 12 - pen.Width(fonts.Strong, name), (end - x) * 0.4f);
            first = pen.Right(fonts.Body, end, top, line, Theme.Text, pen.Fit(fonts.Body, bed.Patch.Home is { } home ? [where, HomeText.Name(home)] : [where], room)) - 12;
            second = pen.Right(fonts.Note, end, top + line, line, Theme.Muted, upTo) - 12;
        }

        pen.Write(fonts.Strong, x, top, line, Theme.Text, pen.Fit(fonts.Strong, name, first - x));
        pen.Write(fonts.Note, x, top + line, line, Theme.Muted, pen.Fit(fonts.Note, small ? where : page.Pair(bed), second - x));
        return tall;

        void Picture(int crop)
        {
            Widgets.PiecePicture(plugin.Crops.Icon(Crops.Find(crop)!), pen.At(x, middle - (picture / 2)), picture * scale);
            if (ImGui.IsMouseHoveringRect(pen.At(x, middle - (picture / 2)), pen.At(x + picture, middle + (picture / 2))) && ImGui.IsWindowHovered())
            {
                Widgets.Tooltip(plugin.Crops.Name(Crops.Find(crop)!));
            }

            x += picture;
        }

        void Between(FontAwesomeIcon icon, float size)
        {
            var room = small ? 24 : 30;
            pen.Icon(icon, x + (room / 2), middle, size, Theme.Muted);
            x += room;
        }
    }

    /// <summary>The seeds and soils of a round, and how many of them the player has. Returns where it ends.</summary>
    private float DrawCrossNeeds(CrossPage page, Lettering pen, float y, float width, bool small)
    {
        const float Gap = 26, Least = 270;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var after = pen.Write(fonts.Stat, 0, y, 22.5f, Theme.Pale, page.NeedsTitle) + 10;
        pen.Stand(fonts.Note, after, y + pen.Foot(fonts.Stat, 22.5f), Theme.Muted, page.ToGet);
        y += 22.5f + (small ? 4 : 6);
        var across = width >= (2 * Least) + Gap ? 2 : 1;
        var wide = (width - ((across - 1) * Gap)) / across;
        var (tall, picture) = small || Theme.Display == DisplayOption.Minimal ? (34f, 24f) : (40f, 30f);
        var needs = page.Plan.Needs;
        for (var i = 0; i < needs.Count; i++)
        {
            var need = needs[i];
            var (x, top) = (i % across * (wide + Gap), y + (i / across * tall));
            Widgets.Rule(pen.At(x, top), wide * scale);
            Widgets.PiecePicture(plugin.Crops.Icon(need.Item), pen.At(x, top + ((tall - picture) / 2)), picture * scale);
            var done = need.ToGet == 0;
            var words = $"{Figure(need.Have)} of {Figure(need.Need)}";
            var end = pen.Right(done ? fonts.NoteStrong : fonts.Note, x + wide, top, tall, done ? Theme.Good : Theme.Muted, words) - 12;
            if (done)
            {
                pen.Icon(FontAwesomeIcon.Check, end + 1, top + (tall / 2), 11, Theme.Good);
                end -= 14;
            }

            pen.Write(fonts.Body, x + picture + 11, top, tall, Theme.Text, pen.Fit(fonts.Body, plugin.Crops.Name(need.Item), end - x - picture - 11));
            if (OnRow(pen.At(x, top), pen.At(x + wide, top + tall)))
            {
                Widgets.Tooltip(CrossSource(need));
            }
        }

        return y + ((needs.Count + across - 1) / across * tall);
    }

    // Where a seed or soil comes from, as far as that's known.
    private string CrossSource(CrossNeed need)
    {
        var name = plugin.Crops.Name(need.Item);
        var merchant = plugin.Sources.GilPrice(need.Item) is { } gil && need.Offer.Price == gil;
        var price = need.Offer.Price is { } each ? $"{Figure(each)} gil each {(merchant ? "from a merchant" : "on the market board")}" : null;
        var gathered = plugin.Crops.Gathered(need.Item) ? "can be gathered" : null;
        return $"{name}\n{HeaderWords.Capital(string.Join(", ", new[] { price, gathered }.OfType<string>().DefaultIfEmpty("nobody is known to sell it")))}.";
    }

    /// <summary>How the open patch is planted.</summary>
    private void DrawCrossPatch(CrossPage page, IReadOnlyList<CrossPatch> patches, float width)
    {
        const float Gap = 8, Tall = 84, Picture = 42;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var bed = page.Plan.Steps[crossOpen.Step].Beds[crossOpen.Bed];

        // Which patch it is, to choose another one.
        var kind = GardenPage.PatchName(bed.Patch.Kind);
        var wide = patches.Count > 1 ? Widgets.PlainComboWidth(kind) / scale : pen.Width(fonts.Note, kind);
        var title = $"Step {crossOpen.Step + 1}";
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, pen.Fit(fonts.Stat, bed.Patch.Home is { } home ? [$"{title} in {HomeText.Name(home)}", title] : [title], width - wide - 10));
        if (patches.Count > 1)
        {
            ImGui.SetCursorScreenPos(pen.At(width - wide, (22.5f - (ImGui.GetFrameHeight() / scale)) / 2));
            using var choice = Widgets.PlainCombo("##cross-patches", kind);
#if QA_BUILD
            Qa.QaProbe.MarkItem("cross.patch");
#endif
            foreach (var patch in choice ? patches : [])
            {
                var words = $"{CrossPage.Place(patch, patches)}, {char.ToLowerInvariant(GardenPage.PatchName(patch.Kind)[0])}{GardenPage.PatchName(patch.Kind)[1..]}";
                if (ImGui.Selectable($"{words}##{patch.Home?.Id}-{patch.Number}", patch == bed.Patch))
                {
                    PlantCrossIn(page, bed, patch);
                }
            }
        }
        else
        {
            pen.Write(fonts.Note, width - wide, 0, 22.5f, Theme.Muted, kind);
        }

        var (beds, across) = bed.Patch.Kind switch
        {
            PlanterKind.Round => (RoundBeds, 2),
            PlanterKind.Oblong => (OblongBeds, 3),
            _ => (DeluxeBeds, 3),
        };
        var y = 22.5f + 9;
        var side = (width - ((across - 1) * Gap)) / across;
        for (var i = 0; i < beds.Length; i++)
        {
            var (x, top) = (i % across * (side + Gap), y + (i / across * (Tall + Gap)));
            var middle = x + (side / 2);
            if (beds[i] == 0)
            {
                Middle("Planted in", top + (Tall / 2) - 21);
                Middle("this order", top + (Tall / 2));
                continue;

                void Middle(string words, float line) => pen.Write(fonts.Lead, middle - (pen.Width(fonts.Lead, words) / 2), line, 21, Theme.Pale, words);
            }

            var crop = Crops.Find(bed.Order[beds[i] - 1])!;
            draw.AddRectFilled(pen.At(x, top), pen.At(x + side, top + Tall), ImGui.GetColorU32(crop.Id == bed.Pair.One ? Theme.Surface : Theme.Surface2), 12 * scale);
            Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(middle - (Picture / 2), top + 10), Picture * scale);
            var turn = CrossPage.Turn(beds[i], bed.Patch.Beds);
            pen.Write(fonts.Note, middle - (pen.Width(fonts.Note, turn) / 2), top + 10 + Picture + 4, 18.9f, Theme.Text, turn);
            if (OnRow(pen.At(x, top), pen.At(x + side, top + Tall)))
            {
                Widgets.Tooltip($"{plugin.Crops.Name(crop.Seed)} in bed {beds[i]}");
            }
        }

        y += (((beds.Length / across) * (Tall + Gap)) - Gap) + 12;
        foreach (var line in pen.Wrap(fonts.Note, $"A bed is crossed the moment it's planted, with a crop beside it. Bed 1 has none yet, so it only gets {plugin.Crops.Name(Soils.Potting)}.", width))
        {
            pen.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        y += 11;
        foreach (var (label, words) in page.About(bed, Soils.Best))
        {
            const float Row = 33;
            Widgets.Rule(pen.At(0, y), width * scale);
            var from = pen.Write(fonts.Note, 0, y, Row, Theme.Muted, label) + 12;
            pen.Right(fonts.Body, width, y, Row, Theme.Text, pen.Fit(fonts.Body, words, width - from));
            y += Row;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 4) * scale);
    }

    /// <summary>Plants a cross in another patch. What the plan had there at the same time goes where this one was.</summary>
    private void PlantCrossIn(CrossPage page, CrossBed bed, CrossPatch patch)
    {
        var there = page.Plan.Steps[crossOpen.Step].Beds.FirstOrDefault(b => b.Patch == patch);
        if (there is not null && there != bed)
        {
            crossWhere[there.Gives.Id] = (bed.Patch.Home?.Id, bed.Patch.Number);
        }

        crossWhere[bed.Gives.Id] = (patch.Home?.Id, patch.Number);
        PlanCrossAgain();
    }

    /// <summary>When it starts or how far it is, the button that uses it, and the one that puts what's missing on a list.</summary>
    private void DrawCrossFoot(CrossPage page, float tall, bool small)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var window = ImGui.GetWindowPos();
        var side = SmallWindow ? 18f : 32f;
        var width = ImGui.GetWindowWidth() / scale;
        var min = new Vector2(window.X, window.Y + ImGui.GetWindowHeight() - (tall * scale));
        var max = min + new Vector2(width, tall) * scale;
        draw.PushClipRect(min, max, false);
        draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottom);
        Widgets.Rule(min, width * scale);
        draw.PopClipRect();
        footFrame = ImGui.GetFrameCount();

        var pen = new Lettering(draw, min);
        var end = width - side;
        var usable = CanUse(page);
        List<WindowFrame.Button> buttons = [];
        if (usable)
        {
            buttons.Add(new("use", "Use this plan", () => UseCross(CrossUse.Of(page.Plan, plugin.Configuration.CrossGoal, DateTimeOffset.UtcNow), "You use another plan now."), $"{TendPage.Press} then plants each step when its patch is free, with seeds and soil from your bags.", FontAwesomeIcon.Seedling, Main: true));
        }
        else if (page.InUse)
        {
            buttons.Add(new("stop", "Stop this plan", () => UseCross(null, "The plan is stopped."), "What's planted stays. Free beds get the crop you chose for them again."));
        }

        if (page.Plan.ToGet is > 0 and var missing)
        {
            buttons.Add(new("shop", $"Add {Figure(missing)} to Shopping", () => ShopForCross(page), "Puts the seeds and soils you don't have on a shopping list of their own.", FontAwesomeIcon.ShoppingCart, Main: !usable));
        }

        var frame = new WindowFrame("cross", Low: small);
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

        if (!small)
        {
            pen.Write(fonts.Note, side, 0, tall, Theme.Muted, pen.Fit(fonts.Note, page.Starts, end - side));
        }
    }

    /// <summary>Puts what the first round still takes on a list named after the crop, and opens it.</summary>
    private void ShopForCross(CrossPage page)
    {
        var data = plugin.Store.Data;
        var name = $"{plugin.Crops.Name(page.Plan.Target)} crossbreed";
        var list = data.DecorProjects.Find(p => p.IsShoppingList && p.Name == name) ?? NewShoppingList(name);
        foreach (var need in page.Plan.Needs.Where(n => n.ToGet > 0))
        {
            // A list counts what the player has by itself, so it gets all that the round takes.
            if (data.Wishlist.FirstOrDefault(w => w.ProjectId == list.Id && w.ItemId == need.Item) is { } line)
            {
                line.Quantity = need.Need;
            }
            else if (plugin.Market.Find(need.Item) is { } item)
            {
                AddLine(list, item, need.Need, ItemQuality.Any);
            }
        }

        SaveListChange();
        SelectShoppingAlone(ShoppingSource.Of(list));
        ShowShoppingView(0);
        OpenPage(MainTab.Shopping);
    }
}
