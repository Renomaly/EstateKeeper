using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says about the player's own gardens.</summary>
internal sealed partial class MainWindow
{
    // An answer has no more lines than this, and the page shows the rest.
    private const int AnswerLines = 4;

    /// <summary>One crop at one home: the beds that were clicked, or the ones that nobody has clicked yet.</summary>
    private sealed record CropGroup(HomeGarden Garden, Crop Crop, IReadOnlyList<BedSpot> Beds)
    {
        public Estate Home => Garden.Home;

        public GardenPage Page => Garden.Page;

        public IReadOnlyList<BedSpot> Ripe => [.. Beds.Where(b => b.Reading.State == BedState.Ready)];

        /// <summary>Gets those that nobody has clicked yet. The game doesn't tell how they're doing.</summary>
        public IReadOnlyList<BedSpot> Unclicked => [.. Beds.Where(b => b.Reading.State == BedState.Unknown)];

        /// <summary>Gets when the first of them that isn't ready yet will be.</summary>
        public (DateTimeOffset At, bool ByThen)? Next => Beds.Where(b => b.Reading is { State: not (BedState.Ready or BedState.Stays), ReadyAt: not null }).MinBy(b => b.Reading.ReadyAt) is { } first
            ? (Page.Clock.Ripe(first.Reading.ReadyAt!.Value), Page.AtLatest(first.Reading)) : null;

        /// <summary>Gets when all of them will be.</summary>
        public DateTimeOffset? Last => Beds.Max(b => b.Reading.ReadyAt) is { } last ? Page.Clock.Ripe(last) : null;

        /// <summary>Gets when the first of them needs water.</summary>
        public DateTimeOffset? Water => Beds.Where(b => b.Reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting).Min(b => b.Reading.State == BedState.Wilting ? b.Reading.DiesAt : b.Reading.WaterBy);
    }

    /// <summary>Gets what Today calls a bed, for the lantern's light.</summary>
    private static string BedKey(Estate home, BedSpot spot) => $"bed:{home.Id:N}:{(spot.Pot ? "pot" : "patch")}{spot.Planter.Number}.{spot.Bed.Number}";

    private static string[] BedKeys(Estate home, IEnumerable<BedSpot> beds) => [.. beds.Select(b => BedKey(home, b))];

    private static string HomeName(Estate home) => Speech.Plain(HomeText.Name(home));

    /// <summary>Gets a number of crops in words: "one Krakka Root" or "four Krakka Roots".</summary>
    private string Some(Crop crop, int count) => $"{HeaderWords.Spelled(count)} {(count == 1 ? plugin.Crops.Names.Single(crop) : plugin.Crops.Names.Many(crop))}";

    private string Bold(CropGroup group, string words, IEnumerable<BedSpot>? beds = null) => Speech.Name(words, BedKeys(group.Home, beds ?? group.Beds));

    private CaretakerReply GardenAnswer(Func<CaretakerReply> answer) => GardensNow().Homes.Count > 0 ? answer() : new("I haven't seen a garden of yours yet. Go near your patch or flowerpot once, and I'll remember what grows there.")
    {
        Opens = () => ShowPage(MainTab.Gardens),
        Chips = [Ask("How do I start gardening?")],
    };

    /// <summary>
    /// Adds to an answer that there are beds nobody has looked at yet, so what's in them can't be told. When nothing else
    /// grows, that's the whole answer: "Nothing is growing" would be wrong (DalamudQA, 2026-12-29).
    /// </summary>
    /// <param name="asked">The question.</param>
    /// <param name="answer">The answer about what's known.</param>
    /// <param name="free">Whether it's about the empty beds, so there's something to answer although nothing grows.</param>
    private CaretakerReply WithUnseen(Asked asked, Func<CaretakerReply> answer, bool free = false)
    {
        var gardens = Unseen(asked);
        if (gardens.Count == 0)
        {
            return answer();
        }

        var count = gardens.Sum(h => h.Beds.Count);
        var beds = Speech.Name(SpelledCount(count, "bed"), [.. gardens.SelectMany(h => BedKeys(h.Home, h.Beds))]);
        if (free ? GardensOf(asked).Sum(h => h.Page.Spots.Count) == count : asked.Crops.Count == 0 && Growing(asked).Count == 0)
        {
            var where = gardens.Count == 1 ? $" at {Speech.Name(HomeName(gardens[0].Home), HomeKey(gardens[0].Home.Id))}" : $" in {HeaderWords.Spelled(gardens.Count)} gardens";
            return new($"I can't tell yet. Nobody has looked at {beds}{where}. Click {(count == 1 ? "it" : "each of them")} in the game once, and I'll know what grows there.")
            {
                Opens = () => ShowBeds(gardens.Select(h => h.Home)),
                Chips = [.. free ? Array.Empty<CaretakerButton>() : [Ask("Which beds are empty?")], Ask("What should I grow?")],
            };
        }

        var reply = answer();
        return reply with { Says = reply.Says.Before(Speech.Of($"I can't tell about {beds} yet, as nobody has looked at {(count == 1 ? "it" : "them")}.")) };
    }

    private IEnumerable<HomeGarden> GardensOf(Asked asked) => GardensNow().Homes.Where(h => asked.Homes.Count == 0 || asked.Homes.Contains(h.Home.Id));

    // The beds that may hold anything, home by home.
    private List<(Estate Home, List<BedSpot> Beds)> Unseen(Asked asked) =>
        [.. GardensOf(asked).Select(h => (h.Home, Beds: h.Page.Spots.Where(s => s.Reading.State == BedState.Unknown && s.Bed.Growing is null).ToList())).Where(h => h.Beds.Count > 0)];

    /// <summary>Shows Today, with the gardens open that are spoken of.</summary>
    private void ShowBeds(IEnumerable<Estate> homes)
    {
        gardenDay = 0;
        foreach (var home in homes)
        {
            gardenFolds[home.Id] = true;
        }

        ShowPage(MainTab.Gardens);
    }

    // What grows, crop by crop and home by home. What's ready comes first, and then what will be next. The beds that nobody has
    // clicked are a group of their own at the end: "two beans in 3 days" says nothing about the two next to them.
    private List<CropGroup> Growing(Asked asked, Func<Crop, bool>? only = null) =>
    [
        .. GardensOf(asked).SelectMany(h => h.Page.Spots.Where(s => s.Bed.Growing is { } crop && (only is null || only(crop)) && s.Reading.State is not (BedState.Empty or BedState.Dead))
                .GroupBy(s => (Crop: s.Bed.Growing!, Clicked: s.Reading.State != BedState.Unknown)).Select(g => new CropGroup(h, g.Key.Crop, [.. g])))
            .OrderByDescending(g => g.Ripe.Count > 0).ThenBy(g => g.Unclicked.Count > 0).ThenBy(g => g.Next?.At ?? DateTimeOffset.MaxValue),
    ];

    // "Onions" can be more than one crop. The one that grows is meant, then the one in a plan.
    private Crop? CropAsked(Asked asked)
    {
        List<Crop> named = [.. asked.Crops.Select(Crops.Find).OfType<Crop>()];
        return named.Find(c => Growing(asked, g => g == c).Count > 0) ?? named.Find(c => plugin.CrossPlans.All.Any(u => u.DoneAt is null && u.Target == c.Id)) ?? named.FirstOrDefault();
    }

    // What grows in a garden shows by itself, but how it's doing only once it's clicked.
    private static string ClickedFirst(List<CropGroup> groups)
    {
        var count = groups.Sum(g => g.Unclicked.Count);
        return $"I can't tell yet. Click {UnclickedWords(groups)} in the game once, and I'll know how {(count == 1 ? "it's" : "they're")} doing.";
    }

    // The same after an answer about the others, or nothing when all of them were clicked.
    private static string ButUnclicked(List<CropGroup> groups) => groups.Sum(g => g.Unclicked.Count) is var count and > 0
        ? $" I can't tell about {UnclickedWords(groups)} yet, as nobody has clicked {(count == 1 ? "it" : "them")}." : string.Empty;

    private static string UnclickedWords(List<CropGroup> groups) => Speech.Name(SpelledCount(groups.Sum(g => g.Unclicked.Count), "crop"), [.. groups.SelectMany(g => BedKeys(g.Home, g.Unclicked))]);

    // A row has little room, so a flower is only named there: "Red Tulips", and not "One bouquet of Red Tulips".
    private string NameOfSome(CropGroup group) => group is { Beds.Count: 1, Crop.PotOnly: true } ? plugin.Crops.Name(group.Crop) : HeaderWords.Capital(Some(group.Crop, group.Beds.Count));

    private CaretakerRow RowOf(CropGroup group)
    {
        var ripe = group.Ripe;
        var first = group.Beds.Where(b => group.Page.HarvestIn(b) is not null).MinBy(b => b.Reading.ReadyAt);
        return new(NameOfSome(group), FontAwesomeIcon.Seedling)
        {
            Picture = plugin.Crops.Icon(group.Crop),
            Note = $"{HomeName(group.Home)}, {group.Page.Where(group.Beds)}",
            Value = ripe.Count > 0 ? ripe.Count == group.Beds.Count ? "Ready" : $"{ripe.Count} ready" : first is not null ? group.Page.HarvestIn(first) : group.Unclicked.Count > 0 ? "Not looked at" : null,
            Tone = ripe.Count > 0 ? Tone.Good : Tone.Plain,
            Keys = BedKeys(group.Home, group.Beds),
            Run = () => OpenGarden(group.Home, group.Beds),
        };
    }

    /// <summary>Gets the button that sees to what's due at some homes: the round where EstateKeeper gardens itself, or the way there.</summary>
    private CaretakerButton? SeeTo(IReadOnlyList<Estate> homes)
    {
        var all = GardensNow();
        if (plugin.Gardener.On && !plugin.Gardener.Working && all.Stops.Count > 0 && homes.Any(h => all.Stops.Any(s => s.Home.Id == h.Id)))
        {
            return new(RoundWords(all, brief: false), FontAwesomeIcon.Play, () => StartRound(), "round") { Ends = true };
        }

        return homes.Select(TravelTo).FirstOrDefault(b => b is not null);
    }

    private CaretakerReply ReadyAnswer(Asked asked)
    {
        var crop = CropAsked(asked);
        var groups = Growing(asked, crop is null ? null : c => c == crop);
        if (crop is not null && groups.Count == 0)
        {
            return NotGrowing(crop, asked);
        }

        // "What's ready next?" and "What will be ready tomorrow?" aren't about what can be harvested already.
        var ripe = groups.Where(g => g.Ripe.Count > 0).ToList();
        var later = asked.Text.Contains("next", StringComparison.OrdinalIgnoreCase) ? int.MaxValue : asked.Text.Contains("tomorrow", StringComparison.OrdinalIgnoreCase) ? 1 : asked.Text.Contains("week", StringComparison.OrdinalIgnoreCase) ? 7 : 0;
        return later > 0 || ripe.Count == 0 ? ReadyLater(asked, crop, groups, ripe, later) : ReadyNow(ripe, crop is null, ButUnclicked(groups));
    }

    private CaretakerReply ReadyNow(List<CropGroup> ripe, bool any, string but)
    {
        // Home by home, and the one with the most first.
        var homes = ripe.GroupBy(g => g.Home).OrderByDescending(h => h.Sum(g => g.Ripe.Count)).ToList();
        var count = ripe.Sum(g => g.Ripe.Count);
        string Which(IEnumerable<CropGroup> there) => GoalWords.Listed([.. there.Select(g => Bold(g, Some(g.Crop, g.Ripe.Count), g.Ripe))]);
        string At(Estate home) => $"at {Speech.Name(HomeName(home))}";
        var words = homes.Count == 2 && ripe.Count == 3
            ? $"{HeaderWords.Capital(At(homes[0].Key))}, {Which(homes[0])} are ready to harvest. {HeaderWords.Capital(At(homes[1].Key))}, it's {Which(homes[1])}."
            : homes.Count <= 2 && ripe.Count <= 3
            ? $"{GoalWords.Listed([.. homes.Select(h => $"{Which(h)} {At(h.Key)}")])} {(count == 1 ? "is" : "are")} ready to harvest."
            : $"{Speech.Name(SpelledCount(count, "crop"), [.. ripe.SelectMany(g => BedKeys(g.Home, g.Ripe))])} are ready to harvest{(homes.Count == 1 ? $" {At(homes[0].Key)}" : $", in {HeaderWords.Spelled(homes.Count)} gardens")}.";
        return new(FirstCapital(words) + but)
        {
            Glad = true,
            Opens = () => ShowBeds(homes.Select(h => h.Key)),
            Rows = ripe.Count == 1 ? [] : [.. ripe.Take(AnswerLines).Select(g => RowOf(g with { Beds = g.Ripe }))],
            Main = SeeTo([.. homes.Select(h => h.Key)]),
            Chips = any ? [Ask("What needs water?"), Ask("What's ready next?")] : [],
        };
    }

    // What's still growing, and when it's ready. When that's asked for by its day, only what's ready by then counts.
    private CaretakerReply ReadyLater(Asked asked, Crop? crop, List<CropGroup> groups, List<CropGroup> ripe, int within)
    {
        var names = plugin.Crops.Names;
        var all = groups.Where(g => g.Next is not null).OrderBy(g => g.Next!.Value.At).ToList();
        var already = ripe.Sum(g => g.Ripe.Count) is var now and > 0 ? $" {HeaderWords.Capital(SpelledCount(now, "crop"))} {(now == 1 ? "is" : "are")} ready already." : string.Empty;
        if (all.Count == 0)
        {
            var where = asked.Homes.Count == 1 && plugin.Store.Estates.Find(asked.Homes[0]) is { } home ? $" at {Speech.Name(HomeName(home), HomeKey(home.Id))}" : string.Empty;
            return new((groups.Exists(g => g.Unclicked.Count > 0) ? ClickedFirst(groups) : groups.Count > ripe.Count ? "I don't know when those were planted, so I can't say. I'll see it once they're ripe." : $"Nothing {(ripe.Count > 0 ? "else " : string.Empty)}{(Unseen(asked).Count > 0 ? "that I know of " : string.Empty)}is growing{where} at the moment.") + already)
            {
                Opens = () => ShowPage(MainTab.Gardens),
                Chips = ripe.Count > 0 ? [Ask("What's ready to harvest?")] : [Ask("What should I grow?"), Ask("Which beds are empty?")],
            };
        }

        var soon = within is 0 or int.MaxValue ? all : [.. all.Where(g => g.Page.Clock.Days(g.Next!.Value.At) <= within)];
        var next = soon.Count > 0 ? soon[0] : all[0];
        var (at, byThen) = next.Next!.Value;
        var clock = next.Page.Clock;
        var time = byThen ? clock.SpokenBy(at) : clock.Spoken(at);
        var first = next.Beds.Where(b => b.Reading is { State: not (BedState.Ready or BedState.Stays), ReadyAt: { } ready } && next.Page.Clock.Ripe(ready) <= at).ToList();
        var last = next.Last is { } end && clock.Days(end) > clock.Days(at) && first.Count < next.Beds.Count - next.Ripe.Count ? clock.Spoken(end) : null;
        var their = $"at {Speech.Name(HomeName(next.Home))}";
        var words = within is 1 or 7 && soon.Count == 0 ? $"Nothing gets ready {(within == 1 ? "tomorrow" : "this week")}. Next {Are(first.Count)} {Bold(next, Some(next.Crop, first.Count), first)} {their}, {time}."
            : within is 1 or 7 && soon.Count > 1 ? $"{Speech.Name(SpelledCount(soon.Sum(g => g.Beds.Count - g.Ripe.Count), "crop"), [.. soon.SelectMany(g => BedKeys(g.Home, g.Beds.Except(g.Ripe)))])} will be ready {(within == 1 ? "by the end of tomorrow" : "within a week")}. The first {Are(first.Count)} {Bold(next, Some(next.Crop, first.Count), first)} {their}, {time}."
            : crop is null ? $"{(ripe.Count == 0 && within == 0 ? "Nothing yet. " : string.Empty)}Next {Are(first.Count)} {Bold(next, Some(next.Crop, first.Count), first)} {their}, {time}."
            : last is not null ? $"The first of your {Bold(next, names.Kind(next.Crop))} {their} {(names.Several(next.Crop) ? "are" : "is")} ready {time}, and the last {(next.Beds.Count == 2 ? "one" : "of them")} {last}."
            : $"Your {Bold(next, next.Beds.Count == 1 ? names.Single(next.Crop) : names.Many(next.Crop))} {their} {(next.Beds.Count == 1 ? "is" : "are")} ready {time}.";
        return new(FirstCapital(words) + (within > 0 ? already : string.Empty) + ButUnclicked(groups))
        {
            Opens = () => ShowBeds(soon.Count > 0 ? soon.Select(g => g.Home) : [next.Home]),
            Rows = soon.Count < 2 ? [] : [.. soon.Take(AnswerLines).Select(g => RowOf(g with { Beds = [.. g.Beds.Except(g.Ripe)] }))],
            Chips = [RemindOf(next), within > 0 && ripe.Count > 0 ? Ask("What's ready to harvest?") : Ask("When do they need water?", $"when do my {names.Kind(next.Crop)} need water")],
        };

        static string Are(int count) => count == 1 ? "is" : "are";
    }

    // The words of a sentence start with a capital, also when a name between stars is the first of them.
    private static string FirstCapital(string words) => words.StartsWith('*') && words.Length > 1 ? $"*{HeaderWords.Capital(words[1..])}" : HeaderWords.Capital(words);

    private static string SpelledCount(int count, string what) => $"{HeaderWords.Spelled(count)} {what}{(count == 1 ? string.Empty : "s")}";

    private CaretakerButton RemindOf(CropGroup group) => Ask("Remind me", $"remind me when my {plugin.Crops.Names.Kind(group.Crop)} are ready", FontAwesomeIcon.Bell);

    // A crop that's asked for and doesn't grow: it can still be on its way in a plan.
    private CaretakerReply NotGrowing(Crop crop, Asked asked)
    {
        var names = plugin.Crops.Names;
        if (plugin.CrossPlans.All.FirstOrDefault(u => u is { DoneAt: null, Keeps: false } && u.Target == crop.Id) is { } use)
        {
            return PlanAnswer(use, opens: true);
        }

        var days = CrossPage.Days(crop.Grows);
        return new($"You don't have any {Speech.Name(names.Kind(crop))} growing{(asked.Homes.Count > 0 ? " there" : string.Empty)}. {(names.Several(crop) ? "They take" : "It takes")} {days} from planting to harvest.")
        {
            Opens = () => ShowPage(MainTab.Gardens),
            Main = crop.PotOnly ? null : NewPlan(crop),
            Chips = [Ask("How do I get the seeds?", $"how do i get {names.Seeds(crop)}")],
        };
    }

    private CaretakerButton NewPlan(Crop crop) => new("Create growing plan", FontAwesomeIcon.Seedling, () => PlanFor(crop, null, seeds: false, keeps: false), "plan") { Ends = true };

    /// <summary>Opens Create growing plan with a crop filled in. Nothing starts before the player presses Start there.</summary>
    private void PlanFor(Crop crop, int? wanted, bool seeds, bool keeps)
    {
        var settings = plugin.Configuration;
        (settings.CrossTarget, settings.CrossSeedsOnly, settings.CrossKeeps) = (crop.Id, seeds, keeps);
        if (wanted is { } count)
        {
            settings.CrossWanted = Math.Clamp(count, 1, CrossAim.MostOf(crop, !seeds));
        }

        (growWay, growLimit) = (null, null);
        plugin.SaveConfigurationSoon();
        ShowPage(MainTab.GrowNew);
    }

    private CaretakerReply WaterAnswer(Asked asked)
    {
        var crop = CropAsked(asked);
        var groups = Growing(asked, crop is null ? null : c => c == crop);
        if (crop is not null && groups.Count == 0)
        {
            return CropAnswer(asked);
        }

        if (asked.Text.Contains("last", StringComparison.OrdinalIgnoreCase))
        {
            return LastWateredAnswer(groups);
        }

        var due = groups.Select(g => (Group: g, Beds: g.Beds.Where(b => b.Reading.ToWater).ToList())).Where(g => g.Beds.Count > 0).ToList();
        if (due.Count > 0)
        {
            var homes = due.GroupBy(d => d.Group.Home).ToList();
            var (count, dying) = (due.Sum(d => d.Beds.Count), due.SelectMany(d => d.Beds).Where(b => b.Reading.State == BedState.Wilting).ToList());
            var by = homes[0].First().Group.Page is var page && due.SelectMany(d => d.Beds).Select(b => b.Reading.State == BedState.Wilting ? b.Reading.DiesAt : b.Reading.WaterBy).Where(t => t > page.Clock.Now).Min() is { } first ? $" {page.Clock.SpokenBy(page.Clock.Due(first))}" : " now";
            var what = due is [var only] ? Bold(only.Group, Some(only.Group.Crop, only.Beds.Count), only.Beds)
                : homes.Count <= 2 ? GoalWords.Listed([.. homes.Select(h => $"{Speech.Name(SpelledCount(h.Sum(d => d.Beds.Count), "crop"), [.. h.SelectMany(d => BedKeys(h.Key, d.Beds))])} at {Speech.Name(HomeName(h.Key))}")])
                : Speech.Name(SpelledCount(count, "crop"), [.. due.SelectMany(d => BedKeys(d.Group.Home, d.Beds))]);
            var where = due.Count == 1 ? $" at {Speech.Name(HomeName(homes[0].Key))}" : homes.Count > 2 ? $" in {HeaderWords.Spelled(homes.Count)} gardens" : string.Empty;
            var words = $"{what}{where} {(count == 1 ? "needs" : "need")} water{by}.";
            return new(FirstCapital(words) + (dying.Count > 0 ? $" {HeaderWords.Capital(dying.Count == count ? count == 1 ? "it's" : "they're" : $"{HeaderWords.Spelled(dying.Count)} of them {(dying.Count == 1 ? "is" : "are")}")} already wilting." : string.Empty) + ButUnclicked(groups))
            {
                Opens = () => ShowBeds(homes.Select(h => h.Key)),
                Rows = due.Count == 1 ? [] : [.. due.Take(AnswerLines).Select(d => WaterRow(d.Group with { Beds = d.Beds }))],
                Main = SeeTo([.. homes.Select(h => h.Key)]),
                Chips = [Ask("How often do they need water?", "how often do i need to water")],
            };
        }

        var next = groups.Where(g => g.Water is not null).OrderBy(g => g.Water).ToList();
        var unclicked = groups.Exists(g => g.Unclicked.Count > 0);
        if (next.Count == 0)
        {
            return new(unclicked ? ClickedFirst(groups) : groups.Count > 0 ? Unseen(asked).Count > 0 ? "Nothing that I know of needs water any more." : "Nothing needs water any more. What grows there will ripen without it." : "Nothing is growing there, so nothing needs water.")
            {
                Opens = () => ShowPage(MainTab.Gardens),
                Chips = [Ask("What's ready to harvest?"), Ask("What should I grow?")],
            };
        }

        var soon = next[0];
        var often = crop?.WiltHours is { } hours ? $" They want it every {hours} hours." : string.Empty;
        return new($"{(crop is not null ? "Not now" : unclicked ? "Nothing that I know of needs water now" : "Nothing needs water now")}. Next {(soon.Beds.Count == 1 ? "is" : "are")} {Bold(soon, Some(soon.Crop, soon.Beds.Count))} at {Speech.Name(HomeName(soon.Home))}, {soon.Page.Clock.SpokenBy(soon.Page.Clock.Due(soon.Water!.Value))}.{often}{ButUnclicked(groups)}")
        {
            Opens = () => ShowBeds([soon.Home]),
            Rows = next.Count == 1 ? [] : [.. next.Take(AnswerLines).Select(WaterRow)],
            Chips = [Ask("Remind me", "remind me to water my garden", FontAwesomeIcon.Bell), Ask("What's ready to harvest?")],
        };
    }

    private CaretakerRow WaterRow(CropGroup group) => new(NameOfSome(group), FontAwesomeIcon.Tint)
    {
        Picture = plugin.Crops.Icon(group.Crop),
        Note = $"{HomeName(group.Home)}, {group.Page.Where(group.Beds)}",
        Value = group.Beds.Any(b => b.Reading.State == BedState.Wilting) ? "Wilting" : group.Water is { } at ? group.Page.Clock.ShortestBy(group.Page.Clock.Due(at)) : null,
        Tone = group.Beds.Any(b => b.Reading.State == BedState.Wilting) ? Tone.Lost : group.Beds.Any(b => b.Reading.ToWater) ? Tone.Attention : Tone.Plain,
        Keys = BedKeys(group.Home, group.Beds),
        Run = () => OpenGarden(group.Home, group.Beds),
    };

    private CaretakerReply LastWateredAnswer(List<CropGroup> groups)
    {
        // The longest ago first: that's the one it matters for.
        var homes = groups.GroupBy(g => g.Garden)
            .Select(h => (h.Key.Home, h.Key.Page.Clock, At: h.SelectMany(g => g.Beds).Where(b => b.Bed.WateredAt is not null).Select(b => (DateTimeOffset?)b.Planter.Really(b.Bed.WateredAt!.Value)).Max()))
            .Where(h => h.At is not null).OrderBy(h => h.At).ToList();
        return homes.Count == 0 ? new("I haven't seen anybody water there yet.") { Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What needs water?")] }
            : new($"{Speech.Name(HomeName(homes[^1].Home), HomeKey(homes[^1].Home.Id))} last got water {homes[^1].Clock.Past(homes[^1].At!.Value).Replace(",", " at", StringComparison.Ordinal)}.")
            {
                Opens = () => ShowBeds(homes.Select(h => h.Home)),
                Rows = homes.Count == 1 ? [] : [.. homes.Take(AnswerLines).Select(h => new CaretakerRow(HomeName(h.Home), FontAwesomeIcon.Tint) { Value = h.Clock.Past(h.At!.Value), Keys = [HomeKey(h.Home.Id)], Run = () => OpenGarden(h.Home) })],
                Chips = [Ask("What needs water?")],
            };
    }

    private CaretakerReply GrowingAnswer(Asked asked)
    {
        var crop = CropAsked(asked);
        var groups = Growing(asked, crop is null ? null : c => c == crop);
        if (crop is not null && groups.Count == 0)
        {
            return NotGrowing(crop, asked);
        }

        if (groups.Count == 0)
        {
            return new("Nothing is growing there at the moment.") { Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What should I grow?"), Ask("Which beds are empty?")] };
        }

        if (groups is [var only])
        {
            var when = only.Ripe.Count > 0 ? only.Ripe.Count == only.Beds.Count ? "ready to harvest" : $"growing, and {HeaderWords.Spelled(only.Ripe.Count)} {(only.Ripe.Count == 1 ? "is" : "are")} ready"
                : only.Next is { } next ? $"growing, ready {(next.ByThen ? only.Page.Clock.SpokenBy(next.At) : only.Page.Clock.Spoken(next.At))}" : "growing";
            return new(FirstCapital($"{Bold(only, Some(only.Crop, only.Beds.Count))} at {Speech.Name(HomeName(only.Home))}, in {only.Page.Where(only.Beds)}, {(only.Beds.Count == 1 ? "is" : "are")} {when}.") + ButUnclicked(groups))
            {
                Opens = () => ShowBeds([only.Home]),
                Main = only.Ripe.Count > 0 ? SeeTo([only.Home]) : null,
                Chips = only.Ripe.Count > 0 || only.Unclicked.Count > 0 ? [] : [RemindOf(only), Ask("When do they need water?", $"when do my {plugin.Crops.Names.Kind(only.Crop)} need water")],
            };
        }

        var homes = groups.Select(g => g.Home).Distinct().ToList();
        var count = groups.Sum(g => g.Beds.Count);
        return new($"{Speech.Name(HeaderWords.Capital(crop is null ? SpelledCount(count, "crop") : Some(crop, count)), [.. groups.SelectMany(g => BedKeys(g.Home, g.Beds))])} {(count == 1 ? "is" : "are")} growing{(homes.Count == 1 ? $" at {Speech.Name(HomeName(homes[0]))}" : $" in {HeaderWords.Spelled(homes.Count)} gardens")}{(groups.Sum(g => g.Ripe.Count) is var ready and > 0 ? $", and {HeaderWords.Spelled(ready)} of them {(ready == 1 ? "is" : "are")} ready to harvest" : groups[0].Next is { } first ? $". The first will be ready {groups[0].Page.Clock.Spoken(first.At)}" : string.Empty)}.{ButUnclicked(groups)}")
        {
            Opens = () => ShowBeds(homes),
            Rows = [.. groups.Take(AnswerLines).Select(RowOf)],
            Chips = [Ask("What needs water?"), Ask("Which beds are empty?")],
        };
    }

    private CaretakerReply FreeBedsAnswer(Asked asked)
    {
        var all = GardensNow();
        var homes = all.Homes.Where(h => asked.Homes.Count == 0 || asked.Homes.Contains(h.Home.Id)).ToList();
        var free = homes.Select(h => (h.Home, h.Page, Beds: h.Page.Spots.Where(s => s.Reading.State == BedState.Empty && all.Keeps(h.Home, s.Planter) is null).ToList())).Where(h => h.Beds.Count > 0).ToList();
        var kept = homes.Sum(h => h.Page.Spots.Count(s => s.Reading.State == BedState.Empty && all.Keeps(h.Home, s.Planter) is not null));
        var reserved = kept > 0 ? $" {HeaderWords.Capital(SpelledCount(kept, "empty bed"))} {(kept == 1 ? "is" : "are")} reserved for {(plugin.CrossPlans.All.Count == 1 ? "your plan" : "your plans")}." : string.Empty;
        if (free.Count == 0)
        {
            return new($"{(Unseen(asked).Count > 0 ? "None that I know of" : "No, every bed is taken")}.{reserved}") { Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What's ready to harvest?")] };
        }

        string Count(List<BedSpot> beds) => beds.TrueForAll(b => b.Pot) ? SpelledCount(beds.Count, "flowerpot") : beds.TrueForAll(b => !b.Pot) ? SpelledCount(beds.Count, "empty bed") : $"{SpelledCount(beds.Count(b => !b.Pot), "empty bed")} and {SpelledCount(beds.Count(b => b.Pot), "flowerpot")}";
        var first = free.MaxBy(f => f.Beds.Count);
        return new($"You have {(free.Count <= 2 ? GoalWords.Listed([.. free.Select(f => $"{Speech.Name(Count(f.Beds), BedKeys(f.Home, f.Beds))} at {Speech.Name(HomeName(f.Home))}")]) : $"{Speech.Name(Count([.. free.SelectMany(f => f.Beds)]), [.. free.SelectMany(f => BedKeys(f.Home, f.Beds))])} in {HeaderWords.Spelled(free.Count)} gardens")}.{reserved}")
        {
            Opens = () => ShowBeds(free.Select(f => f.Home)),
            Rows = free.Count == 1 ? [] : [.. free.OrderByDescending(f => f.Beds.Count).Take(AnswerLines).Select(f => new CaretakerRow(HomeName(f.Home), FontAwesomeIcon.Seedling) { Note = HeaderWords.Capital(f.Page.Where(f.Beds)), Value = $"{f.Beds.Count} empty", Keys = BedKeys(f.Home, f.Beds), Run = () => OpenGarden(f.Home, f.Beds) })],
            Main = FreeSpots(first.Home, first.Page).Count == 0 ? null : new("Choose a crop for them", FontAwesomeIcon.Seedling, () =>
            {
                OpenGarden(first.Home);
                AskToPlant(first.Home, first.Page);
            },
            "plant") { Ends = true },
            Chips = [Ask("What should I grow?")],
        };
    }

    private CaretakerReply HarvestedAnswer(Asked asked)
    {
        var log = plugin.Store.Data.Harvests;
        var clock = new GardenClock(plugin.GardenTime.Now, TimeZoneInfo.Local);
        var names = plugin.Crops.Names;
        if (log is null || log.Latest.Count == 0)
        {
            return new("I haven't seen a harvest of yours yet. From the first one on, I'll keep count.") { Opens = () => ShowPage(MainTab.Gardens), Chips = [Ask("What's ready to harvest?")] };
        }

        if (CropAsked(asked) is { } crop)
        {
            var tally = log.Crops.Find(c => c.Crop == crop.Id);
            var last = log.Latest.FirstOrDefault(h => h.Crops.GetValueOrDefault(crop.Id) > 0);
            return new(tally is null or { Gave: 0 } ? $"No {Speech.Name(names.Kind(crop))} so far."
                : $"You've harvested {Speech.Name(Some(crop, tally.Gave))} so far, from {SpelledCount(tally.Beds, "bed")}{(last is null ? string.Empty : $". The last time was {clock.Past(last.At).Replace(",", " at", StringComparison.Ordinal)}")}.")
            {
                Opens = () => ShowPage(MainTab.Gardens),
                Chips = [Ask("Do I have any growing?", $"do i have any {names.Kind(crop)} growing")],
            };
        }

        const int Days = 7;
        var recent = log.Latest.Where(h => clock.Now - h.At < TimeSpan.FromDays(Days)).ToList();
        var sum = recent.SelectMany(h => h.Crops).Where(c => c.Value > 0).GroupBy(c => c.Key).Select(g => (Crop: Crops.Find(g.Key), Count: g.Sum(c => c.Value))).Where(c => c.Crop is not null).OrderByDescending(c => c.Count).ToList();
        var seeds = recent.SelectMany(h => h.Seeds).Sum(s => s.Value);
        var got = sum.Take(3).Select(c => Speech.Name(Some(c.Crop!, c.Count))).ToList();
        if (sum.Count > 3)
        {
            got.Add("a few others");
        }

        return new(sum.Count == 0 ? $"Nothing in the last {HeaderWords.Spelled(Days)} days. The harvest before that was on {clock.Date(log.Latest[0].At)}."
            : $"In the last {HeaderWords.Spelled(Days)} days you got {GoalWords.Listed(got)}{(seeds > 0 ? $", and {SpelledCount(seeds, "new seed")} from crossbreeding" : string.Empty)}.")
        {
            Opens = () => ShowPage(MainTab.Gardens),
            Rows = sum.Count < 2 ? [] : [.. sum.Take(AnswerLines).Select(c => new CaretakerRow(names.Many(c.Crop!), FontAwesomeIcon.Seedling) { Picture = plugin.Crops.Icon(c.Crop!), Value = Whole(c.Count) })],
            Chips = [Ask("What's ready to harvest?")],
        };
    }
}
