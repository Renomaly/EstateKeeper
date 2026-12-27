using System.Globalization;

namespace EstateKeeper.QA;

/// <summary>What the pretend world's crops are planted in.</summary>
public enum WorldPatchKind
{
    /// <summary>Two by two beds.</summary>
    Round,

    /// <summary>Two rows of three.</summary>
    Oblong,

    /// <summary>Three by three without the one in the middle.</summary>
    Deluxe,

    /// <summary>A flowerpot in the house, with one bed.</summary>
    Flowerpot,
}

/// <summary>The family a crop belongs to, which decides what comes of crossing it.</summary>
public enum WorldFamily
{
    /// <summary>Vegetables.</summary>
    Vegetable,

    /// <summary>Herbs, teas and nuts.</summary>
    Herb,

    /// <summary>Fruit.</summary>
    Fruit,

    /// <summary>What chocobos eat.</summary>
    Chocobo,

    /// <summary>The shrubs that give shards.</summary>
    Shard,
}

/// <summary>A crop, as the pretend world grows it.</summary>
/// <param name="Seed">The item it's planted from.</param>
/// <param name="Name">What it's called.</param>
/// <param name="Fruit">The item it gives.</param>
/// <param name="Grows">How many hours it grows.</param>
/// <param name="Wilts">How many hours after its last watering it starts to wilt, or null when it's ripe before it could.</param>
/// <param name="Yields">How many of its fruit one bed gives, in plain soil and in the Shroud's topsoils from grade 1 to 3.</param>
/// <param name="Family">Its family.</param>
/// <param name="Rank">How rare it is. The game adds up the ranks of two crops that cross.</param>
public sealed record WorldCrop(uint Seed, string Name, uint Fruit, int Grows, int? Wilts, int[] Yields, WorldFamily Family, int Rank);

/// <summary>
/// The game's rules for gardens, written down a second time by hand on 26 December 2026. How crops grow is from FFXIV
/// Gardening (www.ffxivgardening.com). What comes of crossing them is worked out from their families and ranks, as the
/// game does it: that's from its official guide of 2016, passed on at cer.mods.jp/ff14/tane.html. EstateKeeper's planner
/// has a list of pairs instead, which players found out one by one. If both came from the same code, a mistake in it would
/// look right to every test, so nothing here may use the planner's (a test checks that), and the planner can't see these.
/// </summary>
public static class GardenRules
{
    /// <summary>Potting Soil: nothing takes beside another crop any oftener in it.</summary>
    public const uint PottingSoil = 16026;

    /// <summary>Grade 3 Thanalan Topsoil.</summary>
    public const uint BestSoil = 7766;

    /// <summary>Fish Meal.</summary>
    public const uint FishMeal = 7767;

    /// <summary>How long a wilting crop lives.</summary>
    public const int HoursWilting = 24;

    /// <summary>About how often the game looks after its crops, in minutes. A crop that's ripe shows only then.</summary>
    public const int MinutesBetweenLooks = 63;

    // Seed, name, fruit, hours it grows, hours until it wilts, fruit from a bed in plain soil and in the Shroud's topsoils from
    // grade 1 to 3, family and rank.
    private static readonly WorldCrop[] Known =
    [
        new(7715, "Paprika", 4785, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 4),
        new(7716, "Wild Onion", 4777, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 2),
        new(7717, "Coerthan Carrot", 4778, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 4),
        new(7718, "La Noscean Lettuce", 4782, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 2),
        new(7719, "Cinderfoot Olive", 4804, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 2),
        new(7720, "Popoto Set", 4787, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 6),
        new(7721, "Millioncorn", 4821, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 8),
        new(7722, "Wizard Eggplant", 4788, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 10),
        new(7723, "Midland Cabbage", 4789, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 12),
        new(7724, "Dzemael Tomato", 6148, 120, 48, [12, 15, 18, 24], WorldFamily.Vegetable, 14),
        new(7725, "La Noscean Orange", 4809, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 2),
        new(7726, "Lowland Grapes", 4808, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 2),
        new(7727, "Faerie Apple", 4810, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 2),
        new(7728, "Sun Lemon", 4811, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 4),
        new(7729, "Pixie Plum", 4812, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 4),
        new(7730, "Blood Currant", 4814, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 6),
        new(7731, "Mirror Apple", 6146, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 6),
        new(7732, "Rolanberry", 4815, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 8),
        new(7733, "Honey Lemon", 6147, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 10),
        new(7734, "Prickly Pineapple", 4816, 120, 48, [12, 15, 18, 24], WorldFamily.Fruit, 12),
        new(7735, "Garlean Garlic", 4829, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 2),
        new(7736, "Lavender", 5539, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 2),
        new(7737, "Black Pepper", 4830, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 2),
        new(7738, "Ala Mhigan Mustard", 4835, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 4),
        new(7739, "Pearl Ginger", 4836, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 4),
        new(7740, "Chamomile", 5542, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 6),
        new(7741, "Linseed", 5346, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 8),
        new(7742, "Midland Basil", 4837, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 10),
        new(7743, "Mandrake", 5543, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 12),
        new(7744, "Almond", 4842, 120, 48, [12, 15, 18, 24], WorldFamily.Herb, 14),
        new(7745, "Halone Gerbera", 7768, 144, 36, [1, 1, 1, 1], WorldFamily.Herb, 18),
        new(7746, "Azeyma Rose", 7769, 144, 36, [1, 1, 1, 1], WorldFamily.Herb, 12),
        new(7747, "Nymeia Lily", 7770, 144, 36, [1, 1, 1, 1], WorldFamily.Herb, 18),
        new(7748, "Star Anise", 7602, 144, 36, [5, 6, 7, 10], WorldFamily.Herb, 16),
        new(7749, "Dalamud Popoto Set", 7603, 144, 36, [5, 6, 7, 10], WorldFamily.Vegetable, 16),
        new(7750, "Royal Kukuru Bean", 7604, 144, 36, [5, 6, 7, 10], WorldFamily.Fruit, 18),
        new(7751, "Apricot", 7592, 144, 36, [5, 6, 7, 10], WorldFamily.Fruit, 14),
        new(7752, "La Noscean Leek", 7593, 144, 36, [5, 6, 7, 10], WorldFamily.Vegetable, 14),
        new(7753, "Shroud Tea Leaves", 7591, 144, 36, [5, 6, 7, 10], WorldFamily.Herb, 14),
        new(7754, "Umbrella Fig", 7773, 168, 24, [1, 1, 1, 1], WorldFamily.Fruit, 18),
        new(7755, "Jute", 7774, 168, 24, [1, 1, 1, 1], WorldFamily.Herb, 18),
        new(7756, "Glazenut", 7775, 168, 24, [1, 1, 1, 1], WorldFamily.Fruit, 18),
        new(7757, "Broombush", 7776, 168, 24, [1, 1, 1, 1], WorldFamily.Herb, 18),
        new(8169, "Curiel Root", 7894, 120, 48, [9, 11, 13, 18], WorldFamily.Chocobo, 10),
        new(8170, "Sylkis Bud", 7895, 120, 48, [9, 11, 13, 18], WorldFamily.Chocobo, 10),
        new(8171, "Mimett Gourd", 7897, 120, 48, [9, 11, 13, 18], WorldFamily.Chocobo, 10),
        new(8172, "Tantalplant", 7898, 120, 48, [9, 11, 13, 18], WorldFamily.Chocobo, 10),
        new(8173, "Pahsana Fruit", 7900, 120, 48, [9, 11, 13, 18], WorldFamily.Chocobo, 10),
        new(8182, "Krakka Root", 8165, 72, 24, [9, 11, 13, 18], WorldFamily.Chocobo, 2),
        new(8183, "Thavnairian Onion", 8166, 240, 24, [1, 1, 1, 1], WorldFamily.Chocobo, 2),
        new(8184, "Onion Prince", 8192, 168, 24, [1, 1, 1, 1], WorldFamily.Herb, 16),
        new(8185, "Eggplant Knight", 8193, 168, 24, [1, 1, 1, 1], WorldFamily.Herb, 16),
        new(8186, "Garlic Jester", 8194, 168, 24, [1, 1, 1, 1], WorldFamily.Herb, 16),
        new(8187, "Tomato King", 8195, 168, 24, [1, 1, 1, 1], WorldFamily.Herb, 16),
        new(8188, "Mandragora Queen", 8196, 168, 24, [1, 1, 1, 1], WorldFamily.Herb, 16),
        new(8167, "Pearl Roselle", 8023, 144, 36, [1, 1, 1, 1], WorldFamily.Herb, 18),
        new(8572, "Gysahl Greens", 4868, 72, 24, [12, 15, 18, 24], WorldFamily.Chocobo, 2),
        new(8174, "Xelphatol Apple", 8157, 48, null, [18, 23, 27, 36], WorldFamily.Chocobo, 2),
        new(8175, "Doman Plum", 8158, 48, null, [18, 23, 27, 36], WorldFamily.Chocobo, 2),
        new(8176, "Mamook Pear", 8159, 48, null, [18, 23, 27, 36], WorldFamily.Chocobo, 2),
        new(8177, "Valfruit", 8160, 48, null, [18, 23, 27, 36], WorldFamily.Chocobo, 2),
        new(8178, "O'Ghomoro Berries", 8161, 48, null, [18, 23, 27, 36], WorldFamily.Chocobo, 2),
        new(8179, "Cieldalaes Pineapple", 8162, 48, null, [18, 23, 27, 36], WorldFamily.Chocobo, 2),
        new(8180, "Han Lemon", 8163, 48, null, [1, 1, 1, 2], WorldFamily.Chocobo, 2),
        new(13765, "Old World Fig", 12896, 120, 48, [3, 3, 4, 6], WorldFamily.Fruit, 20),
        new(13766, "Chive", 12884, 120, 48, [2, 2, 3, 4], WorldFamily.Vegetable, 14),
        new(13767, "Pearl Sprouts", 12877, 120, 48, [3, 3, 4, 6], WorldFamily.Vegetable, 14),
        new(13768, "Coerthan Tea Leaves", 12882, 120, 48, [3, 3, 4, 6], WorldFamily.Herb, 14),
        new(13755, "Blood Pepper", 13754, 168, 24, [1, 1, 1, 1], WorldFamily.Vegetable, 18),
        new(15865, "Fire Shard", 2, 18, null, [50, 65, 75, 100], WorldFamily.Shard, 0),
        new(15866, "Ice Shard", 3, 18, null, [50, 65, 75, 100], WorldFamily.Shard, 0),
        new(15867, "Wind Shard", 4, 18, null, [50, 65, 75, 100], WorldFamily.Shard, 0),
        new(15868, "Earth Shard", 5, 18, null, [50, 65, 75, 100], WorldFamily.Shard, 0),
        new(15869, "Lightning Shard", 6, 18, null, [50, 65, 75, 100], WorldFamily.Shard, 0),
        new(15870, "Water Shard", 7, 18, null, [50, 65, 75, 100], WorldFamily.Shard, 0),
        new(15855, "Althyk Lavender", 15857, 22, null, [2, 2, 3, 3], WorldFamily.Herb, 2),
        new(15856, "Voidrake", 15858, 12, null, [2, 2, 3, 3], WorldFamily.Herb, 2),
        new(17547, "Cloud Acorn", 17548, 24, null, [5, 6, 7, 10], WorldFamily.Fruit, 2),
        new(20792, "Cloudsbreath", 20791, 120, 48, [1, 1, 1, 2], WorldFamily.Herb, 14),
        new(20794, "Royal Fern", 20793, 120, 24, [1, 1, 1, 2], WorldFamily.Vegetable, 18),
        new(30364, "Allagan Melon", 30873, 168, 24, [1, 1, 1, 1], WorldFamily.Vegetable, 2),
    ];

    // Pairs that give a seed of their own.
    private static readonly (uint One, uint Other, uint Gives)[] Own = [(7740, 7746, 7745), (7743, 7747, 8188), (7756, 13766, 13755), (7724, 13768, 20792), (13765, 13755, 20794)];

    // What a family has for a sum of ranks, from the sum in front of a seed up to the next one. "-" is nothing.
    private static readonly Dictionary<WorldFamily, string> Sums = new()
    {
        [WorldFamily.Vegetable] = "0 -, 4 Coerthan Carrot, 6 Paprika, 8 Popoto Set, 10 Wizard Eggplant, 13 Midland Cabbage, 16 Dzemael Tomato, 17 La Noscean Leek, 18 Dzemael Tomato, 20 La Noscean Leek, 24 Dalamud Popoto Set, 28 -, 30 Chive, 31 -, 36 Dzemael Tomato",
        [WorldFamily.Herb] = "0 -, 4 Ala Mhigan Mustard, 6 Pearl Ginger, 8 Linseed, 10 Midland Basil, 12 Mandrake, 13 Onion Prince, 14 Garlic Jester, 15 Mandrake, 16 Almond, 17 Eggplant Knight, 18 Almond, 19 Tomato King, 20 Azeyma Rose, 22 Shroud Tea Leaves, 24 Star Anise, 26 Nymeia Lily, 28 Pearl Roselle, 29 -, 30 Jute, 31 -, 32 Broombush, 33 -",
        [WorldFamily.Fruit] = "0 -, 4 Pixie Plum, 6 Sun Lemon, 8 Blood Currant, 10 Mirror Apple, 12 Rolanberry, 14 Honey Lemon, 17 Apricot, 18 Prickly Pineapple, 20 Apricot, 24 Royal Kukuru Bean, 30 Umbrella Fig, 31 -, 32 Glazenut, 33 -",
        [WorldFamily.Chocobo] = "0 -, 4 Gysahl Greens, 5 Curiel Root, 6 Pahsana Fruit, 7 Tantalplant, 8 Mimett Gourd, 9 Sylkis Bud, 10 -, 12 Gysahl Greens, 13 -, 19 Thavnairian Onion, 20 -",
        [WorldFamily.Shard] = "0 -",
    };

    /// <summary>Gets the crops this world has: all of the game's that grow outdoors.</summary>
    public static IReadOnlyList<WorldCrop> Crops => Known;

    /// <summary>Gets the crop of a seed, or null when this world doesn't have it.</summary>
    /// <param name="seed">The seed.</param>
    public static WorldCrop? Of(uint seed) => Array.Find(Known, c => c.Seed == seed);

    /// <summary>Gets what a seed is called, or null when this world doesn't have it.</summary>
    /// <param name="seed">The seed.</param>
    public static string? NameOf(uint seed) => Of(seed)?.Name;

    /// <summary>
    /// Gets what two crops give when they cross: one of these, each as often. Two of one family give the seed for the sum of
    /// their ranks. Of two families the game takes either, and adds half of the other's rank: 0 is a family that has nothing
    /// for its sum, and then no seed comes. Five pairs give a seed of their own instead. It's empty when nothing ever comes
    /// of the two, and null for a seed this world doesn't have.
    /// </summary>
    /// <param name="one">The seed of the one.</param>
    /// <param name="other">The seed of the other.</param>
    public static IReadOnlyList<uint>? Cross(uint one, uint other)
    {
        if (Of(one) is not { } a || Of(other) is not { } b)
        {
            return null;
        }

        uint[] gives = one == other ? []
            : Array.Find(Own, o => (o.One, o.Other) == (one, other) || (o.One, o.Other) == (other, one)) is { Gives: > 0 } own ? [own.Gives]
            : a.Family == b.Family ? [For(a.Family, a.Rank + b.Rank)]
            : [For(a.Family, a.Rank + (b.Rank / 2)), For(b.Family, b.Rank + (a.Rank / 2))];
        return gives.All(g => g == 0) ? [] : gives;
    }

    /// <summary>Gets how many of a hundred seeds cross in a soil, when something is beside them that they cross with.</summary>
    /// <param name="soil">The soil.</param>
    public static int TakeIn100(uint soil) => soil switch { BestSoil => 89, 7765 => 71, 7764 => 50, _ => 0 };

    /// <summary>Gets how many fruit a bed of a crop gives in a soil.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="soil">The soil.</param>
    public static int YieldIn(WorldCrop crop, uint soil)
    {
        ArgumentNullException.ThrowIfNull(crop);
        return crop.Yields[soil switch { 7761 => 1, 7762 => 2, 7763 => 3, _ => 0 }];
    }

    /// <summary>Gets how many beds a kind of patch has.</summary>
    /// <param name="kind">The kind.</param>
    public static int Beds(WorldPatchKind kind) => Map(kind).Sum(row => row.Count(bed => bed != 0));

    /// <summary>Gets the beds that touch one, in the order the game asks them for a cross: right, below, above, left.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="bed">The bed's number.</param>
    public static IReadOnlyList<int> Beside(WorldPatchKind kind, int bed)
    {
        var map = Map(kind);
        for (var row = 0; row < map.Length; row++)
        {
            for (var column = 0; column < map[row].Length; column++)
            {
                if (map[row][column] == bed)
                {
                    return [.. new[] { At(row, column + 1), At(row + 1, column), At(row - 1, column), At(row, column - 1) }.Where(b => b != 0)];
                }
            }
        }

        throw new ArgumentOutOfRangeException(nameof(bed), bed, $"a {kind} patch has no such bed");

        int At(int row, int column) => row >= 0 && row < map.Length && column >= 0 && column < map[row].Length ? map[row][column] : 0;
    }

    // The patches from above, with the numbers of their beds. They're counted clockwise from the corner at the top left.
    private static int[][] Map(WorldPatchKind kind) => kind switch
    {
        WorldPatchKind.Round => [[1, 2], [4, 3]],
        WorldPatchKind.Oblong => [[1, 2, 3], [6, 5, 4]],
        WorldPatchKind.Flowerpot => [[1]],
        _ => [[1, 2, 3], [8, 0, 4], [7, 6, 5]],
    };

    // The seed a family has for a sum of ranks, or 0.
    private static uint For(WorldFamily family, int sum)
    {
        var name = Sums[family].Split(", ").Select(s => s.Split(' ', 2)).Last(s => int.Parse(s[0], CultureInfo.InvariantCulture) <= sum)[1];
        return name == "-" ? 0 : Known.Single(c => c.Name == name).Seed;
    }
}
