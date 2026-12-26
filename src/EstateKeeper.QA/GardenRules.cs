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
}

/// <summary>A crop, as the pretend world grows it.</summary>
/// <param name="Seed">The item it's planted from.</param>
/// <param name="Name">What it's called.</param>
/// <param name="Fruit">The item it gives.</param>
/// <param name="Grows">How many hours it grows.</param>
/// <param name="Wilts">How many hours after its last watering it starts to wilt.</param>
/// <param name="Yield">How many of its fruit one bed gives in plain soil.</param>
/// <param name="Family">Its family.</param>
/// <param name="Rank">How rare it is. The game adds up the ranks of two crops that cross.</param>
public sealed record WorldCrop(uint Seed, string Name, uint Fruit, int Grows, int Wilts, int Yield, WorldFamily Family, int Rank);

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

    // Seed, name, fruit, hours it grows, hours until it wilts, fruit from a bed, family and rank.
    private static readonly WorldCrop[] Known =
    [
        new(8182, "Krakka Root", 8165, 72, 24, 9, WorldFamily.Chocobo, 2),
        new(8183, "Thavnairian Onion", 8166, 240, 24, 1, WorldFamily.Chocobo, 2),
        new(8171, "Mimett Gourd", 7897, 120, 48, 9, WorldFamily.Chocobo, 10),
        new(7750, "Royal Kukuru Bean", 7604, 144, 36, 5, WorldFamily.Fruit, 18),
        new(13765, "Old World Fig", 12896, 120, 48, 3, WorldFamily.Fruit, 20),
        new(8170, "Sylkis Bud", 7895, 120, 48, 9, WorldFamily.Chocobo, 10),
        new(7723, "Midland Cabbage", 4789, 120, 48, 12, WorldFamily.Vegetable, 12),
        new(7731, "Mirror Apple", 6146, 120, 48, 12, WorldFamily.Fruit, 6),
        new(7728, "Sun Lemon", 4811, 120, 48, 12, WorldFamily.Fruit, 4),
        new(7751, "Apricot", 7592, 144, 36, 5, WorldFamily.Fruit, 14),
        new(8572, "Gysahl Greens", 4868, 72, 24, 12, WorldFamily.Chocobo, 2),
        new(13767, "Pearl Sprouts", 12877, 120, 48, 3, WorldFamily.Vegetable, 14),
        new(7753, "Shroud Tea Leaves", 7591, 144, 36, 5, WorldFamily.Herb, 14),
        new(13768, "Coerthan Tea Leaves", 12882, 120, 48, 3, WorldFamily.Herb, 14),
        new(8167, "Pearl Roselle", 8023, 144, 36, 1, WorldFamily.Herb, 18),
    ];

    // Seeds that a cross can also give, and that this world has no crop for.
    private static readonly (string Name, uint Seed)[] Others =
    [
        ("Ala Mhigan Mustard", 7738),
        ("Almond", 7744),
        ("Azeyma Rose", 7746),
        ("Blood Currant", 7730),
        ("Broombush", 7757),
        ("Chive", 13766),
        ("Coerthan Carrot", 7717),
        ("Curiel Root", 8169),
        ("Dalamud Popoto Set", 7749),
        ("Dzemael Tomato", 7724),
        ("Eggplant Knight", 8185),
        ("Garlic Jester", 8186),
        ("Glazenut", 7756),
        ("Honey Lemon", 7733),
        ("Jute", 7755),
        ("La Noscean Leek", 7752),
        ("Linseed", 7741),
        ("Mandrake", 7743),
        ("Midland Basil", 7742),
        ("Nymeia Lily", 7747),
        ("Onion Prince", 8184),
        ("Pahsana Fruit", 8173),
        ("Paprika", 7715),
        ("Pearl Ginger", 7739),
        ("Pixie Plum", 7729),
        ("Popoto Set", 7720),
        ("Prickly Pineapple", 7734),
        ("Rolanberry", 7732),
        ("Star Anise", 7748),
        ("Tantalplant", 8172),
        ("Tomato King", 8187),
        ("Umbrella Fig", 7754),
        ("Wizard Eggplant", 7722),
    ];

    // What a family has for a sum of ranks, from the sum in front of a seed up to the next one. "-" is nothing.
    private static readonly Dictionary<WorldFamily, string> Sums = new()
    {
        [WorldFamily.Vegetable] = "4 Coerthan Carrot, 6 Paprika, 8 Popoto Set, 10 Wizard Eggplant, 13 Midland Cabbage, 16 Dzemael Tomato, 17 La Noscean Leek, 18 Dzemael Tomato, 20 La Noscean Leek, 24 Dalamud Popoto Set, 28 -, 30 Chive, 31 -",
        [WorldFamily.Herb] = "4 Ala Mhigan Mustard, 6 Pearl Ginger, 8 Linseed, 10 Midland Basil, 12 Mandrake, 13 Onion Prince, 14 Garlic Jester, 15 Mandrake, 16 Almond, 17 Eggplant Knight, 18 Almond, 19 Tomato King, 20 Azeyma Rose, 22 Shroud Tea Leaves, 24 Star Anise, 26 Nymeia Lily, 28 Pearl Roselle, 29 -, 30 Jute, 31 -, 32 Broombush, 33 -",
        [WorldFamily.Fruit] = "4 Pixie Plum, 6 Sun Lemon, 8 Blood Currant, 10 Mirror Apple, 12 Rolanberry, 14 Honey Lemon, 17 Apricot, 18 Prickly Pineapple, 20 Apricot, 24 Royal Kukuru Bean, 30 Umbrella Fig, 31 -, 32 Glazenut, 33 -",
        [WorldFamily.Chocobo] = "4 Gysahl Greens, 5 Curiel Root, 6 Pahsana Fruit, 7 Tantalplant, 8 Mimett Gourd, 9 Sylkis Bud, 10 -, 12 Gysahl Greens, 13 -, 19 Thavnairian Onion, 20 -",
    };

    /// <summary>Gets the crops this world has. The game has more; nobody sells those here.</summary>
    public static IReadOnlyList<WorldCrop> Crops => Known;

    /// <summary>Gets the crop of a seed, or null when this world doesn't have it.</summary>
    /// <param name="seed">The seed.</param>
    public static WorldCrop? Of(uint seed) => Array.Find(Known, c => c.Seed == seed);

    /// <summary>Gets what a seed is called, or null when no cross here gives it.</summary>
    /// <param name="seed">The seed.</param>
    public static string? NameOf(uint seed) => Of(seed)?.Name ?? Array.Find(Others, o => o.Seed == seed).Name;

    /// <summary>
    /// Gets what two crops give when they cross: one of these, each as often. Two of one family give the seed for the sum of
    /// their ranks. Of two families the game takes either, and adds half of the other's rank: 0 is a family that has nothing
    /// for its sum, and then no seed comes. It's empty when nothing ever comes of the two, and null for a seed this world
    /// doesn't have.
    /// </summary>
    /// <remarks>Five pairs of the game give a seed of their own instead. None of them is among this world's crops.</remarks>
    /// <param name="one">The seed of the one.</param>
    /// <param name="other">The seed of the other.</param>
    public static IReadOnlyList<uint>? Cross(uint one, uint other)
    {
        if (Of(one) is not { } a || Of(other) is not { } b)
        {
            return null;
        }

        uint[] gives = one == other ? []
            : a.Family == b.Family ? [For(a.Family, a.Rank + b.Rank)]
            : [For(a.Family, a.Rank + (b.Rank / 2)), For(b.Family, b.Rank + (a.Rank / 2))];
        return gives.All(g => g == 0) ? [] : gives;
    }

    /// <summary>Gets how many of a hundred seeds cross in a soil, when something is beside them that they cross with.</summary>
    /// <param name="soil">The soil.</param>
    public static int TakeIn100(uint soil) => soil switch { BestSoil => 89, 7765 => 71, 7764 => 50, _ => 0 };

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
        _ => [[1, 2, 3], [8, 0, 4], [7, 6, 5]],
    };

    // The seed a family has for a sum of ranks, or 0.
    private static uint For(WorldFamily family, int sum)
    {
        var name = Sums[family].Split(", ").Select(s => s.Split(' ', 2)).Last(s => int.Parse(s[0], CultureInfo.InvariantCulture) <= sum)[1];
        return name == "-" ? 0 : Array.Find(Known, c => c.Name == name)?.Seed ?? Others.Single(o => o.Name == name).Seed;
    }
}
