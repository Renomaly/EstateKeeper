// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Globalization;
using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// DalamudQA's hold on a pretend world: it starts one, moves the clock, decides the luck, plays another gardener and
/// breaks things, and reads everything as data beside what the pages say. Nothing here reaches the game.
/// </summary>
/// <param name="data">EstateKeeper's saved data. The caller has set the player's own gardens aside.</param>
/// <param name="homes">EstateKeeper's homes, and those shared with the player.</param>
/// <param name="configuration">The settings.</param>
/// <param name="time">Gardening's clock.</param>
/// <param name="nameOf">What the game calls a crop.</param>
/// <param name="save">Saves the data.</param>
/// <param name="shops">Shopping, which buys in the world's shops.</param>
/// <param name="make">Makes what works in the gardens for a host.</param>
internal sealed class QaWorld(EstateData data, Func<IReadOnlyCollection<Estate>> homes, Configuration configuration, GardenTime time, Func<Crop, string> nameOf, Func<bool> save, IGardenShops shops, Func<IGardenHost, GardenWork> make)
{
    /// <summary>What the player has when a world begins, unless a test says otherwise.</summary>
    private const long Gil = 1_000_000;

    private GardenWorld? world;
    private QaWorldGardens? gardens;
    private QaWorldHost? host;
    private QaWorldHands? hands;
    private QaWorldGatherer? gatherer;

    /// <summary>Gets a value indicating whether a world stands.</summary>
    public bool Stands => world is not null;

    /// <summary>Gets what works in its gardens, or null when there is none.</summary>
    public GardenWork? Work { get; private set; }

    /// <summary>Gets where the player stands in it.</summary>
    public (Estate? Home, bool Outside) Standing => host?.Standing is { } at ? (at.Home, at.Outside) : (null, false);

    /// <summary>Gets the shops of the world, for the simulated shopping run.</summary>
    /// <returns>The scenario, or null when no world stands.</returns>
    public ShoppingScenario? Shops() => world is null ? null : QaWorldShops.Open(world, world.Shops.Keys.ToDictionary(i => i, _ => 60));

    /// <summary>Gets what <see cref="Shops"/> follows from. While it stays the same the shops needn't be opened again.</summary>
    public string ShopsBasis => world is null ? string.Empty
        : string.Join(";", [$"{world.Gil}", Of(world.Bags), Of(world.Retainer), .. world.Shops.OrderBy(s => s.Key).Select(s => $"{s.Key}:{s.Value.Each}")]);

    private static string Of(IReadOnlyDictionary<uint, int> items) => string.Join(",", items.OrderBy(i => i.Key).Select(i => $"{i.Key}:{i.Value}"));

    /// <summary>The shopping run bought something in the world's shops.</summary>
    /// <param name="item">The item.</param>
    /// <param name="count">How many.</param>
    /// <param name="gil">What it cost in all.</param>
    public void Bought(uint item, int count, uint gil) => world?.Buy(QaWorldHands.Who, item, count, gil);

    /// <summary>Does what DalamudQA asks for.</summary>
    /// <param name="what">
    /// "start": a world with these patches, homes apart by a bar: "round" or "round | oblong | deluxe deluxe flowerpot". A
    /// number after them is the player's gil: "round 50000". The flowerpots are counted after the patches in the yard.
    /// "move": the clock goes on by "24h", "3d", "2w" or to the "next" change of a crop.
    /// "luck": "average", "none", "poor 1", "rolled 1", or "without 7750 1" for luck that never gives that seed.
    /// "give": "7731 4", and "7731 4 retainer" for what their retainer has. "use": the player uses up "8166 4" of their bags.
    /// "price": "8183 95000" is what one costs on the market board from now on. "8183 none": nobody sells it any more.
    /// "room": how many more kinds of items there's room for in the bags.
    /// "player" and "neighbour": someone does something that EstateKeeper doesn't see, in a home's patch's bed: "water
    /// 1.1.3", "harvest 1.1.3", "remove 1.1.3" or "plant 1.1.3 8182".
    /// "hand": the player does all of today's tasks that their supplies are there for, as the pages say, and EstateKeeper
    /// sees it. With a home's number only those there.
    /// "gather": the player gathers, or trades seals for, what the plans' next stages leave to them.
    /// "gatherer": how the pretend Gather &amp; Chill behaves, see <see cref="QaWorldGatherer.Behave"/>. "gathernow": the player presses
    /// "Gather now" for the plans that have it gather, and "gatherstop" stops that.
    /// "correct": the player sets a bed right on its page, see <see cref="QaWorldCorrections"/>: "1.1.3 water". "undo" takes
    /// their last record back, or the third with "3". "check": they want a home's garden checked again.
    /// "store" and "back": the player puts a patch into the outdoor storeroom, by its home and number as in "1.1", or back into
    /// the yard. EstateKeeper sees it, unless "unseen" follows. "forget": they say on its page that a stored one won't come back.
    /// "swap": they store a patch, place the Deluxe Garden Patch from their bags in its stead, and say so on its page. "7130 1" gives them one.
    /// "cross" and "early": they choose crosses for beds outside the plans, see <see cref="QaWorldCrosses"/>.
    /// "hinder": see <see cref="QaWorldHands.Hinder"/>.
    /// "stand": at a home, by its number, or nothing. "1 inside" is in the house, where the flowerpots are.
    /// "look": EstateKeeper sees all beds of a home, as if the player had looked at each.
    /// "character": the player logs in with another of their characters, by its number, with a number of gil when it's new:
    /// "2 50000". "0" logs out. Each has bags, a retainer and gil of their own.
    /// "fetch": the player takes everything their retainer has.
    /// "restart": EstateKeeper starts afresh, with only what it saved.
    /// </param>
    /// <param name="words">The words that belong to it.</param>
    /// <returns>Why not, or null.</returns>
    public string? Do(string? what, string? words)
    {
        var parts = (words ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (what == "start")
        {
            return Start(words ?? string.Empty);
        }

        if (world is null || gardens is null || host is null || hands is null)
        {
            return "no pretend world stands: start one";
        }

        switch (what)
        {
            case "move":
                return Move(parts);
            case "luck":
                if (LuckOf(parts) is not { } luck)
                {
                    return "say average, none, poor 1, rolled 1 or without 7750 1";
                }

                world.Luck = luck;
                return null;
            case "give" when parts is [var item, var many, .. var rest] && Id(item) is { } given && Number(many) is > 0 and var count && rest is [] or ["retainer"]:
                world.Give(given, count, rest.Length > 0);
                return null;
            case "use" when parts is [var item, var many] && Id(item) is { } gone && Number(many) is > 0 and var count:
                return world.Use("the player", gone, count) == WorldReply.Done ? null : $"the game doesn't do that: {world.Books.Lines[^1].Note}";
            case "price" when parts is [var item, var price] && Id(item) is { } sold && (price == "none" || Number(price) is > 0):
                if (price == "none")
                {
                    world.Shops.Remove(sold);
                }
                else
                {
                    world.Shops[sold] = new WorldOffer(Number(price)!.Value);
                }

                return null;
            case "room" when parts is [var room] && Number(room) is >= 0 and var kinds:
                world.Room = kinds;
                return null;
            case "player" or "neighbour" when parts is [var deed, var where, .. var seed] && BedAt(where) is { } bed:
                return Let(what == "player" ? "the player" : GardenWorld.Neighbour, deed, bed, seed is [var s] ? Id(s) : null);
            case "hand" when parts is []:
                new QaWorldPlayer(world, gardens, data).Follow(Work!);
                return null;
            case "hand" when parts is [var at] && HomeAt(at) is { } home:
                new QaWorldPlayer(world, gardens, data).Follow(Work!, home);
                return null;
            case "gather" when parts is []:
                return new QaWorldPlayer(world, gardens, data).Gather(Work!) ? null : "nobody gathers or trades some of it";
            case "gatherer":
                return gatherer!.Behave(words);
            case "gathernow" when parts is []:
                return Work!.Gathering.Start(Work.Plans.All, world.Now) ? null : Work.Gathering.Refused ?? "something is being gathered already";
            case "gatherstop" when parts is []:
                Work!.Gathering.Stop(world.Now);
                return null;
            case "hinder":
                return hands.Hinder(words);
            case "stand" when parts is []:
                host.Stand(null);
                return null;
            case "stand" when parts is [var at, .. var where] && HomeAt(at) is { } home && where is [] or ["inside"]:
                host.Stand(home, where.Length == 0);
                return null;
            case "look" when parts is [var at] && HomeAt(at) is { } home:
                gardens.Show(home);
                return null;
            case "correct" when parts is [var where, .. var says]:
                return new QaWorldCorrections(Work!, gardens).Correct(where, says);
            case "undo" when parts is [] || (parts is [var which] && Number(which) is > 0):
                return new QaWorldCorrections(Work!, gardens).Undo(parts is [var n] ? Number(n)!.Value : 1);
            case "store" or "back" when parts is [var where, .. var rest] && PatchAt(where) is var (home, patch) && rest is [] or ["unseen"]:
                if ((what == "store" ? world.Store("the player", patch) : world.PutBack("the player", patch)) != WorldReply.Done)
                {
                    return $"the game doesn't do that: {world.Books.Lines[^1].Note}";
                }

                if (rest.Length == 0)
                {
                    gardens.Count(home, Work!.Plans);
                }

                return null;
            case "forget" when parts is [var where] && PatchAt(where) is var (home, patch) && home.Garden?.Stored.Find(p => p.Place == patch.Number) is { } gone:
                Work!.Plans.Forget(home, gone);
                return null;
            case "swap" when parts is [var where] && PatchAt(where) is var (home, patch) && home.Garden?.Planters.Find(p => p.Place == patch.Number) is { } old:
                gardens.Show(home);
                if (world.Swap("the player", patch, GrowPage.DeluxePatch, WorldPatchKind.Deluxe) != WorldReply.Done)
                {
                    return $"the game doesn't do that: {world.Books.Lines[^1].Note}";
                }

                Work!.Plans.Swap(home, old);
                return null;
            case "cross" when parts is [var where, .. var says]:
                return new QaWorldCrosses(Work!, gardens).Cross(where, says);
            case "early" when parts is [var where, var way]:
                return new QaWorldCrosses(Work!, gardens).Early(where, way);
            case "check" when parts is [var at] && HomeAt(at) is { Garden: { } garden }:
                Work!.Gardener.Check(garden, check: true);
                return null;
            case "character" when parts is [var which, .. var rest] && Number(which) is >= 0 and <= 8 and var character && (rest is [] || (rest is [var own] && Number(own) is >= 0)):
                host.Stand(null);
                world.LogIn(character, rest is [var has] ? Number(has)!.Value : Gil);
                return null;
            case "fetch":
                world.Fetch();
                return null;
            case "restart":
                Restart();
                return null;
            default:
                return "say start, move, luck, give, use, price, room, player, neighbour, hand, gather, gatherer, gathernow, gatherstop, correct, undo, check, store, back, forget, swap, cross, early, hinder, stand, look, character, fetch or restart, and what they need";
        }
    }

    /// <summary>Gets everything about the world and about what EstateKeeper makes of it, as data. Changes nothing.</summary>
    public object? State()
    {
        if (world is null || gardens is null || Work is null)
        {
            return null;
        }

        var plans = Work.Plans.All;
        var allDone = plans.Count > 0 && plans.All(p => p.DoneAt is not null);
        return new
        {
            now = world.Now,
            ahead = time.Ahead,
            next = world.NextChange,
            luck = world.Luck.Name,
            character = world.Character,
            gil = world.Gil,
            spent = world.Books.Spent,
            bags = Named(world.Bags),
            retainer = Named(world.Retainer),

            // The pretend Gather & Chill, and what EstateKeeper has it do.
            gathering = new
            {
                missing = Work.Gathering.Missing,
                works = gatherer!.Works,
                refused = Work.Gathering.Refused,
                order = Work.Gathering.Order is { } order ? new { lines = order.Lines.Select(l => $"{l.Count} {GardenBooks.Name(l.Item)}"), got = order.Got, wanted = order.Wanted, end = order.End?.ToString() } : null,
            },
            stored = gardens.Homes.SelectMany(h => (h.Garden?.Stored ?? []).Select(p => new { where = gardens.Of(p, p.Beds[0]).Bed.Patch.ToString(), since = p.Rests?[^1].From })),
            beds = gardens.Homes.SelectMany(h => (h.Garden is { } garden ? garden.Planters.Concat(garden.Stored) : []).SelectMany(p => p.Beds.Select(b => (Known: b, Bed: gardens.Of(p, b).Bed)))).Select(b => new
            {
                where = b.Bed.ToString(),
                look = world.LookAt(b.Bed).ToString(),
                crop = GardenRules.Of(b.Bed.Seed)?.Name,

                // What EstateKeeper thinks there is. Its pages say the same.
                known = b.Known.Look.ToString(),
                knownCrop = b.Known.Growing is { } crop ? nameOf(crop) : null,
                knownReady = b.Known.ReadyAt,
                knownSoil = b.Known.Soil,
                knownPlanted = b.Known.PlantedAt,
                knownWatered = b.Known.WateredAt,

                // Someone watered it after this, though EstateKeeper didn't see that.
                knownWateredSince = b.Known.WateredSince,
                knownFertilized = b.Known.FertilizedAt,
                someoneElses = b.Known.ByOthers,

                // What the player chose for it, outside the plans.
                next = b.Known.Then is > 0 and var then ? nameOf(Crops.Find(then)!) : null,
                nextFor = b.Known.ThenGives > 0 ? nameOf(Crops.Find(b.Known.ThenGives)!) : null,
                kept = b.Known.Kept,
            }),
            plans = plans.Select(p => new
            {
                wants = $"{(p.Keeps ? "always more" : p.Wanted)} {nameOf(Crops.Find(p.Target)!)}{(p.Crops ? string.Empty : " seeds")}",

                // A plan without an end: how many a week it's likely to give, how many it has given, and when it pauses by itself.
                keeps = p.Keeps ? new { weekly = p.Weekly, grown = p.Grown, pots = p.Pots, enough = p.Enough, full = p.Full, ends = p.Ends, until = p.Until, month = p.Month?.From, spentThisMonth = Work.Supplies.Of(p).Spent } : null,
                way = p.Way.ToString(),
                early = p.Early,
                late = p.Late,
                limit = p.Limits?.Gil,
                doneBy = p.Limits?.DoneBy,
                asks = p.Asks is { } asks && p.Limits is { } limits ? limits.Beyond(asks).Select(b => b.ToString()) : null,
                likely = p.Costs,

                // How it fertilises each crop, how many Fish Meals it's still to take, and how many it has given.
                fertilizes = GrowPage.FedWords(p.Strategy.Feeds),
                meals = p.Plantings.Where(l => l.PlantedAt is null).Sum(l => l.Meals * l.Beds.Count),
                fertilized = p.Plantings.Sum(l => l.Fed.Values.Sum()),

                // Who buys its supplies, what its trips paid by Shopping's own records, and what its limit leaves.
                shops = p.Shops,
                buysNow = Work.Supplies.BuysFor(p),

                // Who gathers them, and what's still to be gathered for the next stage.
                gathers = !p.Gathers ? "nobody" : p.GathersForMe ? "Gather & Chill" : "the player",
                gathersNow = Work.Gathering.Lacks(p).Select(l => $"{l.Count} {GardenBooks.Name(l.Item)}"),
                spent = Work.Supplies.Of(p).Spent,
                left = Work.Supplies.Left(p) is < long.MaxValue and var left ? left : (long?)null,
                trips = p.Trips.Select(t => new { at = t.At, gil = t.Gil, bought = t.Bought.Select(b => $"{b.Count} {GardenBooks.Name(b.Item)} for {b.Gil}") }),
                list = Work.Supplies.ListOf(p) is { } list ? new
                {
                    name = list.Name,
                    items = data.Wishlist.Where(w => w.ProjectId == list.Id).Select(w => new { item = GardenBooks.Name(w.ItemId), wanted = w.Quantity, buys = Work.Supplies.Of(p).Lines.FirstOrDefault(l => l.Item == w.ItemId)?.Buys }),
                    kept = data.DecorReservations.Where(r => r.ProjectId == list.Id).Select(r => new { item = GardenBooks.Name(r.ItemId), count = r.Count }),
                } : null,
                crosses = p.Strategy.Crosses.Select(c => new { gives = nameOf(Crops.Find(c.Key)!), one = nameOf(Crops.Find(c.Value.One)!), other = nameOf(Crops.Find(c.Value.Other)!), soil = c.Value.Soil, layout = c.Value.Layout.ToString(), temporary = c.Value.Temporary }),

                // A cross that keeps failing, or a way that has become better, and the ways on from there.
                question = p.Fork is { } fork ? new
                {
                    gives = nameOf(Crops.Find(fork.Gives)!), stops = fork.Stops, seen = fork.Seen, tried = fork.Tried, got = fork.Got, harvests = fork.Harvests, spent = fork.Spent, best = fork.Best?.ToString(),
                    ways = fork.Ways.Select(w => new { way = w.Kind.ToString(), costs = w.Left, works = w.Lacks == 0, early = w.Early, doneBy = w.DoneBy }),
                } : null,
                paused = p.Paused,
                character = p.Character,
                away = p.Away,
                done = p.DoneAt,
                plantings = p.Plantings.Select(a => new { step = a.Step, home = gardens.Homes.Select((h, n) => (h, n)).FirstOrDefault(h => h.h.Id == a.Home).n + 1, patch = a.Patch, gives = nameOf(Crops.Find(a.Gives)!), from = a.From, planted = a.PlantedAt, harvested = a.HarvestedAt, got = a.Got }),
            }),
            records = new QaWorldCorrections(Work, gardens).State(),
            checking = gardens.Homes.Select((h, n) => (h.Garden, At: n + 1)).Where(h => h.Garden is { Checking: true }).Select(h => h.At),
            books = world.Books.Lines.TakeLast(40).Select(l => l.ToString()),

            // What the world's own books find wrong. Once all plans are done, also whether the player got what they wanted.
            wrong = world.Books.Judge(world, QaWorldHands.Who, allDone ? new WorldTerms(Crops.Find(plans[0].Target)!.Item, plans[0].Crops ? plans[0].Wanted : 0, plans.Any(p => p.Keeps) ? null : plans.Sum(p => p.Limits?.Gil ?? 0), SpareAtMost: 4) : null),
        };
    }

    /// <summary>The world goes away, and Gardening goes by the computer's clock again.</summary>
    /// <returns>Whether there was one.</returns>
    public bool End()
    {
        if (world is null)
        {
            return false;
        }

        Work?.Gardener.Stop(world.Now);
        (world, gardens, host, hands, gatherer, Work) = (null, null, null, null, null, null);
        time.PutBack();
        return true;
    }

    private static Dictionary<string, int> Named(IReadOnlyDictionary<uint, int> items) => items.OrderBy(i => i.Key).ToDictionary(i => GardenBooks.Name(i.Key), i => i.Value);

    private static uint? Id(string word) => uint.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    private static int? Number(string word) => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static GardenLuck? LuckOf(string[] parts) => parts switch
    {
        ["average"] => GardenLuck.Average(),
        ["none"] => GardenLuck.None(),
        ["poor", var n] when Number(n) is { } number => GardenLuck.Poor(number),
        ["rolled", var n] when Number(n) is { } number => GardenLuck.Rolled(number),
        ["without", var s, var n] when Id(s) is { } seed && Number(n) is { } number => GardenLuck.Without(seed, number),
        _ => null,
    };

    private string? Start(string words)
    {
        List<WorldHome> built = [];
        var gil = Gil;
        foreach (var home in words.Split('|', StringSplitOptions.TrimEntries))
        {
            List<WorldPatchKind> patches = [];
            foreach (var word in home.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Number(word) is { } money)
                {
                    gil = money;
                }
                else if (Enum.TryParse<WorldPatchKind>(word, ignoreCase: true, out var kind))
                {
                    patches.Add(kind);
                }
                else
                {
                    return $"no patch is called {word}: say round, oblong, deluxe or flowerpot";
                }
            }

            if (patches.Count == 0)
            {
                return "say which patches each home has, as in \"round | oblong deluxe\"";
            }

            built.Add(new WorldHome($"Home {built.Count + 1}", patches));
        }

        if (homes().Count < built.Count)
        {
            return $"EstateKeeper knows {homes().Count} homes, and this world has {built.Count}";
        }

        End();
        world = new GardenWorld(() => time.Now, built, gil);
        world.OpenShops();
        gatherer = new QaWorldGatherer(world);
        Load(keep: false);
        return null;
    }

    private string? Move(string[] parts)
    {
        TimeSpan? by = parts switch
        {
            ["next"] => world!.NextChange - world.Now,
            [[.. var number, 'h']] when Number(number) is { } hours => TimeSpan.FromHours(hours),
            [[.. var number, 'd']] when Number(number) is { } days => TimeSpan.FromDays(days),
            [[.. var number, 'w']] when Number(number) is { } weeks => TimeSpan.FromDays(7 * weeks),
            _ => TimeSpan.Zero,
        };
        if (by is not { } far)
        {
            return "nothing grows, so nothing changes by itself";
        }

        if (far <= TimeSpan.Zero || far > TimeSpan.FromDays(400))
        {
            return "say 24h, 3d, 2w or next";
        }

        time.MoveOn(far);

        // The books note what withered in the meantime.
        foreach (var bed in world!.Beds)
        {
            world.LookAt(bed);
        }

        return null;
    }

    private string? Let(string who, string deed, WorldBed bed, uint? seed)
    {
        var own = who != GardenWorld.Neighbour;
        var reply = deed switch
        {
            "water" => world!.Water(who, bed),
            "harvest" => world!.Harvest(who, bed, intoBags: own).Reply,
            "remove" => world!.Remove(who, bed),
            "plant" when seed is { } known => world!.Plant(who, bed, known, GardenRules.PottingSoil, fromBags: own),
            _ => (WorldReply?)null,
        };
        return reply switch
        {
            null => "say water, harvest, remove or plant with a bed, and the seed to plant",
            WorldReply.Done => null,
            WorldReply.BagsFull => "the bags are full",
            _ => $"the game doesn't do that: {world!.Books.Lines[^1].Note}",
        };
    }

    // The saved data goes through JSON, as it does on the way to the file and back.
    private void Restart()
    {
        Work?.Gardener.Stop(world!.Now);
        Work?.Gathering.LeaveOff();
        foreach (var home in gardens!.Homes)
        {
            home.Garden = Again(home.Garden);
        }

        (data.Crossbreeding, data.Harvests, data.GardenRecords, data.Rounds) = (Again(data.Crossbreeding), Again(data.Harvests), Again(data.GardenRecords), Again(data.Rounds));
        Load(keep: true);

        static T? Again<T>(T? saved)
            where T : class => saved is null ? null : JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(saved));
    }

    private void Load(bool keep)
    {
        gardens = new QaWorldGardens(world!, [.. homes()], keep);
        host = new QaWorldHost(world!, gardens, data, configuration, homes, nameOf, save, shops, gatherer!);
        hands = new QaWorldHands(world!, gardens, data);
        Work = make(host);
        (Work.Gardener.Hands, Work.Gardener.Held) = (hands, world!.Held);
        host.Round = () => Work?.Rounds.Tour?.Phase;
    }

    private Estate? HomeAt(string word) => Number(word) is { } n && n >= 1 && n <= gardens!.Homes.Count ? gardens.Homes[n - 1] : null;

    // A home and a patch by their numbers, as in "1.1".
    private (Estate Home, WorldPatch Patch)? PatchAt(string word) =>
        word.Split('.') is [var home, var patch] && HomeAt(home) is { } at && Number(patch) is { } p && world!.Homes[Number(home)!.Value - 1].Patches.ElementAtOrDefault(p - 1) is { } there ? (at, there) : null;

    // A home, a patch and a bed by their numbers, as in "1.1.3".
    private WorldBed? BedAt(string word) =>
        word.Split('.') is [var home, var patch, var bed] && Number(home) is { } h && Number(patch) is { } p && Number(bed) is { } b
            ? world!.Homes.ElementAtOrDefault(h - 1)?.Patches.ElementAtOrDefault(p - 1)?.Beds.ElementAtOrDefault(b - 1) : null;
}
#endif
