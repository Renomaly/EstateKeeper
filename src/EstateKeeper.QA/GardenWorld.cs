namespace EstateKeeper.QA;

/// <summary>How a bed looks in the pretend world.</summary>
public enum WorldLook
{
    /// <summary>Nothing grows in it.</summary>
    Empty,

    /// <summary>Its crop does well.</summary>
    Well,

    /// <summary>Its crop wilts.</summary>
    Wilting,

    /// <summary>Its crop is ripe, and stays so.</summary>
    Ripe,

    /// <summary>Its crop withered.</summary>
    Withered,
}

/// <summary>What the pretend world says to something a player tries.</summary>
public enum WorldReply
{
    /// <summary>It's done.</summary>
    Done,

    /// <summary>The game doesn't do that: the bed isn't in the state for it, or something for it is missing.</summary>
    Refused,

    /// <summary>There's no room in the player's bags.</summary>
    BagsFull,
}

/// <summary>What a shop of the pretend world has.</summary>
/// <param name="Each">What one costs, or 0 when nobody sells it for gil. The market board takes a tax on top, as in the game.</param>
/// <param name="Merchant">Whether a merchant sells it, and not other players.</param>
/// <param name="Gathered">Whether botanists or miners can gather it as well.</param>
public sealed record WorldOffer(long Each, bool Merchant = false, bool Gathered = false, double SoldADay = 20)
{
    /// <summary>Gets what a shop takes for one instead of gil, such as "15 Allied Seals", or null when none does.</summary>
    public string? Trade { get; init; }
}

/// <summary>What grows in a bed.</summary>
internal sealed class WorldPlant(WorldCrop crop, uint soil, string planter, uint crossed, DateTimeOffset now)
{
    public WorldCrop Crop => crop;

    public uint Soil => soil;

    public int Yield => GardenRules.YieldIn(crop, soil);

    public string Planter => planter;

    /// <summary>Gets the seed it gives beside its fruit, or 0. That's settled the moment it's planted.</summary>
    public uint Crossed => crossed;

    public DateTimeOffset PlantedAt { get; set; } = now;

    public DateTimeOffset WateredAt { get; set; } = now;

    public DateTimeOffset RipeAt { get; set; } = now.AddHours(crop.Grows);

    public DateTimeOffset? FertilizedAt { get; set; }

    public bool Mourned { get; set; }

    // Wilting doesn't stop it from growing. Whatever comes first counts for good.
    public WorldLook At(DateTimeOffset time)
    {
        var wilts = crop.Wilts is { } hours ? WateredAt.AddHours(hours) : DateTimeOffset.MaxValue.AddDays(-9);
        var withers = wilts.AddHours(GardenRules.HoursWilting);
        return RipeAt <= withers && RipeAt <= time ? WorldLook.Ripe
            : withers <= time ? WorldLook.Withered
            : wilts <= time ? WorldLook.Wilting
            : WorldLook.Well;
    }
}

/// <summary>A bed of the pretend world.</summary>
/// <param name="patch">The patch it's in.</param>
/// <param name="number">Its number there, from 1.</param>
public sealed class WorldBed(WorldPatch patch, int number)
{
    /// <summary>Gets the patch it's in.</summary>
    public WorldPatch Patch => patch;

    /// <summary>Gets its number there, from 1.</summary>
    public int Number => number;

    /// <summary>Gets what grows in it, or null.</summary>
    internal WorldPlant? Plant { get; set; }

    /// <summary>Gets the seed of what grows in it, or 0.</summary>
    public uint Seed => Plant?.Crop.Seed ?? 0;

    /// <inheritdoc/>
    public override string ToString() => $"{patch.Home.Name}, patch {patch.Number}, bed {number}";
}

/// <summary>A garden patch of the pretend world.</summary>
public sealed class WorldPatch
{
    /// <summary>Initializes a new instance of the <see cref="WorldPatch"/> class.</summary>
    /// <param name="home">The home it's at.</param>
    /// <param name="number">Its number there, from 1.</param>
    /// <param name="kind">Its kind.</param>
    public WorldPatch(WorldHome home, int number, WorldPatchKind kind)
    {
        (Home, Number, Kind) = (home, number, kind);
        Beds = [.. Enumerable.Range(1, GardenRules.Beds(kind)).Select(n => new WorldBed(this, n))];
    }

    /// <summary>Gets the home it's at.</summary>
    public WorldHome Home { get; }

    /// <summary>Gets its number there, from 1.</summary>
    public int Number { get; internal set; }

    /// <summary>Gets its kind.</summary>
    public WorldPatchKind Kind { get; }

    /// <summary>Gets its beds, in the order of their numbers.</summary>
    public IReadOnlyList<WorldBed> Beds { get; }

    /// <summary>Gets when it was put into the outdoor storeroom, or null while it stands in the yard. Its crops' time stands still there.</summary>
    public DateTimeOffset? StoredAt { get; internal set; }

    /// <summary>Gets a value indicating whether it stands in the house, and not in the yard.</summary>
    public bool Indoors => Kind == WorldPatchKind.Flowerpot;

    /// <inheritdoc/>
    public override string ToString() => $"{Home.Name}, patch {Number}";
}

/// <summary>A home of the pretend world.</summary>
public sealed class WorldHome
{
    /// <summary>Initializes a new instance of the <see cref="WorldHome"/> class.</summary>
    /// <param name="name">What it's called.</param>
    /// <param name="patches">The kinds of its patches. The flowerpots are counted after those in the yard.</param>
    public WorldHome(string name, params IReadOnlyList<WorldPatchKind> patches)
    {
        Name = name;
        Patches = [.. patches.OrderBy(kind => kind == WorldPatchKind.Flowerpot).Select((kind, n) => new WorldPatch(this, n + 1, kind))];
    }

    /// <summary>A new patch stands where another one was. That one is counted after the others in the yard, or not at all when nothing is in it.</summary>
    /// <param name="old">The patch that made way.</param>
    /// <param name="kind">The kind of the new one.</param>
    /// <param name="keep">Whether the old one is still counted.</param>
    internal WorldPatch Swap(WorldPatch old, WorldPatchKind kind, bool keep)
    {
        List<WorldPatch> all = [.. Patches];
        WorldPatch patch = new(this, old.Number, kind);
        all[all.IndexOf(old)] = patch;
        if (keep)
        {
            all.Insert(all.Count(p => !p.Indoors), old);
        }

        for (var n = 0; n < all.Count; n++)
        {
            all[n].Number = n + 1;
        }

        Patches = all;
        return patch;
    }

    /// <summary>Gets what it's called.</summary>
    public string Name { get; }

    /// <summary>Gets its patches.</summary>
    public IReadOnlyList<WorldPatch> Patches { get; private set; }
}

/// <summary>
/// A pretend world with homes, garden patches, bags, a retainer, gil and shops, in which crops grow by the clock it's given
/// (Renomaly, 2026-12-26: DalamudQA has to run whole growing plans). It knows nothing of EstateKeeper: it only does what
/// the game would do when someone tries something, and writes everything down in <see cref="Books"/>.
/// </summary>
public sealed class GardenWorld
{
    // What seeds, crops and soils cost, by item.
    private static readonly (uint Item, long Each)[] Prices =
    [
        (7715, 1), (4785, 86), (7716, 1), (4777, 150), (7717, 55), (4778, 67), (7718, 190), (4782, 170), (7719, 20),
        (4804, 170), (7720, 90), (4787, 400), (7721, 4), (4821, 110), (7722, 150), (4788, 140), (7723, 50), (4789, 45),
        (7724, 54), (6148, 31), (7725, 2), (4809, 40), (7726, 13), (4808, 3_100), (7727, 66), (4810, 97), (7728, 5),
        (4811, 230), (7729, 36), (4812, 150), (7730, 600), (4814, 72), (7731, 60), (6146, 100), (7732, 130), (4815, 100),
        (7733, 2_000), (6147, 54), (7734, 750), (4816, 180), (7735, 5), (4829, 340), (7736, 1), (5539, 470), (7737, 50),
        (4830, 460), (7738, 500), (4835, 600), (7739, 5), (4836, 180), (7740, 210), (5542, 79), (7741, 200), (5346, 210),
        (7742, 5_000), (4837, 76), (7743, 1_100), (5543, 36), (7744, 1_900), (4842, 110), (7745, 59_000), (7768, 38), (7746, 7_500),
        (7769, 360), (7747, 27_000), (7770, 320), (7748, 4_000), (7602, 1), (7749, 1_400), (7603, 44), (7750, 60_000), (7604, 20),
        (7751, 510), (7592, 150), (7752, 290), (7593, 130), (7753, 900), (7591, 69), (7754, 68_000), (7773, 500), (7755, 45_000),
        (7774, 10_000), (7756, 28_000), (7775, 10_000), (7757, 28_000), (7776, 520), (8169, 72_000), (7894, 160), (8170, 8_000), (7895, 560),
        (8171, 24_000), (7897, 600), (8172, 59_000), (7898, 140), (8173, 60_000), (7900, 440), (8165, 230), (8183, 95_000), (8166, 120_000),
        (8184, 8_500), (8192, 3_700), (8185, 59_000), (8193, 4_500), (8186, 29_000), (8194, 3_000), (8187, 49_000), (8195, 90), (8188, 110_000),
        (8196, 13_000), (8167, 9_000), (8023, 11), (8572, 1_000), (4868, 170), (13765, 700), (12896, 37), (13766, 1_000), (12884, 440),
        (13767, 60), (12877, 400), (13768, 80), (12882, 300), (13755, 18_000), (13754, 450), (20792, 1_100), (20791, 1_300), (20794, 33_000),
        (20793, 260), (30364, 380), (30873, 90), (7761, 150), (7762, 500), (7763, 1_400), (7764, 200), (7765, 220), (GardenRules.BestSoil, 2_100),
    ];

    /// <summary>Someone else who may use the player's gardens. What they plant is theirs.</summary>
    public const string Neighbour = "a neighbour";

    /// <summary>What the books say about a crop that was pulled out once it had withered.</summary>
    public const string WasWithered = "it had withered";

    private readonly Func<DateTimeOffset> clock;

    // What each of the player's characters has: bags, retainer and gil.
    private readonly Dictionary<int, (Dictionary<uint, int> Bags, Dictionary<uint, int> Retainer, long Gil)> others = [];
    private Dictionary<uint, int> bags = [];
    private Dictionary<uint, int> retainer = [];

    /// <summary>Initializes a new instance of the <see cref="GardenWorld"/> class.</summary>
    /// <param name="clock">The time.</param>
    /// <param name="homes">The homes.</param>
    /// <param name="gil">The player's gil.</param>
    public GardenWorld(Func<DateTimeOffset> clock, IReadOnlyList<WorldHome> homes, long gil)
    {
        (this.clock, Homes, Gil, GilAtFirst) = (clock, homes, gil, gil);
    }

    /// <summary>Gets the homes.</summary>
    public IReadOnlyList<WorldHome> Homes { get; }

    /// <summary>Gets its books.</summary>
    public GardenBooks Books { get; } = new();

    /// <summary>Gets what the shops have. Nobody sells anything else.</summary>
    public Dictionary<uint, WorldOffer> Shops { get; } = [];

    /// <summary>Gets or sets how the crosses turn out.</summary>
    public GardenLuck Luck { get; set; } = GardenLuck.Average();

    /// <summary>Gets or sets how many more kinds of items there's room for in the player's bags.</summary>
    public int Room { get; set; } = 50;

    /// <summary>Gets the character the player is there with, or 0 while nobody is logged in.</summary>
    public int Character { get; private set; } = 1;

    /// <summary>Gets their gil.</summary>
    public long Gil { get; private set; }

    /// <summary>Gets the gil of all of the player's characters.</summary>
    public long AllGil => Gil + others.Values.Sum(o => o.Gil);

    /// <summary>Gets the gil they began with.</summary>
    public long GilAtFirst { get; private set; }

    /// <summary>Gets the time.</summary>
    public DateTimeOffset Now => clock();

    /// <summary>Gets what's in the player's bags.</summary>
    public IReadOnlyDictionary<uint, int> Bags => bags;

    /// <summary>Gets what their retainer has.</summary>
    public IReadOnlyDictionary<uint, int> Retainer => retainer;

    /// <summary>Gets all of the player's items, wherever they are.</summary>
    public IReadOnlyDictionary<uint, int> Everything => others.Values.SelectMany(o => o.Bags.Concat(o.Retainer)).Concat(bags).Concat(retainer).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.Sum(i => i.Value));

    /// <summary>Gets all beds.</summary>
    public IEnumerable<WorldBed> Beds => Homes.SelectMany(h => h.Patches).SelectMany(p => p.Beds);

    // The game looks after its crops about once an hour, and nothing changes in between.
    private DateTimeOffset LastLook => Now.AddTicks(-(Now.UtcTicks % TimeSpan.FromMinutes(GardenRules.MinutesBetweenLooks).Ticks));

    /// <summary>Gets when a bed changes next by itself, or null when none does.</summary>
    public DateTimeOffset? NextChange => (from bed in Beds
                                          where bed.Plant is not null && bed.Patch.StoredAt is null
                                          let plant = bed.Plant
                                          let dry = plant.Crop.Wilts is { } hours ? plant.WateredAt.AddHours(hours) : plant.RipeAt
                                          from at in plant.Crop.Wilts is null ? [plant.RipeAt] : new[] { plant.RipeAt, dry, dry.AddHours(GardenRules.HoursWilting) }
                                          let shows = Shows(at)
                                          where shows > Now && plant.At(at) != plant.At(at.AddTicks(-1))
                                          orderby shows
                                          select (DateTimeOffset?)shows).FirstOrDefault();

    /// <summary>Opens the shops, with about what things cost in North America on 26 December 2026. A merchant has the Krakka Root seeds and the Potting Soil.</summary>
    public void OpenShops()
    {
        foreach (var (item, each) in Prices)
        {
            // Botanists and miners gather the same seeds and soils as in the game.
            Shops[item] = new WorldOffer(each, Gathered: item is (>= 7715 and <= 7744) or (>= 7758 and <= 7766) or 13765 or 13767 or 13768);
        }

        // Botanists gather what grows into shards. What those cost here is made up: the game's prices jump about too much.
        for (var seed = 15865u; seed <= 15870; seed++)
        {
            (Shops[seed], Shops[seed - 15863]) = (new WorldOffer(250, Gathered: true), new WorldOffer(60));
        }

        // Nobody sells the seeds of the seven crops for Allied Seals.
        for (var seed = 8174u; seed <= 8180; seed++)
        {
            (Shops[seed], Shops[seed - 17]) = (new WorldOffer(0) { Trade = "15 Allied Seals" }, new WorldOffer(1_200));
        }

        (Shops[15855], Shops[15857]) = (new WorldOffer(0) { Trade = "500 company seals" }, new WorldOffer(3_000));
        (Shops[15856], Shops[15858]) = (new WorldOffer(11_000) { Trade = "500 company seals" }, new WorldOffer(16_000));
        (Shops[17547], Shops[17548]) = (new WorldOffer(527, Merchant: true), new WorldOffer(900));
        Shops[30364] = new WorldOffer(300, Merchant: true);
        Shops[8182] = new WorldOffer(3_480, Merchant: true);
        Shops[GardenRules.PottingSoil] = new WorldOffer(40, Merchant: true);
        Shops[GardenRules.FishMeal] = new WorldOffer(21, Merchant: true);
    }

    /// <summary>The player logs out, or in with one of their characters. Each has their own bags, retainer and gil.</summary>
    /// <param name="character">Its number, or 0 for nobody.</param>
    /// <param name="gil">What a character has who wasn't there before.</param>
    public void LogIn(int character, long gil = 0)
    {
        if (character == Character)
        {
            return;
        }

        if (Character != 0)
        {
            others[Character] = (bags, retainer, Gil);
        }

        if (!others.Remove(character, out var own))
        {
            own = ([], [], character == 0 ? 0 : gil);
            GilAtFirst += own.Gil;
        }

        (Character, bags, retainer, Gil) = (character, own.Bags, own.Retainer, own.Gil);
        Write(string.Empty, WorldDeed.LoggedIn, null, note: character == 0 ? "nobody" : $"character {character}");
    }

    /// <summary>Gives the player something to begin with.</summary>
    /// <param name="item">The item.</param>
    /// <param name="count">How many.</param>
    /// <param name="withRetainer">Whether their retainer has it.</param>
    public void Give(uint item, int count, bool withRetainer = false)
    {
        Put(withRetainer ? retainer : bags, item, count);
        Write(string.Empty, WorldDeed.Had, null, gave: [(item, count)], note: withRetainer ? "with the retainer" : string.Empty);
    }

    /// <summary>Has something grow in a bed since a while ago, as if it had been watered in time ever since.</summary>
    /// <param name="bed">The bed.</param>
    /// <param name="seed">Its seed.</param>
    /// <param name="hours">How many hours ago it was planted.</param>
    /// <param name="who">Who planted it.</param>
    public void Grow(WorldBed bed, uint seed, double hours, string who)
    {
        ArgumentNullException.ThrowIfNull(bed);
        var crop = GardenRules.Of(seed) ?? throw new ArgumentException($"this world has no seed {seed}", nameof(seed));
        bed.Plant = new(crop, GardenRules.PottingSoil, who, 0, Now.AddHours(-hours)) { WateredAt = Now };
    }

    /// <summary>Gets how many of an item are in the player's bags.</summary>
    /// <param name="item">The item.</param>
    public int Held(uint item) => bags.GetValueOrDefault(item);

    /// <summary>Gets how a bed looks.</summary>
    /// <param name="bed">The bed.</param>
    public WorldLook LookAt(WorldBed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.Plant is not { } plant)
        {
            return WorldLook.Empty;
        }

        var look = plant.At(bed.Patch.StoredAt is { } stored && stored < LastLook ? stored : LastLook);
        if (look == WorldLook.Withered && !plant.Mourned)
        {
            plant.Mourned = true;
            Write(string.Empty, WorldDeed.Withered, bed, note: $"{plant.Crop.Name}, watered last {plant.WateredAt:d MMM HH:mm}");
        }

        return look;
    }

    /// <summary>Someone puts a patch into the outdoor storeroom.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="patch">The patch.</param>
    public WorldReply Store(string who, WorldPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.StoredAt is not null || patch.Indoors)
        {
            return Refuse(who, patch.Beds[0], patch.Indoors ? "a flowerpot doesn't go into the outdoor storeroom" : "it's in the storeroom already");
        }

        patch.StoredAt = Now;
        Write(who, WorldDeed.Stored, patch.Beds[0]);
        return WorldReply.Done;
    }

    /// <summary>Someone stores a patch and places another one from the player's bags in its stead.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="old">The patch that makes way.</param>
    /// <param name="item">The new one, as an item in the bags.</param>
    /// <param name="kind">Its kind.</param>
    public WorldReply Swap(string who, WorldPatch old, uint item, WorldPatchKind kind)
    {
        ArgumentNullException.ThrowIfNull(old);
        if (Held(item) == 0)
        {
            return Refuse(who, old.Beds[0], $"no {GardenBooks.Name(item)} in the bags");
        }

        var grows = old.Beds.Any(b => LookAt(b) is not (WorldLook.Empty or WorldLook.Withered));
        if (Store(who, old) is var reply && reply != WorldReply.Done)
        {
            return reply;
        }

        Take(item);
        Write(who, WorldDeed.PutBack, old.Home.Swap(old, kind, grows).Beds[0], took: [(item, 1)]);
        return WorldReply.Done;
    }

    /// <summary>Someone puts a stored patch back into the yard, with its crops as they were.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="patch">The patch.</param>
    public WorldReply PutBack(string who, WorldPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.StoredAt is not { } stored)
        {
            return Refuse(who, patch.Beds[0], "it stands in the yard");
        }

        var by = Now - stored;
        foreach (var plant in patch.Beds.Select(b => b.Plant).OfType<WorldPlant>())
        {
            (plant.PlantedAt, plant.WateredAt, plant.RipeAt, plant.FertilizedAt) = (plant.PlantedAt + by, plant.WateredAt + by, plant.RipeAt + by, plant.FertilizedAt + by);
        }

        patch.StoredAt = null;
        Write(who, WorldDeed.PutBack, patch.Beds[0]);
        return WorldReply.Done;
    }

    /// <summary>Plants a seed.</summary>
    /// <param name="who">Who does. Only the player's own come out of their bags.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="seed">The seed.</param>
    /// <param name="soil">The soil.</param>
    /// <param name="fromBags">Whether the seed and the soil come out of the player's bags.</param>
    public WorldReply Plant(string who, WorldBed bed, uint seed, uint soil, bool fromBags = true)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.Patch.StoredAt is not null)
        {
            return Away(who, bed);
        }

        if (LookAt(bed) != WorldLook.Empty)
        {
            return Refuse(who, bed, $"{bed.Plant!.Crop.Name} grows there already");
        }

        if (GardenRules.Of(seed) is not { } crop)
        {
            return Refuse(who, bed, $"this world has no seed {seed}");
        }

        if (fromBags && (Held(seed) == 0 || Held(soil) == 0))
        {
            return Refuse(who, bed, $"no {(Held(seed) == 0 ? $"{crop.Name} seed" : "soil")} in the bags");
        }

        // The first neighbour that something comes of decides, and the others don't count.
        var (crossed, beside) = (0u, string.Empty);
        foreach (var next in GardenRules.Beside(bed.Patch.Kind, bed.Number).Select(n => bed.Patch.Beds[n - 1]).Where(n => LookAt(n) is not (WorldLook.Empty or WorldLook.Withered)))
        {
            if (GardenRules.Cross(seed, next.Seed) is not { } gives)
            {
                return Refuse(who, bed, $"this world doesn't know what {crop.Name} beside {next.Plant!.Crop.Name} gives");
            }

            if (gives.Count > 0)
            {
                beside = $"beside {next.Plant!.Crop.Name}";
                crossed = Luck.Decide($"{crop.Name} {beside} in {soil}", GardenRules.TakeIn100(soil), gives);
                break;
            }
        }

        if (fromBags)
        {
            Take(seed);
            Take(soil);
        }

        bed.Plant = new(crop, soil, who, crossed, Now);
        Write(who, WorldDeed.Planted, bed, took: fromBags ? [(seed, 1), (soil, 1)] : [], note: $"{crop.Name}{(beside.Length > 0 ? $" {beside}" : string.Empty)}");
        return WorldReply.Done;
    }

    /// <summary>Waters a crop.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="bed">The bed.</param>
    public WorldReply Water(string who, WorldBed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.Patch.StoredAt is not null)
        {
            return Away(who, bed);
        }

        if (LookAt(bed) is WorldLook.Empty or WorldLook.Withered)
        {
            return Refuse(who, bed, "nothing there can be watered");
        }

        bed.Plant!.WateredAt = LookAt(bed) == WorldLook.Ripe ? bed.Plant.WateredAt : Now;
        Write(who, WorldDeed.Watered, bed);
        return WorldReply.Done;
    }

    /// <summary>Fertilizes a crop: a hundredth of the time that's left is gone.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="bed">The bed.</param>
    public WorldReply Fertilize(string who, WorldBed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.Patch.StoredAt is not null)
        {
            return Away(who, bed);
        }

        if (LookAt(bed) is not (WorldLook.Well or WorldLook.Wilting) || Held(GardenRules.FishMeal) == 0 || Now - bed.Plant!.FertilizedAt < TimeSpan.FromHours(1))
        {
            return Refuse(who, bed, "it can't be fertilized now");
        }

        Take(GardenRules.FishMeal);
        var plant = bed.Plant;
        (plant.FertilizedAt, plant.RipeAt) = (Now, plant.RipeAt > Now ? plant.RipeAt - ((plant.RipeAt - Now) / 100) : plant.RipeAt);
        Write(who, WorldDeed.Fertilized, bed, took: [(GardenRules.FishMeal, 1)]);
        return WorldReply.Done;
    }

    /// <summary>Harvests a crop: it gives its fruit, and the seed it was crossed to.</summary>
    /// <param name="who">Who does. What someone else harvests is theirs.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="intoBags">Whether it goes into the player's bags.</param>
    /// <returns>What the game says, how many fruit there were, and the seed or 0.</returns>
    public (WorldReply Reply, int Fruit, uint Seed) Harvest(string who, WorldBed bed, bool intoBags = true)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.Patch.StoredAt is not null)
        {
            return (Away(who, bed), 0, 0);
        }

        if (LookAt(bed) != WorldLook.Ripe)
        {
            return (Refuse(who, bed, "nothing there is ripe"), 0, 0);
        }

        var plant = bed.Plant!;
        List<(uint Item, int Count)> gives = [(plant.Crop.Fruit, plant.Yield), .. plant.Crossed == 0 ? Array.Empty<(uint, int)>() : [(plant.Crossed, 1)]];
        if (intoBags && gives.Count(g => !bags.ContainsKey(g.Item)) > Room)
        {
            return (WorldReply.BagsFull, 0, 0);
        }

        if (intoBags)
        {
            gives.ForEach(g => Put(bags, g.Item, g.Count));
        }

        bed.Plant = null;
        Write(who, WorldDeed.Harvested, bed, gave: intoBags ? [.. gives] : [], note: plant.Planter == Neighbour && who != Neighbour ? $"{plant.Crop.Name} of {Neighbour}" : string.Empty);
        return (WorldReply.Done, plant.Yield, plant.Crossed);
    }

    /// <summary>Pulls a crop out.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="bed">The bed.</param>
    public WorldReply Remove(string who, WorldBed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (bed.Patch.StoredAt is not null)
        {
            return Away(who, bed);
        }

        var look = LookAt(bed);
        if (look == WorldLook.Empty)
        {
            return Refuse(who, bed, "nothing grows there");
        }

        Write(who, WorldDeed.Removed, bed, note: look == WorldLook.Withered ? WasWithered : bed.Plant!.Crop.Name);
        bed.Plant = null;
        return WorldReply.Done;
    }

    /// <summary>The player bought something.</summary>
    /// <param name="who">Who did it for them.</param>
    /// <param name="item">The item.</param>
    /// <param name="count">How many.</param>
    /// <param name="gil">What it cost in all, with tax.</param>
    public WorldReply Buy(string who, uint item, int count, long gil)
    {
        if (count <= 0 || gil <= 0 || gil > Gil || !Shops.TryGetValue(item, out var offer) || offer.Each == 0 || gil < offer.Each * count)
        {
            return Refuse(who, null, $"{count} of item {item} for {gil} gil");
        }

        if (!bags.ContainsKey(item) && Room == 0)
        {
            return WorldReply.BagsFull;
        }

        Gil -= gil;
        Put(bags, item, count);
        Write(who, WorldDeed.Bought, null, gave: [(item, count)], gil: gil);
        return WorldReply.Done;
    }

    /// <summary>The player gathered something.</summary>
    /// <param name="who">Who did it for them.</param>
    /// <param name="item">The item.</param>
    /// <param name="count">How many.</param>
    public WorldReply Gather(string who, uint item, int count)
    {
        if (count <= 0 || !Shops.TryGetValue(item, out var offer) || !offer.Gathered)
        {
            return Refuse(who, null, $"nobody gathers item {item}");
        }

        Put(bags, item, count);
        Write(who, WorldDeed.Gathered, null, gave: [(item, count)]);
        return WorldReply.Done;
    }

    /// <summary>The player traded something else than gil for an item.</summary>
    /// <param name="who">Who did it for them.</param>
    /// <param name="item">The item.</param>
    /// <param name="count">How many.</param>
    public WorldReply Trade(string who, uint item, int count)
    {
        if (count <= 0 || !Shops.TryGetValue(item, out var offer) || offer.Trade is null)
        {
            return Refuse(who, null, $"nobody trades item {item}");
        }

        Put(bags, item, count);
        Write(who, WorldDeed.Traded, null, gave: [(item, count)], note: $"for {offer.Trade} each");
        return WorldReply.Done;
    }

    /// <summary>The player uses something up, sells it or gives it away, as they do with what they grew.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="item">The item.</param>
    /// <param name="count">How many.</param>
    public WorldReply Use(string who, uint item, int count)
    {
        if (count <= 0 || bags.GetValueOrDefault(item) < count)
        {
            return Refuse(who, null, $"there aren't {count} of item {item} in the bags");
        }

        for (var n = 0; n < count; n++)
        {
            Take(item);
        }

        Write(who, WorldDeed.Used, null, took: [(item, count)]);
        return WorldReply.Done;
    }

    /// <summary>The player takes everything their retainer has.</summary>
    public void Fetch()
    {
        foreach (var (item, count) in retainer)
        {
            Put(bags, item, count);
        }

        retainer.Clear();
    }

    // When a change shows: at the game's next look.
    private static DateTimeOffset Shows(DateTimeOffset at)
    {
        var every = TimeSpan.FromMinutes(GardenRules.MinutesBetweenLooks).Ticks;
        return at.AddTicks((every - (at.UtcTicks % every)) % every);
    }

    private void Put(Dictionary<uint, int> into, uint item, int count)
    {
        if (into == bags && !bags.ContainsKey(item))
        {
            Room--;
        }

        into[item] = into.GetValueOrDefault(item) + count;
    }

    private void Take(uint item)
    {
        if (--bags[item] == 0)
        {
            bags.Remove(item);
            Room++;
        }
    }

    private WorldReply Away(string who, WorldBed bed) => Refuse(who, bed, "the patch is in the storeroom");

    private WorldReply Refuse(string who, WorldBed? bed, string why)
    {
        Write(who, WorldDeed.Refused, bed, note: why);
        return WorldReply.Refused;
    }

    private void Write(string who, WorldDeed deed, WorldBed? bed, (uint Item, int Count)[]? gave = null, (uint Item, int Count)[]? took = null, long gil = 0, string note = "") =>
        Books.Write(new(Now, who, deed, bed?.ToString() ?? string.Empty, Sum(gave), Sum(took), gil, note));

    private static Dictionary<uint, int> Sum((uint Item, int Count)[]? items) => (items ?? []).GroupBy(i => i.Item).ToDictionary(g => g.Key, g => g.Sum(i => i.Count));
}
