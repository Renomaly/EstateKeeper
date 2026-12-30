using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says about growing plans, crops and seeds, and from the Guide.</summary>
internal sealed partial class MainWindow
{
    // What a question about a crop's water says.
    private static readonly string[] DryWords = ["water", "wilt", "dry", "die", "thirst", "purple"];

    private static string PlanKey(CrossUse use) => $"plan:{use.Id:N}";

    private static string CropKey(int crop) => $"crop:{crop}";

    private CaretakerReply PlansAnswer(Asked asked)
    {
        var all = plugin.CrossPlans.All;
        if (all.Count == 0)
        {
            return new("You don't have a growing plan yet. Tell me what you'd like, such as \"I want ten onions\", and I'll fill one in for you.")
            {
                Opens = () => ShowPage(MainTab.GardenPlans),
                Chips = [Ask("I want 10 Thavnairian Onions"), Ask("What should I grow?")],
            };
        }

        if ((all.FirstOrDefault(u => asked.Crops.Contains(u.Target)) ?? (all.Count == 1 ? all[0] : null)) is { } one)
        {
            return PlanAnswer(one, opens: true);
        }

        var clock = new GardenClock(plugin.GardenTime.Now, TimeZoneInfo.Local);
        var plans = PlansNow(clock.Now).Plans;
        var going = plans.Where(p => p.Use is { DoneAt: null, Rests: false }).ToList();
        var soonest = going.Where(p => p.Use is { Keeps: false, Late: not null }).MinBy(p => p.Use.Late);
        return new($"You have {Speech.Name(SpelledCount(plans.Count, "growing plan"), [.. plans.Select(p => PlanKey(p.Use))])}.{(soonest.Use is { } first ? $" {Speech.Name(CrossPage.TitleOf(first, plugin.Crops.Names))} should be done first, {When(first, soonest.Progress, clock)}." : string.Empty)}")
        {
            Opens = () =>
            {
                openPlan = null;
                ShowPage(MainTab.GardenPlans);
            },
            Rows = [.. plans.Take(AnswerLines).Select(p => new CaretakerRow(CrossPage.TitleOf(p.Use, plugin.Crops.Names), FontAwesomeIcon.Seedling)
            {
                Picture = Crops.Find(p.Use.Target) is { } crop ? plugin.Crops.Icon(crop) : null,
                Note = StandsAmong(p.Use, p.Progress, first: false, clock)[0],
                Value = PlanDates(p.Use, p.Progress, clock).Words is { Length: > 0 } dates ? dates : null,
                Tone = p.Use.DoneAt is not null ? Tone.Good : Tone.Plain,
                Keys = [PlanKey(p.Use)],
                Run = () => plugin.Caretaker.Tell(PlanAnswer(p.Use, opens: true)),
            })],
        };

        static string When(CrossUse use, CrossProgress progress, GardenClock clock) =>
            use is { Early: { } early, Late: { } late } ? Likely(early + progress.Behind, late + progress.Behind, clock) : "but there's no date yet";
    }

    // Between two days that are only likely.
    private static string Likely(DateTimeOffset early, DateTimeOffset late, GardenClock clock) =>
        clock.Days(early) == clock.Days(late) ? $"on {clock.Date(early)}" : $"between {clock.ShortDate(early)} and {clock.ShortDate(late)}";

    /// <summary>Says how one plan goes: when it's done, what grows for it, and what to do next.</summary>
    private CaretakerReply PlanAnswer(CrossUse use, bool opens)
    {
        var names = plugin.Crops.Names;
        var clock = new GardenClock(plugin.GardenTime.Now, TimeZoneInfo.Local);
        var progress = PlansNow(clock.Now).Plans.First(p => p.Use == use).Progress;
        var what = Speech.Name(use.Keeps ? CrossPage.Thing(use.Aim, names) : $"{HeaderWords.Spelled(use.Wanted)} {CrossPage.Thing(use.Aim, names)}", PlanKey(use));
        Action open = () =>
        {
            openPlan = use;
            ShowPage(MainTab.GardenPlans);
        };
        if (use.DoneAt is { } done)
        {
            return new($"Your plan for {what} is done, since {clock.Date(done)}.") { Opens = opens ? open : null, Glad = true, Chips = [Ask("What have I harvested so far?")] };
        }

        if (use.Paused)
        {
            return new($"Your plan for {what} is paused. Once you resume it, I'll work out new dates.") { Opens = opens ? open : null };
        }

        var dates = use.Keeps ? use.Weekly > 0 ? $"You get {what} again and again, {Lower(KeepPage.Pace(use.Weekly))}." : $"Your plan keeps growing {what}."
            : use is { Early: { } early, Late: { } late } ? $"Your {what} should be ready {Likely(early + progress.Behind, late + progress.Behind, clock)}."
            : $"I'm still working out when your {what} are ready.";
        var target = Crops.Find(use.Target);
        var grows = progress.Growing.Any(s => s.Grows && s.Pair.One == use.Target);
        var first = use.Keeps || grows || !progress.Crossing || target is null ? string.Empty : " None are growing yet: first come the seeds they're crossed from.";
        var behind = progress.Behind.TotalDays >= 1 ? $" It's about {CrossPage.Days(progress.Behind)} behind." : string.Empty;

        // What's to be done today, and otherwise what comes next.
        var view = PlanViewOf(use, PlansNow(clock.Now), clock.Now);
        var today = view.Tasks.Where(t => !t.Done).ToList();
        return new($"{dates}{first}{behind}")
        {
            Opens = opens ? open : null,
            Glad = today.Count == 0 && behind.Length == 0,
            Rows = [.. today.Concat(today.Count == 0 ? view.Coming : []).Take(3).Select(t => new CaretakerRow(t.Title, TaskIcon(t.Job)) { Note = t.Where, Value = t.When.Brief, Tone = t.When.Tone })],
            Chips = [Ask("What do I need for it?", "what supplies do i need for my plan"), Ask("Why then?", "why does my plan take so long"), .. today.Count > 0 && plugin.Gardener.On ? Array.Empty<CaretakerButton>() : [Ask("What if I fertilise more?")]],
        };
    }

    private static FontAwesomeIcon TaskIcon(TendJob job) => job switch
    {
        TendJob.Water => FontAwesomeIcon.Tint,
        TendJob.Harvest => FontAwesomeIcon.Check,
        _ => FontAwesomeIcon.Seedling,
    };

    private static string Lower(string words) => words.Length == 0 ? words : char.ToLowerInvariant(words[0]) + words[1..];

    private CaretakerReply SuppliesAnswer()
    {
        var now = plugin.GardenTime.Now;
        var all = plugin.CrossPlans.All.Where(u => u is { DoneAt: null, Rests: false }).ToList();
        if (all.Count == 0)
        {
            return new("Nothing, because you have no growing plan under way. With one, I know exactly which seeds and soil you need.")
            {
                Opens = () => ShowPage(MainTab.GardenPlans),
                Chips = [Ask("What should I grow?"), Ask("Which soil should I use?")],
            };
        }

        var gets = PlansNow(now).ToGet.Where(g => g.Missing > 0).OrderByDescending(g => plugin.CrossPlans.Offer(g.Item, 0).Price * g.Missing ?? 0).ToList();
        var shows = all.Count == 1 ? all[0] : null;
        void Open()
        {
            openPlan = shows;
            ShowPage(MainTab.GardenPlans);
        }

        if (gets.Count == 0)
        {
            return new($"You have everything {(all.Count == 1 ? "your plan needs" : "your plans need")}. You can plant as soon as a bed is free.") { Opens = Open, Glad = true, Chips = [Ask("How is my plan going?")] };
        }

        var costs = gets.Sum(g => (plugin.CrossPlans.Offer(g.Item, 0).Price ?? 0) * g.Missing);
        return new($"You still need {(gets.Count <= 2 ? GoalWords.Listed([.. gets.Select(g => Speech.Name($"{g.Missing} {plugin.Crops.Name(g.Item)}"))]) : Speech.Name($"{HeaderWords.Spelled(gets.Count)} kinds of supplies"))}{(costs > 0 ? $", {AboutGil(costs)} in all" : string.Empty)}.")
        {
            Opens = Open,
            Rows = [.. gets.Take(AnswerLines).Select(g => new CaretakerRow(plugin.Crops.Name(g.Item), FontAwesomeIcon.ShoppingBasket)
            {
                Picture = plugin.Crops.Icon(g.Item),
                Note = plugin.CrossPlans.Offer(g.Item, 0) is { Price: { } price } ? $"{InGil(price)} each" : plugin.Crops.GatheredAt(g.Item) is { } place ? $"Gathered in {place}" : "Not on sale now",
                Value = $"{g.Missing}",
            })],
        };
    }

    private CaretakerReply CrossAnswer(Asked asked)
    {
        var table = plugin.Crops.Crosses;
        var names = plugin.Crops.Names;
        if (asked.Crops.Count == 0)
        {
            return GuideReply(asked with { Guide = "crossbreeding" });
        }

        // Two crops: whether they go together. "Onions" alone can be two crops as well, and those aren't meant to cross.
        if (asked.Crops.Select(Crops.Find).OfType<Crop>().GroupBy(k => plugin.Crops.Name(k).Split(' ')[^1]).ToList() is [var here, var there] && CropAsked(asked with { Crops = [.. here.Select(k => k.Id)] }) is { } one && CropAsked(asked with { Crops = [.. there.Select(k => k.Id)] }) is { } other)
        {
            var pair = table.Of(one.Id, other.Id);
            return pair is null
                ? new($"No, {Speech.Name(names.Kind(one))} and {Speech.Name(names.Kind(other))} give no other seed together.") { Opens = () => ShowPairs(one.Id, null), Chips = [Ask($"What goes with {names.Kind(one)}?", $"what can i cross with {names.Kind(one)}")] }
                : new($"Yes. {Speech.Name(names.Kind(one))} and {Speech.Name(names.Kind(other))} side by side can give {Gives(pair, null)}.") { Opens = () => ShowPairs(one.Id, null), Glad = true, Chips = [Ask("How does crossbreeding work?")] };
        }

        var crop = CropAsked(asked)!;
        if (crop.PotOnly)
        {
            return new($"Nothing, I'm afraid. {Speech.Name(names.Kind(crop))} are flowers, and only two different crops in a garden patch cross with each other.") { Opens = () => ShowPairs(null, null) };
        }

        // Where it grows with an empty bed beside it, that's what matters.
        var now = plugin.GardenTime.Now;
        var all = GardensNow();
        foreach (var garden in all.Homes.Where(h => (asked.Homes.Count == 0 || asked.Homes.Contains(h.Home.Id)) && h.Page.Spots.Any(s => s.Bed.Crop == crop.Id)))
        {
            var beds = OpenBeds(all, garden);
            var ideas = beds.Count == 0 ? [] : CrossesFor(beds, owned: false, now).Where(r => r.Best.Spots.Any(s => s.Partner == crop.Id)).ToList();
            if (ideas.Count > 0)
            {
                return CrossesHere(crop, garden, beds, ideas, now);
            }
        }

        var pairs = Answers(table.With(crop.Id), null).ToList();
        if (pairs.Count == 0)
        {
            return new($"{Speech.Name(names.Kind(crop))} {(names.Several(crop) ? "don't" : "doesn't")} cross with anything I know of.") { Opens = () => ShowPairs(crop.Id, null) };
        }

        var best = pairs[0];
        var partner = Crops.Find(best.Pair.One == crop.Id ? best.Pair.Other : best.Pair.One)!;
        return new($"{Speech.Name(names.Kind(crop))} {(names.Several(crop) ? "cross" : "crosses")} with {(pairs.Count == 1 ? "one other crop" : $"{HeaderWords.Spelled(pairs.Count)} other crops")}. {(pairs.Count == 1 ? $"That's {Speech.Name(names.Kind(partner))}, for {Gives(best.Pair, null)}" : $"The most valuable cross is with {Speech.Name(names.Kind(partner))}: it gives {Gives(best.Pair, null)}")}.")
        {
            Opens = () => ShowPairs(crop.Id, null),
            Rows = [.. pairs.Take(AnswerLines).Select(p => PairRow(p, crop))],
            Chips = [Ask("How does crossbreeding work?")],
        };
    }

    private void ShowPairs(int? one, int? gives)
    {
        OpenPairs(one, gives);
        ShowPage(MainTab.Research);
    }

    private string Gives(CrossPair pair, int? first) => GoalWords.Listed([.. pair.Gives.OrderByDescending(g => g == first).Select(g => Speech.Name(plugin.Crops.Names.Seeds(Crops.Find(g)!)))]).Replace(" and ", " or ", StringComparison.Ordinal);

    private CaretakerRow PairRow(PairAnswer answer, Crop with)
    {
        var partner = Crops.Find(answer.Pair.One == with.Id ? answer.Pair.Other : answer.Pair.One)!;
        var gives = answer.Gives.Select(g => (Crop: Crops.Find(g.Crop)!, g.Chance)).OrderByDescending(g => (SeedPrice(g.Crop) ?? 0) * g.Chance).First();
        return new($"With {plugin.Crops.Names.Kind(partner)}", FontAwesomeIcon.Random)
        {
            Picture = plugin.Crops.Icon(partner),
            Note = $"Gives {plugin.Crops.Names.Seeds(gives.Crop)}, {Percent(gives.Chance)} of the time",
            Value = SeedPrice(gives.Crop) is { } gil ? InGil(gil) : null,
            Run = () => plugin.Caretaker.Ask($"how do i get {plugin.Crops.Names.Seeds(gives.Crop)}"),
        };
    }

    // An empty bed beside the crop: what to plant there, and what for.
    private CaretakerReply CrossesHere(Crop crop, HomeGarden garden, List<BedSpot> beds, List<CrossResult> ideas, DateTimeOffset now)
    {
        var names = plugin.Crops.Names;
        var best = ideas[0];
        var spots = best.Best.Spots;
        var here = beds.Where(b => spots.Any(s => s.Bed == b.Bed)).ToList();
        var chance = spots.Average(s => CrossOutlook.Even(s.Pair, Soils.Best.Item, best.Gives.Id));
        return new($"Plant {Speech.Name(names.Kind(best.Best.Crop), BedKeys(garden.Home, here))} beside your {names.Kind(crop)} at {Speech.Name(HomeName(garden.Home))}. In {plugin.Crops.Name(Soils.Best.Item)}, each bed has {APercent(chance)} chance of {Speech.Name(names.Seeds(best.Gives))}.")
        {
            Opens = () => ShowBeds([garden.Home]),
            Rows = [.. ideas.Take(3).Select(r => new CaretakerRow(names.Seeds(r.Gives), FontAwesomeIcon.Random)
            {
                Picture = plugin.Crops.Icon(r.Gives),
                Note = $"Plant {names.Kind(r.Best.Crop)}{(PriceWords(r.Best.Crop.Seed, now) is { Length: > 0 } price ? $", {price}" : string.Empty)}",
                Value = r.Needed ? "For your plan" : WorthOf(r.Gives).Worth is { } gil ? InGil(gil) : null,
                Run = () => Choose(r),
                Keys = BedKeys(garden.Home, beds.Where(b => r.Best.Spots.Any(s => s.Bed == b.Bed))),
            })],
            Main = new("Choose this cross", FontAwesomeIcon.Random, () => Choose(best), "cross") { Ends = true },
            Chips = [Ask($"All crosses with {names.Kind(crop)}", $"what can i cross with {names.Kind(crop)}, all")],
        };

        void Choose(CrossResult result)
        {
            OpenGarden(garden.Home);
            AskForCross(garden.Home, beds, result);
        }
    }

    // "A 45%", but "an 89%".
    private static string APercent(double chance) => Percent(chance) is var says && (says[0] == '8' || says is "11%" or "18%") ? $"an {says}" : $"a {says}";

    private CaretakerReply HowToGetAnswer(Asked asked)
    {
        var crop = CropAsked(asked) ?? Crops.Find(OnionCrop)!;
        var names = plugin.Crops.Names;
        plugin.CrossPlans.WantPrices();
        var offer = plugin.CrossPlans.Offer(crop.Seed, 0);
        var pairs = Answers(plugin.Crops.Crosses.For(crop.Id), crop.Id).ToList();
        var merchant = plugin.Sources.GilPrice(crop.Seed);
        List<string> ways = [];
        if (merchant is { } gil)
        {
            ways.Add($"a merchant sells them for {InGil(gil)}");
        }

        if (plugin.Crops.GatheredAt(crop.Seed) is { } place)
        {
            ways.Add($"botanists gather them in {(place.StartsWith("The ", StringComparison.Ordinal) ? Lower(place) : place)}");
        }

        if (merchant is null && offer.Price is { } price)
        {
            ways.Add($"the market board has them for {AboutGil(price)}");
        }

        if (offer.Price is null && merchant is null && offer.Trade is { } trade)
        {
            ways.Add($"you can trade {Speech.Plain(trade)} for them");
        }

        var seeds = Speech.Name(names.Seeds(crop));
        var owned = plugin.CrossPlans.Owned(crop.Seed);
        var has = owned > 0 ? $" You already have {owned}." : string.Empty;
        string words;
        if (pairs.Count == 0)
        {
            words = ways.Count == 0 ? $"I don't know where {seeds} come from." : $"{seeds} are easy to get: {GoalWords.Listed(ways)}.";
        }
        else
        {
            var (one, other) = (Crops.Find(pairs[0].Pair.One)!, Crops.Find(pairs[0].Pair.Other)!);
            words = $"Grow {Speech.Name(names.Kind(one))} and {Speech.Name(names.Kind(other))} side by side. In {plugin.Crops.Name(Soils.Best.Item)}, each bed has {APercent(pairs[0].ChanceOf(crop.Id))} chance of {seeds}.{(ways.Count > 0 ? $" Or {ways[^1]}." : string.Empty)}";
        }

        return new(words + has)
        {
            Opens = () => ShowPairs(null, pairs.Count == 0 ? null : crop.Id),
            Rows = pairs.Count < 2 ? [] : [.. pairs.Take(3).Select(p => new CaretakerRow($"{plugin.Crops.Name(Crops.Find(p.Pair.One)!)} + {plugin.Crops.Name(Crops.Find(p.Pair.Other)!)}", FontAwesomeIcon.Random)
            {
                Picture = plugin.Crops.Icon(Crops.Find(p.Pair.One)!),
                Note = PairPrice(p.Pair) is { } both ? $"Two seeds for {InGil(both)}" : "Not all of it is for sale",
                Value = Percent(p.ChanceOf(crop.Id)),
            })],
            Main = crop.PotOnly || pairs.Count == 0 ? null : NewPlan(crop),
            Chips = [Ask($"About {names.Kind(crop)}", $"tell me about {names.Kind(crop)}")],
        };
    }

    private CaretakerReply CropAnswer(Asked asked)
    {
        var crop = CropAsked(asked) ?? Crops.Find(OnionCrop)!;
        var names = plugin.Crops.Names;
        plugin.CrossPlans.CropPrices.Want([crop.Item]);
        var sells = plugin.CrossPlans.CropPrices.Of(crop.Item);
        var water = crop.WiltHours is { } hours ? $"{(names.Several(crop) ? "need" : "needs")} water every {hours} hours" : $"{(names.Several(crop) ? "need" : "needs")} no water";
        var worth = sells.ToBuy is { } gil ? $"One sells for {AboutGil(gil)}{(sells is { Known: true, SoldADay: not >= 1 } ? ", but hardly anybody buys them" : string.Empty)}." : sells.Known ? "Nobody sells one at the moment." : string.Empty;
        var grows = $"{(names.Several(crop) ? "take" : "takes")} {CrossPage.Days(crop.Grows)} to grow and {water}";
        var words = asked.Worth && worth.Length > 0 ? $"{worth} {Speech.Name(names.Kind(crop))} {grows}." : $"{Speech.Name(names.Kind(crop))} {grows}.{(worth.Length > 0 ? $" {worth}" : string.Empty)}";
        if (Array.Exists(DryWords, w => asked.Text.Contains(w, StringComparison.OrdinalIgnoreCase)))
        {
            words = crop.WiltHours is null ? $"{Speech.Name(names.Kind(crop))} {water}: {(names.Several(crop) ? "they're" : "it's")} ready before that." : $"{Speech.Name(names.Kind(crop))} {water}. Then {(names.Several(crop) ? "they start to wilt, and about a day later they die" : "it starts to wilt, and about a day later it dies")}.";
        }

        List<CaretakerRow> rows = [new("A bed gives", FontAwesomeIcon.Seedling) { Value = crop.Yields[0] == crop.Yields[^1] ? $"{crop.Yields[0]}" : $"{crop.Yields[0]} to {crop.Yields[^1]}" }];
        if (SeedPrice(crop) is { } seed)
        {
            rows.Add(new("A seed costs", FontAwesomeIcon.Coins) { Value = InGil(seed) });
        }

        rows.Add(new("Its seeds come from", FontAwesomeIcon.MapMarkerAlt) { Value = PlaceOf(crop) });
        return new(words.Replace("One sells", asked.Worth ? $"One {names.Single(crop)} sells" : "One sells", StringComparison.Ordinal))
        {
            Opens = () =>
            {
                (researchPart, cropFind, cropShelf, cropOpen, researchOpen) = (0, string.Empty, default, crop.Id, true);
                ShowPage(MainTab.Research);
            },
            Rows = rows,
            Main = crop.PotOnly ? null : NewPlan(crop),
            Chips = [Ask("How do I get the seeds?", $"how do i get {names.Seeds(crop)}"), Ask("What can I cross them with?", $"what can i cross with {names.Kind(crop)}")],
        };
    }

    /// <summary>Gets what a bed of a crop brings in a day at today's prices, less what its seed and soil cost, or null when nobody knows.</summary>
    private double? BringsADay(Crop crop)
    {
        var sells = plugin.CrossPlans.CropPrices.Of(crop.Item);

        // Someone can ask any price. What people paid lately says more, when that's less.
        return crop.PotOnly || sells is not { ToBuy: { } gil, SoldADay: >= 1 } || SeedPrice(crop) is not { } seed ? null
            : ((Math.Min(gil, sells.SoldFor ?? gil) * crop.YieldIn(Soils.ForCrops[^1])) - seed - (plugin.CrossPlans.Offer(Soils.ForCrops[^1], 0).Price ?? 0)) / Math.Max(1, crop.Grows.TotalDays);
    }

    private CaretakerReply WorthGrowingAnswer()
    {
        plugin.CrossPlans.WantCatalogue();
        var names = plugin.Crops.Names;
        var best = Crops.All.Select(c => (Crop: c, Brings: BringsADay(c))).Where(c => c.Brings > 0).OrderByDescending(c => c.Brings).Take(3).ToList();
        if (best.Count == 0)
        {
            return new($"I'm still looking up today's prices, so ask me again in a moment. To learn, {Speech.Name(names.Kind(Crops.Find(11)!))} are a good start: they're ready in five days.")
            {
                Crop = 11,
                Opens = () => ShowPage(MainTab.Research),
                Chips = [Ask("What should I grow?"), Ask("How do I start gardening?")],
            };
        }

        return new($"{Speech.Name(names.Kind(best[0].Crop))} {(names.Several(best[0].Crop) ? "bring" : "brings")} the most at the moment, {AboutGil((long)best[0].Brings!.Value)} a day from each bed. That's with today's prices, and after the seeds and soil.")
        {
            Crop = best[0].Crop.Id,
            Opens = () =>
            {
                (researchPart, researchOpen) = (0, false);
                ShowPage(MainTab.Research);
            },
            Rows = [.. best.Select(b => new CaretakerRow(names.Kind(b.Crop), FontAwesomeIcon.Coins)
            {
                Picture = plugin.Crops.Icon(b.Crop),
                Note = $"{CrossPage.Days(b.Crop.Grows)}, {(b.Crop.WiltHours is { } hours ? $"water every {hours} hours" : "no water")}",
                Value = $"{Whole((long)b.Brings!.Value)} a day",
                Run = () => plugin.Caretaker.Ask($"tell me about {names.Kind(b.Crop)}"),
            })],
            Main = NewPlan(best[0].Crop),
        };
    }

    private CaretakerReply GuideReply(Asked asked)
    {
        if (Faq.Of(asked.Text, GardeningFaq) is { } line)
        {
            return FaqReply(line);
        }

        var topic = TopicsNow.FirstOrDefault(t => t.Name == asked.Guide) ?? TopicsNow[0];
        var answer = GuideAnswer.Of(topic, asked.Text);
        return new(answer.Words)
        {
            Opens = () => ShowTopic(topic),
            Chips = topic.Name switch
            {
                FirstTopic => [Ask("Which patch should I buy?", "which garden patch should i buy"), Ask("What should I grow?")],
                "watering" => [Ask("What needs water?")],
                "crossbreeding" => [Ask("I want 10 Thavnairian Onions"), Ask("What's the best soil?")],
                "fertiliser" => [Ask("How is my plan going?")],
                _ => [Ask("What should I grow?")],
            },
        };
    }

    private void ShowTopic(GuideTopic topic)
    {
        guideTopic = topic.Name;
        (guidePart, guideOpen) = (GuidePart.Topics, true);
        ShowPage(MainTab.Guide);
    }

    private CaretakerReply GrowAnswer(Asked asked)
    {
        var names = plugin.Crops.Names;
        if (CropAsked(asked) is not { } crop)
        {
            return WorthGrowingAnswer();
        }

        if (crop.PotOnly)
        {
            return new($"{Speech.Name(names.Kind(crop))} grow in a flowerpot, and they're ready in {CrossPage.Days(crop.Grows)}. That needs no plan: just plant a seed.") { Opens = () => ShowPairs(null, null), Chips = [Ask("How do flowerpots work?")] };
        }

        // The first one named is meant: nobody has a plan or a bed of it yet when they ask for it.
        var seeds = asked.Seeds && plugin.Crops.Crosses.For(crop.Id).Count > 0;
        var wanted = asked.Keeps ? (int?)null : asked.Count;
        var aim = new CrossAim(crop.Id, Math.Clamp(wanted ?? plugin.Configuration.CrossWanted, 1, CrossAim.MostOf(crop, !seeds)), !seeds) { Keeps = asked.Keeps };
        var most = wanted > aim.Wanted ? $" More than {HeaderWords.Spelled(aim.Wanted)} don't go into one plan." : string.Empty;
        return new(asked.Keeps ? $"I've filled in a plan that keeps growing {Speech.Name(CrossPage.Thing(aim, names))}. Have a look at it, and press Start when you like it.{most}"
            : $"I've filled in a plan for {Speech.Name($"{HeaderWords.Spelled(aim.Wanted)} {CrossPage.Thing(aim, names)}")}. Have a look at it, and press Start when you like it.{most}")
        {
            Opens = () => PlanFor(crop, wanted, seeds, asked.Keeps),
            Glad = true,
            Chips = asked.Keeps ? [Ask("How does fertiliser work?")] : [Ask("Keep growing them instead", $"keep growing {names.Kind(crop)}"), Ask("How does fertiliser work?")],
        };
    }
}
