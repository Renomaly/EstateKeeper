using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>One thing there is to do for a plan.</summary>
/// <param name="Job">What it is: to water, harvest, plant or remove what died.</param>
/// <param name="Title">What to do, such as "Harvest 4 Mimett Gourds".</param>
/// <param name="Homes">Where.</param>
/// <param name="When">By when, such as "in 5h", "ready", "now" or "done".</param>
/// <param name="Done">Whether it has been done today.</param>
/// <param name="Guide">What goes into which bed, when it's to plant.</param>
/// <param name="Later">Whether it comes up later today.</param>
public sealed record PlanTask(TendJob Job, string Title, IReadOnlyList<Estate> Homes, StatusText When, bool Done = false, PlantGuide? Guide = null, bool Later = false)
{
    /// <summary>Gets where it is, such as "Amberdome and Frostlantern".</summary>
    public string Where => GoalWords.Listed([.. Homes.Select(h => HomeText.Name(h))]);

    /// <summary>Gets the title for where it's too long, such as "4 beds for Thavnairian Onion Seeds": the sign beside it says that they're planted.</summary>
    public string Brief => Job == TendJob.Plant ? Title[(Title.IndexOf(' ', StringComparison.Ordinal) + 1)..] : Title;
}

/// <summary>A seed or soil that the next stage of a plan takes.</summary>
/// <param name="Item">The item.</param>
/// <param name="Need">How many it takes.</param>
/// <param name="Have">How many of them are there for it.</param>
/// <param name="Grows">How many of the rest the plan's own harvests give.</param>
/// <param name="Comes">When that is, or null when all of the rest is bought or gathered.</param>
public sealed record StageItem(uint Item, int Need, int Have, int Grows = 0, DateTimeOffset? Comes = null)
{
    /// <summary>Gets how many still have to be bought or gathered.</summary>
    public int Gets => Math.Max(0, Need - Have - Grows);
}

/// <summary>The next stage of a plan.</summary>
/// <param name="From">When its first patch is planted.</param>
/// <param name="Items">What it takes.</param>
/// <param name="Last">Whether everything is planted, and only the last things are still to be bought.</param>
public sealed record PlanStage(DateTimeOffset From, IReadOnlyList<StageItem> Items, bool Last = false);

/// <summary>
/// A plan's page as players see it first (Renomaly approved the mock-ups, 2026-12-26): how much of what they want is there,
/// what to do today, or what comes next, and what the next stage takes.
/// </summary>
/// <param name="use">The plan.</param>
/// <param name="progress">How far it is.</param>
/// <param name="names">What the game calls its crops.</param>
/// <param name="clock">The time now.</param>
public sealed class PlanToday(CrossUse use, CrossProgress progress, CropNames names, GardenClock clock)
{
    // A plan that waited less long than this for a visit is still on track: its dates span a few days.
    private static readonly TimeSpan OnTrack = TimeSpan.FromDays(1);

    /// <summary>Gets the time now.</summary>
    public GardenClock Clock => clock;

    /// <summary>Gets a value indicating whether the day is nearly over.</summary>
    public bool Tonight => clock.Today == "tonight";

    /// <summary>Gets how it goes, such as "On track".</summary>
    public StatusText Stands =>
        use.Keeps ? KeepPage.HowItGoes(use)
        : use.DoneAt is not null ? new("Completed", Tone.Good)
        : use.Away ? new(CrossPage.Theirs, Tone.Plain)
        : use.Asks is not null || use.Fork is { Stops: true } ? new("Needs your OK", Tone.Attention)
        : use.Paused ? new("Paused", Tone.Plain)
        : use.Late is null ? new("Working it out", Tone.Plain)
        : progress.Behind is var behind && behind >= OnTrack ? new($"{CrossPage.Days(behind)} behind", Tone.Attention)
        : new("On track", Tone.Good);

    /// <summary>Gets how much of what's wanted is there, how much of it grows, and how much is still to come.</summary>
    /// <param name="seeds">How many of the wanted seeds are in the bags, for a plan that wants seeds.</param>
    public (int Harvested, int Growing, int Coming) Parts(int seeds)
    {
        if (!use.Crops)
        {
            var have = Math.Min(seeds, use.Wanted);
            return (have, 0, use.Wanted - have);
        }

        var grown = Math.Min(use.Ready, use.Wanted);
        var target = Crops.Find(use.Target);
        var growing = Math.Min(use.Wanted - grown, progress.Growing.SelectMany(s => s.Parts).Where(p => p.Grows).Sum(p => progress.Standing(p).Count * (target?.YieldIn(p.Soil) ?? 1)));
        return (grown, growing, use.Wanted - grown - growing);
    }

    /// <summary>Gets the question about crops the player got in another way, or nothing.</summary>
    /// <param name="more">How many there are (<see cref="CrossProgress.Elsewhere"/>).</param>
    public (string Title, string Text) Elsewhere(int more)
    {
        if (more <= 0)
        {
            return (string.Empty, string.Empty);
        }

        var left = use.Wanted - use.Ready;
        var them = more == 1 ? "it" : "them";
        return ($"{HeaderWords.Capital(HeaderWords.Spelled(more))} more {CrossPage.Thing(new(use.Target, more, true), names)}",
            $"You got {them} another way than from this plan. {(more >= left ? $"Count {them}, and the plan is complete." : $"Count {them}, and the plan grows {HeaderWords.Spelled(left - more)} more.")}");
    }

    /// <summary>Gets what to do for it today, with what was done already in front.</summary>
    /// <param name="homes">The homes with a garden, the one that needs the player first in front.</param>
    /// <param name="steps">Gets all there is to do in a garden, whoever does it.</param>
    /// <param name="wants">Gets what the plan plants there now, whether or not its seeds and soils are there.</param>
    /// <param name="held">How many of an item the player has with them for it.</param>
    /// <param name="gets">How many they have anywhere, or can buy. What only a coming harvest gives isn't in it: until then its patch waits.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <param name="together">Whether the same work in several gardens is one line, because a round does it.</param>
    public IReadOnlyList<PlanTask> Tasks(IEnumerable<Estate> homes, Func<Estate, IReadOnlyList<TendStep>> steps, Func<Estate, IReadOnlyList<TendStep>> wants, Func<uint, int> held, Func<uint, int> gets, HarvestLog? log, bool together)
    {
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(wants);
        ArgumentNullException.ThrowIfNull(gets);
        List<Work> works = [];
        List<PlanTask> plants = [];
        foreach (var home in homes.Where(h => h.Garden is not null))
        {
            var beds = OwnBeds(home);
            works.AddRange(Past(home, beds, log));
            if (beds.Count == 0)
            {
                continue;
            }

            // Its patches also wait for what isn't its own: crops the player harvests, and dead ones.
            var wanted = wants(home);
            var waits = wanted.Where(s => s.Job != TendJob.Fertilize).Select(s => s.Planter).ToHashSet();
            var here = steps(home).Where(s => beds.Contains(s.Bed) || (s.Job is TendJob.Harvest or TendJob.Clear && waits.Contains(s.Planter))).ToList();
            works.Add(new(TendJob.Look, home, [.. steps(home).Where(s => s.Job == TendJob.Look).Select(s => s.Bed)]));
            works.Add(new(TendJob.Water, home, [.. here.Where(s => s.Job == TendJob.Water).Select(s => s.Bed)]));

            // By hand, what the first half of a patch gives says whether something is planted beside the other one first.
            foreach (var half in here.Where(s => s.Job == TendJob.Harvest).GroupBy(s => !together && s.Awaits).OrderBy(g => g.Key))
            {
                works.Add(new(TendJob.Harvest, home, [.. half.Select(s => s.Bed)]) { After = half.Key });
            }

            works.Add(new(TendJob.Clear, home, [.. here.Where(s => s.Job == TendJob.Clear).Select(s => s.Bed)]));

            var hungry = wanted.Where(s => s.Job == TendJob.Fertilize).ToList();
            works.Add(new(TendJob.Fertilize, home, [.. hungry.Select(s => s.Bed)]) { Lacks = held(TendPlan.Fertilizer) < hungry.Count });

            // Patches that wait for their harvest come after those that are free. Flowerpots with the same crop are one line.
            var guides = waits.Select(p => PlantGuide.Of(p, wanted)).OfType<PlantGuide>().ToList();
            var pots = guides.Where(g => g.Pots).GroupBy(g => (g.Beds[0].Crop, Waits(g))).Select(g => PlantGuide.Of(g, gets)).OfType<PlantGuide>();
            plants.AddRange(guides.Where(g => !g.Pots && g.Missing(gets).Count == 0).Concat(pots).Select(g => Plant(home, g, held)).OrderBy(t => t.When.Words == Then));
        }

        works.RemoveAll(w => w.Crops.Count == 0);
        var open = works.Where(w => !w.Done);
        return
        [
            .. works.Where(w => w.Done).GroupBy(w => (w.Job, Home: together ? Guid.Empty : w.Home.Id)).Select(g => Line([.. g], together)),
            .. together
                ? open.GroupBy(w => w.Job).OrderBy(g => g.Key).Select(g => Line([.. g], together)).Concat(plants.OrderBy(t => t.When.Words == Then))
                : open.GroupBy(w => w.Home).SelectMany(g => g.Select(w => Line([w], together)).Concat(plants.Where(p => p.Homes[0] == g.Key)))
                    .Concat(plants.Where(p => open.All(w => w.Home != p.Homes[0]))),
        ];
    }

    /// <summary>Gets what comes next when there's nothing to do now: the next time to water, to harvest, to plant and to fertilise.</summary>
    /// <param name="week">What the next days ask for.</param>
    public IReadOnlyList<PlanTask> Coming(IReadOnlyList<GardenDate> week)
    {
        ArgumentNullException.ThrowIfNull(week);
        List<(DateTimeOffset At, PlanTask Task)> tasks = [];
        foreach (var job in new[] { TendJob.Water, TendJob.Harvest, TendJob.Plant })
        {
            foreach (var day in week)
            {
                var works = day.Visits.Select(v => (Visit: v, Beds: OwnBeds(v.Home).Where(b => v.Beds.TryGetValue(b, out var asks) && asks.Has(job)).ToList())).Where(w => w.Beds.Count > 0).ToList();
                if (works.Count == 0)
                {
                    continue;
                }

                var first = works.Min(w => w.Visit.At);
                var at = day.Day == 0 || first > clock.Start(day.Day) ? first : clock.Start(day.Day);
                StatusText when = new(day.Day == 0 ? clock.Time(at) : clock.ShortDate(clock.Start(day.Day)), Tone.Plain);
                if (job == TendJob.Plant)
                {
                    var (visit, beds) = works[0];
                    tasks.Add((at, new(job, Planting(visit.Home, beds, b => visit.Beds[b].Crop), [visit.Home], when, Later: day.Day == 0)));
                }
                else
                {
                    var words = job == TendJob.Water ? Watering(works.Sum(w => w.Beds.Count)) : Harvesting([.. works.SelectMany(w => w.Beds.Select(b => w.Visit.Beds[b].Crop?.Id ?? 0))]);
                    tasks.Add((at, new(job, words, [.. works.Select(w => w.Visit.Home)], when, Later: day.Day == 0)));
                }

                break;
            }
        }

        // Crops that were planted together are fertilised together, so the first one says when.
        var meals = progress.Patches.Select(p => p.Home).Distinct().Select(progress.HomeOf).OfType<Estate>()
            .SelectMany(h => OwnBeds(h).Select(b => (Home: h, At: FishMeal.Next(b, use.Strategy.Feeds, clock.Now)))).Where(m => m.At is not null).OrderBy(m => m.At).ToList();
        if (meals is [{ At: { } next }, ..])
        {
            var those = meals.FindAll(m => m.At - next < Bed.FertilizerRest);
            var today = clock.Days(next) == 0;
            tasks.Add((next, new(TendJob.Fertilize, Fertilising(those.Count), [.. those.Select(m => m.Home).Distinct()], new(today ? clock.Time(next) : clock.ShortDate(next), Tone.Plain), Later: today)));
        }

        return [.. tasks.OrderBy(t => t.At).Select(t => t.Task)];
    }

    /// <summary>Gets what the next stage takes, or null when nothing is needed any more.</summary>
    /// <param name="kept">How many of an item are there for the plan.</param>
    /// <param name="gets">What the plan as a whole still lacks (<see cref="CrossShares.For"/>): of the seeds it crosses itself only those it buys, and at its end the crops it buys.</param>
    /// <param name="holds">Whether a round broke off at a bed that hasn't been looked at since, or null. It may have been planted.</param>
    public PlanStage? Next(Func<uint, int> kept, IReadOnlyList<(uint Item, int Need, int Missing)> gets, Func<Bed, bool>? holds = null)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(gets);
        if (progress.Done)
        {
            return null;
        }

        // Beds that were left without a seed or soil go first.
        List<(uint Seed, uint Soil)> bare =
        [
            .. from sowing in progress.Sowings
               where sowing.PlantedAt is not null && !progress.Passed(sowing) && !progress.Stored(sowing.Home, sowing.Patch)
               from planting in progress.Whole(sowing).Parts
               from bed in progress.Bare(planting)
               where holds?.Invoke(bed) != true
               select (Crops.Find(planting.Crop)!.Seed, planting.SoilOf(bed.Number)),
        ];
        var later = progress.Later.Where(s => !progress.Stored(s.Home, s.Patch)).ToList();
        if (bare.Count == 0 && later.Count == 0)
        {
            // Nothing is planted before the patch is back from the storeroom, and nothing is bought for it until then.
            return gets.Count == 0 || progress.Patches.Any(p => progress.Stored(p.Home, p.Patch)) ? null : new(clock.Now, [.. gets.Select(g => new StageItem(g.Item, g.Need, g.Need - g.Missing))], Last: true);
        }

        // It's what goes in on that visit. What's planted after a later harvest waits, as that may change it. A plan that keeps
        // growing has one list for all that's planted this week.
        DateTimeOffset At(CrossSowing sowing) => sowing.From > clock.Now ? sowing.From : clock.Now;
        var first = bare.Count > 0 ? clock.Now : later.Min(At);
        var stage = later.Where(s => use.Keeps || At(s) - first < CrossOutlook.Waits).Select(progress.Whole).ToList();
        Dictionary<uint, int> takes = [];
        foreach (var (seed, soil) in bare)
        {
            Add(seed, 1);
            Add(soil, 1);
        }

        foreach (var part in stage.SelectMany(s => s.Parts))
        {
            var held = holds is null ? [] : progress.PlanterOf(part.Home, part.Patch)?.Beds.Where(holds).Select(b => b.Number).ToHashSet() ?? [];
            var temporary = part.Temporary.Count(b => !held.Contains(b));
            Add(Crops.Find(part.Crop)!.Seed, part.Beds.Count(b => !held.Contains(b)) + temporary);
            Add(Soils.Potting, temporary);
            foreach (var bed in part.Beds.Where(b => !held.Contains(b)))
            {
                Add(part.SoilOf(bed), 1);
                Add(TendPlan.Fertilizer, part.PlantedAt is null ? part.Meals : 0);
            }
        }

        // What grows already still gets some too.
        Add(TendPlan.Fertilizer, progress.Meals);

        // Of the seeds it crosses itself only those it starts with are bought. The others come from a harvest.
        var crossed = use.Strategy.Crosses.Keys.Where(c => Crops.Find(c) is not null).ToDictionary(c => Crops.Find(c)!.Seed);
        var lacks = gets.ToDictionary(g => g.Item, g => g.Missing);
        var from = bare.Count > 0 ? clock.Now : stage.Min(s => s.From) + progress.Behind;
        return new(from > clock.Now ? from : clock.Now, [.. takes.Select(t => Of(t.Key, t.Value)).OrderBy(i => i.Have >= i.Need).ThenBy(i => Crops.All.All(c => c.Seed != i.Item))]);

        StageItem Of(uint item, int need)
        {
            var have = Math.Min(need, kept(item));
            var grows = crossed.ContainsKey(item) ? Math.Max(0, need - have - lacks.GetValueOrDefault(item)) : 0;
            return new(item, need, have, grows, grows == 0 ? null : Harvest(crossed[item]));
        }

        // What grows for it gives them, or what's planted for it this week.
        DateTimeOffset Harvest(int crop)
        {
            List<DateTimeOffset> grows = [.. progress.Growing.Where(s => !s.Grows && s.Gives == crop).Select(s => progress.ReadyAt(s) ?? s.To)];
            return grows.Count == 0 ? later.Where(s => !s.Grows && s.Gives == crop).Select(s => s.To + progress.Behind).DefaultIfEmpty(clock.Now).Min() : use.Keeps ? grows.Min() : grows.Max();
        }

        void Add(uint item, int count)
        {
            if (count > 0)
            {
                takes[item] = takes.GetValueOrDefault(item) + count;
            }
        }
    }

    /// <summary>Gets how the player comes by something the next stage takes, or where they have it.</summary>
    /// <param name="item">What it takes.</param>
    /// <param name="offer">What it costs.</param>
    /// <param name="bags">How many of them are in the player's bags for the plan.</param>
    /// <param name="keeper">The retainer that has some, or null.</param>
    /// <param name="area">Where it's gathered, or null when nobody knows.</param>
    /// <param name="shops">Whether Shopping gets it, and not the player.</param>
    /// <param name="forMe">Whether another plugin gathers what's gathered, and not the player.</param>
    public string Source(StageItem item, SeedOffer offer, int bags, string? keeper, string? area = null, bool shops = false, bool forMe = false)
    {
        ArgumentNullException.ThrowIfNull(item);
        var left = item.Gets;
        var rest = item.Grows == 0 ? string.Empty : $", {item.Grows} from harvests";
        return item.Have >= item.Need ? bags >= item.Need ? "In your bags" : keeper is null ? "Owned" : shops ? "Fetched from a retainer" : $"With your retainer {keeper}"
            : left == 0 ? item.Comes is { } at && clock.Days(at) > 0 ? $"From the harvest on {clock.ShortDate(at)}" : "From the next harvest"
            : offer.Gathers && forMe ? $"Gathered for you{(area is null ? string.Empty : $", {area}")}{rest}"
            : offer.Gathers || offer is { Price: null, CanGather: true } ? $"Gather {left}{(area is null ? string.Empty : $", {area}")}{rest}"
            : offer.Trades ? $"Get {left}, {offer.Trade} each{rest}"
            : $"{(shops ? "Buying" : "Buy")} {left}, {(offer.Price is { } each ? $"about {CrossPage.Near(left * each)} gil" : "price unknown")}{rest}";
    }

    // A patch that's still to be harvested or cleared comes after that.
    private const string Then = "then";

    private bool Today(DateTimeOffset? at) => at is { } time && clock.Days(time) == 0;

    // The beds of a garden that are the plan's now.
    private HashSet<Bed> OwnBeds(Estate home) =>
    [
        .. from place in progress.Patches
           where place.Home == home.Id && progress.PlanterOf(home.Id, place.Patch) is not null && !progress.Stored(home.Id, place.Patch)
           let own = progress.BedsOf(home.Id, place.Patch)
           from bed in progress.PlanterOf(home.Id, place.Patch)!.Beds
           where own.Contains(bed.Number)
           select bed,
    ];

    // What was done for it there today: the beds and the harvests say it.
    private IEnumerable<Work> Past(Estate home, HashSet<Bed> beds, HarvestLog? log)
    {
        bool Done(Bed bed, DateTimeOffset? at) => at is { } time && Today(home.Garden!.Planters.Find(p => p.Beds.Contains(bed))?.Really(time) ?? time);
        yield return new(TendJob.Water, home, [.. beds.Where(b => Done(b, b.WateredAt) && b.WateredAt != b.PlantedAt)], Done: true);
        var harvests = log?.Latest.Where(h => h.Home == home.Id && Today(h.At) && h.At >= use.StartedAt && use.Plantings.Exists(p => p.PlantedAt is not null && p.IsIn(h.Home, h.Place))).SelectMany(h => h.Each).ToList() ?? [];
        yield return new(TendJob.Harvest, home, [], Done: true) { Crops = [.. harvests.Select(b => b.Crop)] };
        yield return new(TendJob.Fertilize, home, [.. beds.Where(b => use.Strategy.Feeds != CrossFeeding.None && Done(b, b.FertilizedAt))], Done: true);
        yield return new(TendJob.Plant, home, [.. beds.Where(b => Done(b, b.PlantedAt) && progress.Growing.Any(s => progress.Standing(s).Contains(b)))], Done: true);
    }

    private PlanTask Line(IReadOnlyList<Work> works, bool together)
    {
        var job = works[0].Job;
        List<int> crops = [.. works.SelectMany(w => w.Crops)];
        List<Estate> homes = [.. works.Select(w => w.Home).Distinct()];
        var title = job switch
        {
            TendJob.Water => Watering(crops.Count),
            TendJob.Harvest => Harvesting(crops),
            TendJob.Clear => $"Remove {HeaderWords.Counted(crops.Count, "dead crop")}",
            TendJob.Look => $"Check {HeaderWords.Counted(crops.Count, "bed")}",
            TendJob.Fertilize => Fertilising(crops.Count),
            _ => Planting(homes[0], [.. works.SelectMany(w => w.Beds)], b => b.Growing),
        };
        return new(job, title, homes, works[0].Done ? new("done", Tone.Good) : job == TendJob.Look ? new(together ? "next round" : "click each once", Tone.Attention) : job == TendJob.Water ? WaterBy([.. works.SelectMany(w => w.Beds)]) : job == TendJob.Clear ? new("now", Tone.Lost) : job == TendJob.Fertilize ? works[0].Lacks ? new("needs supplies", Tone.Attention) : new("now", Tone.Pending) : works[0].After ? new(Then, Tone.Pending) : new("ready", Tone.Good), works[0].Done);
    }

    private static string Watering(int count) => $"Water {HeaderWords.Counted(count, "crop")}";

    private static string Fertilising(int count) => $"Fertilise {HeaderWords.Counted(count, "crop")}";

    private string Harvesting(IReadOnlyList<int> crops) =>
        crops.Distinct().Count() == 1 && Crops.Find(crops[0]) is { } crop ? $"Harvest {crops.Count} {(crops.Count == 1 ? names.One : names.Many)(crop)}" : $"Harvest {HeaderWords.Counted(crops.Count, "bed")}";

    // Beds are planted for the crop itself, or for the seeds that come out of it.
    private string Planting(Estate home, IReadOnlyList<Bed> beds, Func<Bed, Crop?> cropOf)
    {
        var patch = home.Garden!.Planters.Find(p => p.Beds.Contains(beds[0]))?.Place ?? 0;
        var sowings = progress.Sowings.Where(s => (s.Home, s.Patch) == (home.Id, patch) && s.HarvestedAt is null && beds.Any(b => s.CropOf(b.Number) is { } crop && crop == cropOf(b))).ToList();
        return Planted(sowings.FirstOrDefault(), beds.Count, cropOf(beds[0]));
    }

    private string Planted(CrossSowing? sowing, int beds, Crop? crop) =>
        sowing is { Grows: false } && Crops.Find(sowing.Gives) is { } gives ? $"Plant {HeaderWords.Counted(beds, "bed")} for {names.Seeds(gives)}"
        : crop is not null ? $"Plant {beds} {(beds == 1 ? names.One : names.Many)(crop)}" : $"Plant {HeaderWords.Counted(beds, "bed")}";

    private PlanTask Plant(Estate home, PlantGuide guide, Func<uint, int> held)
    {
        var sowing = guide.Pots ? null : progress.Sowings.FirstOrDefault(s => (s.Home, s.Patch) == (home.Id, guide.Planter.Place) && s.HarvestedAt is null && guide.Beds.All(b => s.CropOf(b.Number) == b.Crop));
        StatusText when = Waits(guide) ? new(Then, Tone.Pending) : guide.Missing(held).Count > 0 ? new("needs supplies", Tone.Attention) : new("now", Tone.Pending);
        return new(TendJob.Plant, Planted(sowing, guide.Beds.Count, guide.Beds[0].Crop), [home], when, Guide: guide);
    }

    // Whether something is to be harvested or removed first.
    private bool Waits(PlantGuide guide) => guide.Places.Any(b => BedReading.Of(b, clock.Now).State is BedState.Ready or BedState.Stays or BedState.Dead);

    // By when the first of them needs water.
    private StatusText WaterBy(IReadOnlyList<Bed> beds)
    {
        var readings = beds.Select(b => BedReading.Of(b, clock.Now)).ToList();
        var dying = readings.Where(r => r.State == BedState.Wilting).ToList();
        var by = dying.Count > 0 ? dying.Min(r => r.DiesAt) : readings.Min(r => r.WaterBy);
        return by - clock.Now is { } left && left > TimeSpan.Zero ? new($"{(dying.Count > 0 ? "dies " : string.Empty)}in {PlaceNotes.Left(left)}", dying.Count > 0 ? Tone.Lost : Tone.Attention)
            : new("now", dying.Count > 0 ? Tone.Lost : Tone.Attention);
    }

    // Some work of one kind in one garden.
    private sealed record Work(TendJob Job, Estate Home, IReadOnlyList<Bed> Beds, bool Done = false)
    {
        public IReadOnlyList<int> Crops { get; init; } = [.. Beds.Select(b => b.Crop)];

        public bool After { get; init; }

        public bool Lacks { get; init; }
    }
}
