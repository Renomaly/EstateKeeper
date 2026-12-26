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
/// <param name="Each">What one costs. The market board takes a tax on top, as in the game.</param>
/// <param name="Merchant">Whether a merchant sells it, and not other players.</param>
/// <param name="Gathered">Whether botanists or miners can gather it as well.</param>
public sealed record WorldOffer(long Each, bool Merchant = false, bool Gathered = false);

/// <summary>What grows in a bed.</summary>
internal sealed class WorldPlant(WorldCrop crop, uint soil, string planter, uint crossed, DateTimeOffset now)
{
    public WorldCrop Crop => crop;

    public uint Soil => soil;

    public string Planter => planter;

    /// <summary>Gets the seed it gives beside its fruit, or 0. That's settled the moment it's planted.</summary>
    public uint Crossed => crossed;

    public DateTimeOffset PlantedAt { get; } = now;

    public DateTimeOffset WateredAt { get; set; } = now;

    public DateTimeOffset RipeAt { get; set; } = now.AddHours(crop.Grows);

    public DateTimeOffset? FertilizedAt { get; set; }

    public bool Mourned { get; set; }

    // Wilting doesn't stop it from growing. Whatever comes first counts for good.
    public WorldLook At(DateTimeOffset time)
    {
        var wilts = WateredAt.AddHours(crop.Wilts);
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
    public int Number { get; }

    /// <summary>Gets its kind.</summary>
    public WorldPatchKind Kind { get; }

    /// <summary>Gets its beds, in the order of their numbers.</summary>
    public IReadOnlyList<WorldBed> Beds { get; }
}

/// <summary>A home of the pretend world.</summary>
public sealed class WorldHome
{
    /// <summary>Initializes a new instance of the <see cref="WorldHome"/> class.</summary>
    /// <param name="name">What it's called.</param>
    /// <param name="patches">The kinds of its patches.</param>
    public WorldHome(string name, params IReadOnlyList<WorldPatchKind> patches)
    {
        Name = name;
        Patches = [.. patches.Select((kind, n) => new WorldPatch(this, n + 1, kind))];
    }

    /// <summary>Gets what it's called.</summary>
    public string Name { get; }

    /// <summary>Gets its patches.</summary>
    public IReadOnlyList<WorldPatch> Patches { get; }
}

/// <summary>
/// A pretend world with homes, garden patches, bags, a retainer, gil and shops, in which crops grow by the clock it's given
/// (Renomaly, 2026-12-26: DalamudQA has to run whole growing plans). It knows nothing of EstateKeeper: it only does what
/// the game would do when someone tries something, and writes everything down in <see cref="Books"/>.
/// </summary>
public sealed class GardenWorld
{
    /// <summary>Someone else who may use the player's gardens. What they plant is theirs.</summary>
    public const string Neighbour = "a neighbour";

    /// <summary>What the books say about a crop that was pulled out once it had withered.</summary>
    public const string WasWithered = "it had withered";

    private readonly Func<DateTimeOffset> clock;
    private readonly Dictionary<uint, int> bags = [];
    private readonly Dictionary<uint, int> retainer = [];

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

    /// <summary>Gets the player's gil.</summary>
    public long Gil { get; private set; }

    /// <summary>Gets the gil the player began with.</summary>
    public long GilAtFirst { get; }

    /// <summary>Gets the time.</summary>
    public DateTimeOffset Now => clock();

    /// <summary>Gets what's in the player's bags.</summary>
    public IReadOnlyDictionary<uint, int> Bags => bags;

    /// <summary>Gets what their retainer has.</summary>
    public IReadOnlyDictionary<uint, int> Retainer => retainer;

    /// <summary>Gets all of the player's items, wherever they are.</summary>
    public IReadOnlyDictionary<uint, int> Everything => bags.Concat(retainer).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.Sum(i => i.Value));

    /// <summary>Gets all beds.</summary>
    public IEnumerable<WorldBed> Beds => Homes.SelectMany(h => h.Patches).SelectMany(p => p.Beds);

    // The game looks after its crops about once an hour, and nothing changes in between.
    private DateTimeOffset LastLook => Now.AddTicks(-(Now.UtcTicks % TimeSpan.FromMinutes(GardenRules.MinutesBetweenLooks).Ticks));

    /// <summary>Gets when a bed changes next by itself, or null when none does.</summary>
    public DateTimeOffset? NextChange => (from bed in Beds
                                          where bed.Plant is not null
                                          let plant = bed.Plant
                                          let dry = plant.WateredAt.AddHours(plant.Crop.Wilts)
                                          from at in new[] { plant.RipeAt, dry, dry.AddHours(GardenRules.HoursWilting) }
                                          let shows = Shows(at)
                                          where shows > Now && plant.At(at) != plant.At(at.AddTicks(-1))
                                          orderby shows
                                          select (DateTimeOffset?)shows).FirstOrDefault();

    /// <summary>Opens the shops, with about what things cost in North America on 26 December 2026. A merchant has the Krakka Root seeds and the Potting Soil.</summary>
    public void OpenShops()
    {
        foreach (var (item, each) in new (uint, long)[] { (7723, 50), (7731, 60), (13765, 700), (7728, 5), (8572, 1_000), (13767, 60), (7753, 900), (13768, 80), (8183, 95_000), (7750, 60_000), (8171, 24_000), (8170, 8_000), (8167, 9_000), (GardenRules.BestSoil, 2_100), (8166, 120_000) })
        {
            Shops[item] = new WorldOffer(each);
        }

        Shops[8182] = new WorldOffer(3_480, Merchant: true);
        Shops[GardenRules.PottingSoil] = new WorldOffer(40, Merchant: true);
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

        var look = plant.At(LastLook);
        if (look == WorldLook.Withered && !plant.Mourned)
        {
            plant.Mourned = true;
            Write(string.Empty, WorldDeed.Withered, bed, note: $"{plant.Crop.Name}, watered last {plant.WateredAt:d MMM HH:mm}");
        }

        return look;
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
        if (LookAt(bed) != WorldLook.Ripe)
        {
            return (Refuse(who, bed, "nothing there is ripe"), 0, 0);
        }

        var plant = bed.Plant!;
        List<(uint Item, int Count)> gives = [(plant.Crop.Fruit, plant.Crop.Yield), .. plant.Crossed == 0 ? Array.Empty<(uint, int)>() : [(plant.Crossed, 1)]];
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
        return (WorldReply.Done, plant.Crop.Yield, plant.Crossed);
    }

    /// <summary>Pulls a crop out.</summary>
    /// <param name="who">Who does.</param>
    /// <param name="bed">The bed.</param>
    public WorldReply Remove(string who, WorldBed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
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
        if (count <= 0 || gil <= 0 || gil > Gil || !Shops.TryGetValue(item, out var offer) || gil < offer.Each * count)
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

    private WorldReply Refuse(string who, WorldBed? bed, string why)
    {
        Write(who, WorldDeed.Refused, bed, note: why);
        return WorldReply.Refused;
    }

    private void Write(string who, WorldDeed deed, WorldBed? bed, (uint Item, int Count)[]? gave = null, (uint Item, int Count)[]? took = null, long gil = 0, string note = "") =>
        Books.Write(new(Now, who, deed, bed?.ToString() ?? string.Empty, Sum(gave), Sum(took), gil, note));

    private static Dictionary<uint, int> Sum((uint Item, int Count)[]? items) => (items ?? []).GroupBy(i => i.Item).ToDictionary(g => g.Key, g => g.Sum(i => i.Count));
}
