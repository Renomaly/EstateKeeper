using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Crosses beside crops that already grow, for any crop and any patch (Renomaly, 2026-12-26; mock-ups 53 to 55): what the empty beds
/// can give, and what happens to a crop that's ready before its partner. Nothing happens by itself: what the player chooses becomes
/// one of today's tasks, or a job for the next round when automatic gardening is on.
/// </summary>
internal sealed partial class MainWindow
{
    private const string CrossAsk = "garden-cross-ask";

    // How long the results are kept, so that they aren't worked out in every frame.
    private const long IdeasAgainMs = 1_000;

    // The beds the player is choosing for, and what they have chosen so far.
    private readonly List<BedPlace> crossBeds = [];
    private int crossGives, crossSeed;
    private uint crossSoil = Soils.Best.Item;
    private bool crossAgain = true, crossOwned, crossAllSeeds;
    private string crossFind = string.Empty;
    private (int Gives, int Seed, uint Soil)? crossListed;
    private (string For, long At, IReadOnlyList<CrossResult> Results)? crossIdeas;

    /// <summary>What a bed's cross sells for, and whether that hardly ever happens.</summary>
    private (long? Worth, bool Rare) WorthOf(Crop crop)
    {
        var price = plugin.CrossPlans.Prices.Of(crop.Seed);
        return (price.ToBuy, price is { Known: true, SoldADay: not >= 1 });
    }

    private IReadOnlyList<CrossResult> CrossesFor(IReadOnlyList<BedSpot> beds, bool owned, DateTimeOffset now)
    {
        var ticks = Environment.TickCount64;
        var key = $"{owned};{string.Join(",", beds.Select(b => $"{b.Planter.Number}.{b.Bed.Number}"))};{string.Join(",", beds.Select(b => b.Planter).Distinct().SelectMany(p => p.Beds).Select(b => $"{b.Crop}{b.Look}"))}";
        if (crossIdeas is not { } known || known.For != key || ticks - known.At >= IdeasAgainMs)
        {
            var plans = plugin.CrossPlans;
            plans.WantPrices();
            var offers = plans.Offers(now);
            crossIdeas = known = (key, ticks, CrossIdeas.Of([.. beds.Select(b => (b.Planter, b.Bed))], plugin.Crops.Crosses, CrossOutlook.Even, i => offers.GetValueOrDefault(i) ?? new(), plugin.Gardener.Plans(now).Needs, owned));
        }

        return known.Results;
    }

    // The beds that are free for whatever the player wants. A plan keeps its own, and nothing is planted while the garden is checked.
    private static List<BedSpot> OpenBeds(AllGardens all, HomeGarden garden) =>
        garden.Page.Garden.Checking ? [] : [.. garden.Page.Spots.Where(s => !s.Pot && s.Reading.State == BedState.Empty && all.Keeps(garden.Home, s.Planter) is null)];

    /// <summary>What the empty beds can give beside the crops that already grow, the most useful first, and what the player chose for them.</summary>
    private void DrawCrossIdeas(AllGardens all, HomeGarden garden, float width, DateTimeOffset now)
    {
        var (home, page) = garden;
        var open = OpenBeds(all, garden);
        var chosen = open.Where(s => s.Bed.ThenGives > 0).ToList();
        var free = open.Except(chosen).ToList();
        var results = free.Count == 0 ? [] : CrossesFor(free, owned: false, now);
        if (results.Count == 0 && chosen.Count == 0)
        {
            return;
        }

        Space(20);
        var fonts = plugin.Fonts;
        var pen = CareHead("Crosses for the empty beds", width, results.Count == 0 ? null : ($"See all {results.Count}", "garden.crosses", () => AskForCross(home, free, results[0])));
        var y = 0f;
        foreach (var group in chosen.GroupBy(s => (s.Bed.Then, s.Bed.ThenGives)))
        {
            var (gives, seed) = (Crops.Find(group.Key.ThenGives)!, Crops.Find(group.Key.Then ?? 0)!);
            if (CrossRow(pen, y, width, $"chosen-{gives.Id}-{seed.Id}", gives, plugin.Crops.Name(gives), $"{plugin.Crops.Name(seed)} in {page.Where([.. group])}", new("Change", Tone.Plain), string.Empty))
            {
                ChangeCross(home, [.. group]);
            }

            y += CrossTall;
        }

        if (results.Count > 0)
        {
            const float Line = 36;
            if (y > 0)
            {
                Widgets.Rule(pen.At(0, y), width * ImGuiHelpers.GlobalScale);
            }

            var beside = results.SelectMany(r => r.Seeds).SelectMany(s => s.Spots).DistinctBy(s => s.Bed).ToList();
            var partners = GoalWords.Listed([.. results.SelectMany(r => r.Seeds).SelectMany(s => s.Spots).Select(s => s.Partner).Distinct().Select(c => plugin.Crops.Names.Many(Crops.Find(c)!))]);
            var where = HeaderWords.Capital(page.Where([.. free.Where(f => beside.Exists(s => s.Bed == f.Bed))]));
            var are = beside.Count == 1 ? "is" : "are";
            pen.Write(fonts.Note, 0, y, Line, Theme.Muted, pen.Fit(fonts.Note, [$"{where} {are} beside your {partners}.", $"{where} {are} beside a crop to cross with."], width));
            y += Line;
            foreach (var result in results.Take(3))
            {
                var (worth, rare) = WorthOf(result.Gives);
                var price = PriceWords(result.Best.Crop.Seed, now);
                if (CrossRow(pen, y, width, $"{result.Gives.Id}", result.Gives, ResultWords(result, result.Best), $"Plant {plugin.Crops.Name(result.Best.Crop)}{(price.Length > 0 ? $", {price}" : string.Empty)}", worth is { } gil ? new($"{gil:N0} gil", Tone.Plain) : default, result.Needed ? "for your plan" : worth is null ? "not for sale" : rare ? "rarely sold" : "each seed"))
                {
                    AskForCross(home, free, result);
                }

                y += CrossTall;
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * ImGuiHelpers.GlobalScale);
    }

    private const float CrossTall = 60;

    // What a seed costs, or how many the player has of it.
    private string PriceWords(uint seed, DateTimeOffset now)
    {
        var offer = plugin.CrossPlans.Offers(now).GetValueOrDefault(seed);
        return offer is { Owned: > 0 } ? $"you have {offer.Owned:N0}" : offer?.Price is { } gil ? $"{gil:N0} gil" : string.Empty;
    }

    // Everything that can come out, what's wanted first.
    private string ResultWords(CrossResult result, CrossSeed seed) => string.Join(" or ", result.With(seed).Select(plugin.Crops.Name));

    /// <summary>One line that opens the window: a result with its picture, the seed to plant, and what it's worth. Returns true when clicked.</summary>
    private bool CrossRow(Lettering pen, float y, float width, string id, Crop crop, string title, string about, StatusText worth, string note)
    {
        const float Picture = 42, From = Picture + 13;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        if (y > 0)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
        }

        var (min, max) = (pen.At(0, y), pen.At(width, y + CrossTall));
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##cross-{id}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"garden.cross.{id}", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(min, max);
        }

        Widgets.Outline(min, max, 6 * scale);
        Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(0, y + ((CrossTall - Picture) / 2)), Picture * scale);
        var top = y + ((CrossTall - 41) / 2);
        var end = width - 18;
        pen.Icon(FontAwesomeIcon.ChevronRight, width - 5, y + (CrossTall / 2), 11, Theme.Muted);
        var left = end;
        if (worth.Words is { Length: > 0 } words)
        {
            left = pen.Right(note.Length == 0 ? fonts.Note : fonts.Strong, end, note.Length == 0 ? y : top, note.Length == 0 ? CrossTall : 21, note.Length == 0 ? Theme.Muted : Theme.Text, words);
        }

        var under = note.Length > 0 ? pen.Right(fonts.Note, end, top + 21, 20, Theme.Muted, note) : left;
        var (name, plant) = (pen.Fit(fonts.Strong, title, Math.Min(left, end) - From - 12), pen.Fit(fonts.Note, about, under - From - 12));
        pen.Write(fonts.Strong, From, top, 21, Theme.Text, name);
        pen.Write(fonts.Note, From, top + 21, 20, Theme.Muted, plant);
        if (hovered && (name != title || plant != about))
        {
            Widgets.Tooltip($"{title}\n{about}");
        }

        return clicked;
    }

    private void AskForCross(Estate home, IEnumerable<BedSpot> beds, CrossResult result)
    {
        StartCross(home, beds);
        (crossGives, crossSeed) = (result.Gives.Id, result.Best.Crop.Id);
    }

    // The player goes back to what they chose.
    private void ChangeCross(Estate home, IReadOnlyList<BedSpot> beds)
    {
        StartCross(home, beds);
        var bed = beds[0].Bed;
        (crossGives, crossSeed, crossSoil, crossAgain) = (bed.ThenGives, bed.Then ?? 0, bed.ThenSoil, !bed.ThenOnce);
    }

    private void StartCross(Estate home, IEnumerable<BedSpot> beds)
    {
        crossBeds.Clear();
        crossBeds.AddRange(beds.Select(b => PlaceOf(home, b)));
        (crossGives, crossSeed, crossSoil, crossAgain) = (0, 0, Soils.Best.Item, true);
        (crossOwned, crossAllSeeds, crossFind, crossListed) = (false, false, string.Empty, null);
        Question.Open(CrossAsk);
    }

    /// <summary>The window that chooses what some beds should give, with which seed and soil, and says how that goes.</summary>
    private void DrawCrossQuestion(AllGardens all, HomeGarden garden, DateTimeOffset now)
    {
        const float Listed = 3.5f;
        var (home, page) = garden;
        var open = true;
        var ripe = page.Spots.Any(s => s.Reading.State is BedState.Ready or BedState.Stays && crossBeds.Contains(PlaceOf(home, s)));
        using var question = Question.Ask(CrossAsk, ripe ? "Cross the ripe beds" : "Cross the empty beds", 540, ref open, tallest: 860);
        if (!question)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var beds = page.Spots.Where(s => crossBeds.Contains(PlaceOf(home, s)) && s.Reading.State is BedState.Empty or BedState.Ready or BedState.Stays && all.Keeps(home, s.Planter) is null).ToList();
        var results = beds.Count == 0 ? [] : CrossesFor(beds, crossOwned, now);
        if (results.Count == 0 && !crossOwned)
        {
            // Something was planted or harvested in the meantime.
            Question.Close();
            return;
        }

        var shown = CrossIdeas.Find(results, crossFind, plugin.Crops.Name);
        var chosen = shown.FirstOrDefault(r => r.Gives.Id == crossGives) ?? (shown.Count > 0 ? shown[0] : null);
        var way = chosen?.Seeds.FirstOrDefault(s => s.Crop.Id == crossSeed) ?? chosen?.Best;
        var spots = way is null ? beds : [.. beds.Where(b => way.Spots.Any(s => s.Bed == b.Bed))];
        Question.Explain($"{HomeText.Name(home)}, {page.Where(spots)}{(way is null ? string.Empty : $", beside {GoalWords.Listed([.. way.Spots.Select(s => s.Partner).Distinct().Select(c => plugin.Crops.Names.Many(Crops.Find(c)!))])}")}");

        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = Head("What you want", 30);
        pen.Right(fonts.Note, width - 38 - 9, 2, 22, Theme.Muted, "Only seeds I own");
        ImGui.SetCursorScreenPos(pen.At(width - 38, 2));
        var owned = Widgets.Toggle("##cross-owned", ref crossOwned);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.cross-owned", ref owned, crossOwned);
#endif
        ImGui.SetCursorScreenPos(pen.At(0, 30));
        ImGui.SetNextItemWidth(-1);
        var seeds = results.SelectMany(r => r.Seeds).Select(s => s.Crop).Distinct().Count();
        Widgets.SearchField("##cross-search", $"Search {HeaderWords.Counted(results.Count, "result")} and {HeaderWords.Counted(seeds, "seed")}", ref crossFind, 40);
        if (chosen is null || way is null)
        {
            Question.Explain(results.Count == 0 ? "None of your seeds crosses with the crops beside these beds." : "Nothing matches.");
            return;
        }

        using (var list = ImRaii.Child("##cross-list", new Vector2(0, Math.Min(Listed, shown.Count) * PickTall * scale)))
        {
            using var rows = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            foreach (var result in list ? shown : [])
            {
                var (worth, rare) = WorthOf(result.Gives);
                var on = result == chosen;
                var note = $"{(result.Needed ? "for your plan, " : rare ? "rarely sold, " : string.Empty)}{(worth is { } gil ? on ? $"{gil:N0} gil each" : $"{gil:N0}" : "not for sale")}";
                if (DrawPick($"cross-{result.Gives.Id}", plugin.Crops.Icon(result.Gives), ResultWords(result, on ? way : result.Best), note, on))
                {
                    (crossGives, crossSeed) = (result.Gives.Id, result.Best.Crop.Id);
                }
            }
        }

        // The seed: the best three, the one that's chosen among them, or all of them.
        ImGuiHelpers.ScaledDummy(4f);
        pen = Head("Seed to plant", 28);
        var share = way.Spots.Min(s => s.Pair.Share(chosen.Gives.Id));
        pen.Right(fonts.Note, width, 2, 22, Theme.Muted, way.Gives.Count > 1 ? "one of two results" : share < 1 ? "only possible result, every other cross" : "only possible result");
        var few = chosen.Seeds.Take(3).Contains(way) ? chosen.Seeds.Take(3) : [way, .. chosen.Seeds.Take(2)];
        List<(string, bool, string, Action)> chips = [.. (crossAllSeeds ? chosen.Seeds : few).Select(s => ($"{plugin.Crops.Name(s.Crop)}{(PriceWords(s.Crop.Seed, now) is { Length: > 0 } price ? $"  {price}" : string.Empty)}", s == way, $"seed.{s.Crop.Id}", (Action)(() => crossSeed = s.Crop.Id)))];
        if (chosen.Seeds.Count > 3)
        {
            chips.Add((crossAllSeeds ? "Fewer" : $"{chosen.Seeds.Count - 3} more", false, "seeds", () => crossAllSeeds = !crossAllSeeds));
        }

        if (crossAllSeeds)
        {
            using var many = ImRaii.Child("##cross-seeds", new Vector2(0, 3.6f * 35 * scale));
            if (many)
            {
                Chips(chips);
            }
        }
        else
        {
            Chips(chips);
        }

        ImGuiHelpers.ScaledDummy(4f);
        pen = Head("Thanalan Topsoil", 28);
        pen.Right(fonts.Note, width, 2, 22, Theme.Muted, "chance in each bed");
        Chips([.. Soils.ForCrossing.Select((s, n) => ($"Grade {3 - n}  {way.Likely(chosen.Gives.Id, s.Item, CrossOutlook.Even) / way.Spots.Count:P0}".Replace(" %", "%", StringComparison.Ordinal), s.Item == crossSoil, $"soil.{3 - n}", (Action)(() => crossSoil = s.Item)))]);

        ImGuiHelpers.ScaledDummy(6f);
        var plan = new CrossChosen(way, chosen.Gives, crossSoil, crossAgain);
        DrawCrossDays(plan.Days(page, plugin.Crops.Names, CrossOutlook.Even), width);

        pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Write(fonts.Body, 0, 2, 24, Theme.Text, "Replant each crop when it's ready");
        ImGui.SetCursorScreenPos(pen.At(width - 38, 3));
        var again = Widgets.Toggle("##cross-again", ref crossAgain);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.cross-again", ref again, crossAgain);
#endif
        ImGui.SetCursorScreenPos(pen.At(0, 28));
        ImGui.Dummy(new Vector2(1, 2) * scale);

        var adds = Widgets.PrimaryButton("Add to Today##cross-add", icon: FontAwesomeIcon.Seedling);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.cross-add", ref adds);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(plugin.Gardener.On && plugin.Configuration.GardeningPlants ? "The next round here plants them." : "It becomes one of your tasks for this garden.");
        }

        // A list for them alone. The player goes on here.
        var offers = plugin.CrossPlans.Offers(now);
        SeedOffer Offer(uint item) => offers.GetValueOrDefault(item) ?? new();
        var buys = CrossChosen.ToBuy(way.Spots.Count, way.Crop, crossSoil, Offer);
        var listed = crossListed == (chosen.Gives.Id, way.Crop.Id, crossSoil);
        var words = listed ? "On your shopping list" : "Add to Shopping";
        Widgets.Beside(Widgets.ButtonWidth(words), 8 * scale);
        using (ImRaii.Disabled(listed || buys is { Seeds: 0, Soils: 0 }))
        {
            var shops = Widgets.Button($"{words}##cross-shop");
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.cross-shop", ref shops);
#endif
            if (shops)
            {
                PutOnList($"{plugin.Crops.Name(chosen.Gives)} crosses", [(way.Crop.Seed, way.Spots.Count), (crossSoil, way.Spots.Count)]);
                crossListed = (chosen.Gives.Id, way.Crop.Id, crossSoil);
            }
        }

        Question.Explain(CostWords(plan, buys, Offer));
        if (beds.Exists(b => b.Bed.ThenGives > 0 && b.Reading.State == BedState.Empty))
        {
            var none = Widgets.LinkText("Leave them empty", quiet: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.cross-none", ref none);
#endif
            if (none)
            {
                ChooseCross(home, "The beds stay empty.", page, () => beds.ForEach(b => b.Bed.Choose(null)));
            }
        }

        if (adds)
        {
            ChooseCross(home, $"{HeaderWords.Capital(page.Where(spots))} {(spots.Count == 1 ? "gets" : "get")} {plugin.Crops.Name(way.Crop)}.", page, plan.Choose);
        }

        Lettering Head(string text, float line)
        {
            var head = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            head.Write(fonts.Stat, 0, 2, 22.5f, Theme.Pale, text);
            ImGui.SetCursorScreenPos(head.At(0, line));
            return head;
        }

        void Chips(IReadOnlyList<(string Words, bool On, string Mark, Action Do)> choices)
        {
            for (var i = 0; i < choices.Count; i++)
            {
                var (text, on, mark, act) = choices[i];
                if (i > 0)
                {
                    Widgets.Beside(Widgets.ChipWidth(text, tick: false), 7 * scale);
                }

                var clicked = Widgets.Chip(text, on, tick: false);
#if TEST_COMMANDS
                Qa.TestHook.Press($"garden.cross-{mark}", ref clicked, on);
#endif
                if (clicked)
                {
                    act();
                }
            }
        }
    }

    // What the player chose is there for every page at once, and can be taken back.
    private void ChooseCross(Estate home, string says, GardenPage page, Action choose)
    {
        var before = page.Garden.Planters.SelectMany(p => p.Beds).Select(b => (Bed: b, b.Then, b.ThenSoil, b.ThenGives, b.ThenOnce, b.Kept)).ToList();
        choose();
        Corrected();
        Question.Close();
        OfferUndo(says, () =>
        {
            foreach (var (bed, then, soil, gives, once, kept) in before)
            {
                bed.Choose(then, soil, gives, once);
                bed.Kept = kept && bed.Look == BedLook.Ready;
            }

            Corrected();
        });
    }

    // What it takes now, and what planting the crops beside them again takes later.
    private string CostWords(CrossChosen plan, (int Seeds, int Soils, long? Gil) buys, Func<uint, SeedOffer> offers)
    {
        var names = plugin.Crops;
        List<string> things = [];
        if (buys.Seeds > 0)
        {
            things.Add($"{buys.Seeds} {names.Names.Seeds(plan.Seed.Crop)}");
        }

        if (buys.Soils > 0)
        {
            things.Add($"{buys.Soils} {names.Name(plan.Soil)}");
        }

        var now = things.Count == 0 ? "You have the seeds and the soil already." : $"To buy: {GoalWords.Listed(things)}{(buys.Gil is { } gil ? $", about {gil:N0} gil" : string.Empty)}.";
        if (!plan.Again || plan.Partners.Count == 0)
        {
            return now;
        }

        var count = plan.Partners.Count;
        var later = plan.Partners.GroupBy(p => p.Bed.Crop).Sum(g => g.Count() * ((offers(Crops.Find(g.Key)!.Seed).Costs ?? 0) + (offers(plan.Soil).Costs ?? 0)));
        return $"{now} Replanting the {HeaderWords.Counted(count, "bed")} beside them takes about {later:N0} gil more.";
    }

    /// <summary>What happens on which day, in a frame.</summary>
    private void DrawCrossDays(IReadOnlyList<CrossDay> days, float width)
    {
        const float Pad = 14, Line = 46, When = 74;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var tall = (2 * Pad) + (days.Count * Line) - 4;
        draw.AddRectFilled(pen.At(0, 0), pen.At(width, tall), ImGui.GetColorU32(Theme.Surface2), 12 * scale);
        for (var i = 0; i < days.Count; i++)
        {
            var y = Pad + (i * Line);
            var room = width - (2 * Pad) - When;
            pen.Write(fonts.NoteStrong, Pad + 2, y, 21, Theme.Pale, days[i].When);
            pen.Write(fonts.Strong, Pad + When, y, 21, Theme.Text, pen.Fit(fonts.Strong, days[i].What, room));
            pen.Write(fonts.Note, Pad + When, y + 20, 19, Theme.Muted, pen.Fit(fonts.Note, days[i].More, room));
        }

        ImGui.Dummy(new Vector2(width, tall) * scale);
    }

    /// <summary>Crops that are ready while the ones beside them still grow: replant them, keep them as partners, or only harvest them.</summary>
    private void DrawEarlyCrops(AllGardens all, HomeGarden garden, float width, DateTimeOffset now)
    {
        const float Row = 62, From = 32;
        var (home, page) = garden;
        if (page.Garden.Checking)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var names = plugin.Crops.Names;
        var offers = plugin.CrossPlans.Offers(now);
        var many = EarlyCrop.Of(page, plugin.Crops.Crosses, p => all.Keeps(home, p) is null);
        foreach (var early in many)
        {
            plugin.CrossPlans.WantPrices();
            Space(20);
            var pen = CareHead(many.Count == 1 ? "Ready before their partners" : $"{names.Many(early.Crop)} before their partners", width);
            var ready = early.Beside.Max(s => s.Reading.ReadyAt);
            var until = ready is { } at ? $"{(early.Beside.Any(s => page.AtLatest(s.Reading)) ? "by" : "on")} {page.Clock.ShortDate(page.Clock.Ripe(at))}" : "later";
            var (partner, one) = (early.Beside.Count == 1 ? names.One(early.Partner) : names.Many(early.Partner), early.Beds.Count == 1);
            pen.Write(fonts.Note, 0, 0, 36, Theme.Muted, pen.Fit(fonts.Note, $"The {partner} beside {(one ? "it" : "them")} {(early.Beside.Count == 1 ? "is" : "are")} ready {until}.", width));

            var count = early.Beds.Count;
            var buys = CrossChosen.ToBuy(count, early.Crop, early.Soil, i => offers.GetValueOrDefault(i) ?? new());
            var gives = string.Join(" or ", new[] { early.Gives }.Concat(early.Pair.Gives).Distinct().Select(g => plugin.Crops.Name(Crops.Find(g)!)));
            (EarlyWay Way, string Title, string About, string Cost)[] ways =
            [
                (EarlyWay.Replant, "Harvest and replant", $"For {count} more {gives} {(count == 1 ? "cross" : "crosses")}.", buys is { Seeds: 0, Soils: 0 } ? "you have it all" : buys.Gil is { } gil ? $"{gil:N0} gil" : string.Empty),
                (EarlyWay.Keep, one ? "Keep as a partner" : "Keep as partners", $"{(one ? "It stays" : "They stay")} ripe for the next {names.Many(early.Partner)}.", "free"),
                (EarlyWay.Harvest, "Harvest only", $"{(one ? "The bed stays" : "The beds stay")} empty. No cross is lost.", "free"),
            ];
            var chosen = early.WayIn(page.Garden);
            var y = 36f;
            foreach (var (way, title, about, cost) in ways)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
                var (min, max) = (pen.At(0, y), pen.At(width, y + Row));
                ImGui.SetCursorScreenPos(min);
                var clicked = ImGui.InvisibleButton($"##early-{early.Crop.Id}-{early.Partner.Id}-{way}", max - min);
#if TEST_COMMANDS
                Qa.TestHook.Press($"garden.early.{way}", ref clicked, chosen == way);
#endif
                var hovered = ImGui.IsItemHovered();
                if (hovered)
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }

                Widgets.Outline(min, max, 6 * scale);
                var middle = pen.At(10, y + (Row / 2));
                var draw = ImGui.GetWindowDrawList();
                draw.AddCircle(middle, 8 * scale, ImGui.GetColorU32(chosen == way ? Theme.Accent : hovered ? Theme.Text : Theme.Muted), 0, 2 * scale);
                if (chosen == way)
                {
                    draw.AddCircleFilled(middle, 4.5f * scale, ImGui.GetColorU32(Theme.Accent));
                }

                var top = y + ((Row - 41) / 2);
                var end = pen.Right(fonts.Note, width, top, 21, Theme.Muted, cost) - 12;
                pen.Write(fonts.Strong, From, top, 21, Theme.Text, pen.Fit(fonts.Strong, title, end - From));
                pen.Write(fonts.Note, From, top + 21, 20, Theme.Muted, pen.Fit(fonts.Note, about, width - From));
                if (clicked && chosen != way)
                {
                    ChooseCross(home, $"{title}: {page.Where(early.Beds)}.", page, () => early.Choose(way));
                }

                y += Row;
            }

            Widgets.Rule(pen.At(0, y), width * scale);
            ImGui.SetCursorScreenPos(pen.At(0, y + 10));
            var other = chosen == EarlyWay.Other && page.Garden.NextIn(early.Beds[0].Bed).Crop is { } next ? $"They get {plugin.Crops.Name(next)}. Choose another seed" : "Choose another seed";
            var another = Widgets.LinkText($"{other}##early-{early.Crop.Id}-{early.Partner.Id}");
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.early.other", ref another);
#endif
            if (another && CrossesFor(early.Beds, owned: false, now) is { Count: > 0 } results)
            {
                AskForCross(home, early.Beds, results[0]);
            }

            ImGui.SetCursorScreenPos(pen.At(0, 0));
            ImGui.Dummy(new Vector2(width, y + 34) * scale);
        }
    }
}
