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

/// <summary>A crop, as the pretend world grows it.</summary>
/// <param name="Seed">The item it's planted from.</param>
/// <param name="Name">What it's called.</param>
/// <param name="Fruit">The item it gives.</param>
/// <param name="Grows">How many hours it grows.</param>
/// <param name="Wilts">How many hours after its last watering it starts to wilt.</param>
/// <param name="Yield">How many of its fruit one bed gives in plain soil.</param>
public sealed record WorldCrop(uint Seed, string Name, uint Fruit, int Grows, int Wilts, int Yield);

/// <summary>
/// The game's rules for gardens, as FFXIV Gardening (www.ffxivgardening.com) publishes them: read on 26 December 2026 and
/// written down here a second time by hand. EstateKeeper's planner has rules of its own. If both came from the same code, a
/// mistake in it would look right to every test, so nothing here may use the planner's (a test checks that), and the
/// planner can't see these.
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

    // Seed, name, fruit, hours it grows, hours until it wilts, and fruit from a bed. The yields of the last six are made up.
    private static readonly WorldCrop[] Known =
    [
        new(8182, "Krakka Root", 8165, 72, 24, 9),
        new(8183, "Thavnairian Onion", 8166, 240, 24, 1),
        new(8171, "Mimett Gourd", 7897, 120, 48, 9),
        new(7750, "Royal Kukuru Bean", 7604, 144, 36, 5),
        new(13765, "Old World Fig", 12896, 120, 48, 3),
        new(8170, "Sylkis Bud", 7895, 120, 48, 9),
        new(7723, "Midland Cabbage", 4789, 120, 48, 5),
        new(7731, "Mirror Apple", 6146, 120, 48, 5),
        new(7728, "Sun Lemon", 4811, 120, 48, 5),
        new(7751, "Apricot", 7592, 144, 36, 5),
        new(8572, "Gysahl Greens", 4868, 72, 24, 5),
        new(13767, "Pearl Sprouts", 12877, 120, 48, 5),
        new(7753, "Shroud Tea Leaves", 7591, 144, 36, 5),
        new(13768, "Coerthan Tea Leaves", 12882, 120, 48, 5),
        new(8167, "Pearl Roselle", 8023, 144, 36, 5),
    ];

    // Seeds that a cross can also give, and that this world has no crop for.
    private static readonly (string Name, uint Seed)[] Others =
    [
        ("Almond", 7744),
        ("Azeyma Rose", 7746),
        ("Blood Currant", 7730),
        ("Curiel Root", 8169),
        ("Dalamud Popoto Set", 7749),
        ("Dzemael Tomato", 7724),
        ("Honey Lemon", 7733),
        ("La Noscean Leek", 7752),
        ("Mandrake", 7743),
        ("Nymeia Lily", 7747),
        ("Pixie Plum", 7729),
        ("Rolanberry", 7732),
        ("Star Anise", 7748),
    ];

    // What one beside the other gives: one of these seeds. Nothing after the arrow is a pair that never crosses. For the
    // pairs of these crops that aren't here the site has no seed of this world's.
    private const string Pairs = """
        Sun Lemon + Gysahl Greens > Gysahl Greens, Pixie Plum
        Sun Lemon + Midland Cabbage > Midland Cabbage, Mirror Apple
        Sun Lemon + Mirror Apple > Mirror Apple
        Sun Lemon + Royal Kukuru Bean > Apricot
        Sun Lemon + Shroud Tea Leaves > Mirror Apple, Almond
        Sun Lemon + Mimett Gourd > Gysahl Greens, Blood Currant
        Sun Lemon + Sylkis Bud > Gysahl Greens, Blood Currant
        Sun Lemon + Thavnairian Onion > Gysahl Greens, Pixie Plum
        Sun Lemon + Krakka Root > Gysahl Greens, Pixie Plum
        Sun Lemon + Old World Fig > Royal Kukuru Bean
        Sun Lemon + Pearl Sprouts > Mirror Apple, Dzemael Tomato
        Sun Lemon + Coerthan Tea Leaves > Mirror Apple, Almond
        Gysahl Greens + Midland Cabbage > Midland Cabbage, Mimett Gourd
        Gysahl Greens + Mirror Apple > Sun Lemon, Curiel Root
        Gysahl Greens + Apricot > Sylkis Bud, Honey Lemon
        Gysahl Greens + Shroud Tea Leaves > Sylkis Bud, Mandrake
        Gysahl Greens + Mimett Gourd > Gysahl Greens
        Gysahl Greens + Sylkis Bud > Gysahl Greens
        Gysahl Greens + Thavnairian Onion > Gysahl Greens
        Gysahl Greens + Krakka Root > Gysahl Greens
        Gysahl Greens + Old World Fig > Gysahl Greens, Apricot
        Gysahl Greens + Pearl Sprouts > Midland Cabbage, Sylkis Bud
        Gysahl Greens + Coerthan Tea Leaves > Sylkis Bud, Mandrake
        Midland Cabbage + Mirror Apple > Midland Cabbage, Rolanberry
        Midland Cabbage + Apricot > Apricot, Dzemael Tomato
        Midland Cabbage + Royal Kukuru Bean > Royal Kukuru Bean, La Noscean Leek
        Midland Cabbage + Thavnairian Onion > Midland Cabbage, Mimett Gourd
        Midland Cabbage + Krakka Root > Midland Cabbage, Mimett Gourd
        Midland Cabbage + Old World Fig > Royal Kukuru Bean, La Noscean Leek
        Mirror Apple + Apricot > Apricot
        Mirror Apple + Royal Kukuru Bean > Royal Kukuru Bean
        Mirror Apple + Mimett Gourd > Mirror Apple
        Mirror Apple + Sylkis Bud > Mirror Apple
        Mirror Apple + Thavnairian Onion > Sun Lemon, Curiel Root
        Mirror Apple + Krakka Root > Sun Lemon, Curiel Root
        Mirror Apple + Old World Fig > Royal Kukuru Bean
        Apricot + Shroud Tea Leaves > Apricot, Azeyma Rose
        Apricot + Pearl Roselle > Apricot, Star Anise
        Apricot + Thavnairian Onion > Sylkis Bud, Honey Lemon
        Apricot + Krakka Root > Sylkis Bud, Honey Lemon
        Apricot + Pearl Sprouts > Apricot, La Noscean Leek
        Apricot + Coerthan Tea Leaves > Apricot, Azeyma Rose
        Royal Kukuru Bean + Shroud Tea Leaves > Royal Kukuru Bean, Shroud Tea Leaves
        Royal Kukuru Bean + Mimett Gourd > Apricot, Thavnairian Onion
        Royal Kukuru Bean + Pearl Roselle > Royal Kukuru Bean, Nymeia Lily
        Royal Kukuru Bean + Sylkis Bud > Apricot, Thavnairian Onion
        Royal Kukuru Bean + Pearl Sprouts > Royal Kukuru Bean, La Noscean Leek
        Royal Kukuru Bean + Coerthan Tea Leaves > Royal Kukuru Bean, Shroud Tea Leaves
        Shroud Tea Leaves + Thavnairian Onion > Sylkis Bud, Mandrake
        Shroud Tea Leaves + Krakka Root > Sylkis Bud, Mandrake
        Shroud Tea Leaves + Old World Fig > Royal Kukuru Bean, Star Anise
        Shroud Tea Leaves + Coerthan Tea Leaves > Pearl Roselle
        Mimett Gourd + Pearl Roselle > Shroud Tea Leaves, Thavnairian Onion
        Mimett Gourd + Thavnairian Onion > Gysahl Greens
        Mimett Gourd + Krakka Root > Gysahl Greens
        Mimett Gourd + Old World Fig > Royal Kukuru Bean
        Pearl Roselle + Sylkis Bud > Shroud Tea Leaves, Thavnairian Onion
        Pearl Roselle + Old World Fig > Royal Kukuru Bean, Pearl Roselle
        Sylkis Bud + Thavnairian Onion > Gysahl Greens
        Sylkis Bud + Krakka Root > Gysahl Greens
        Sylkis Bud + Old World Fig > Royal Kukuru Bean
        Thavnairian Onion + Krakka Root > Gysahl Greens
        Thavnairian Onion + Old World Fig > Gysahl Greens, Apricot
        Thavnairian Onion + Pearl Sprouts > Midland Cabbage, Sylkis Bud
        Thavnairian Onion + Coerthan Tea Leaves > Sylkis Bud, Mandrake
        Krakka Root + Old World Fig > Gysahl Greens, Apricot
        Krakka Root + Pearl Sprouts > Midland Cabbage, Sylkis Bud
        Krakka Root + Coerthan Tea Leaves > Sylkis Bud, Mandrake
        Old World Fig + Pearl Sprouts > Royal Kukuru Bean, Dalamud Popoto Set
        Old World Fig + Coerthan Tea Leaves > Royal Kukuru Bean, Star Anise
        Old World Fig + Royal Kukuru Bean >
        Old World Fig + Apricot >
        """;

    private static readonly Dictionary<(uint, uint), uint[]> Gives = ReadPairs();

    /// <summary>Gets the crops this world has. The game has more; nobody sells those here.</summary>
    public static IReadOnlyList<WorldCrop> Crops => Known;

    /// <summary>Gets the pairs it knows, with the seeds each gives.</summary>
    public static IEnumerable<(WorldCrop One, WorldCrop Other, IReadOnlyList<uint> Gives)> Crosses =>
        Gives.Where(g => g.Key.Item1 < g.Key.Item2).Select(g => (Of(g.Key.Item1)!, Of(g.Key.Item2)!, (IReadOnlyList<uint>)g.Value));

    /// <summary>Gets the crop of a seed, or null when this world doesn't have it.</summary>
    /// <param name="seed">The seed.</param>
    public static WorldCrop? Of(uint seed) => Array.Find(Known, c => c.Seed == seed);

    /// <summary>Gets what a seed is called, or null when no cross here gives it.</summary>
    /// <param name="seed">The seed.</param>
    public static string? NameOf(uint seed) => Of(seed)?.Name ?? Array.Find(Others, o => o.Seed == seed).Name;

    /// <summary>Gets the seeds two crops give, none when they never cross, or null when this world doesn't know.</summary>
    /// <param name="one">The seed of the one.</param>
    /// <param name="other">The seed of the other.</param>
    public static IReadOnlyList<uint>? Cross(uint one, uint other) => one == other ? [] : Gives.GetValueOrDefault((one, other));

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

    private static Dictionary<(uint, uint), uint[]> ReadPairs()
    {
        Dictionary<(uint, uint), uint[]> pairs = [];
        foreach (var line in Pairs.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var (both, gives) = (line.Split('>')[0].Split('+'), line.Split('>')[1]);
            var (one, other) = (Named(both[0]), Named(both[1]));
            pairs[(one, other)] = pairs[(other, one)] = [.. gives.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Named)];
        }

        return pairs;

        static uint Named(string name) => Array.Find(Known, c => c.Name == name.Trim())?.Seed ?? Others.Where(o => o.Name == name.Trim()).Select(o => (uint?)o.Seed).FirstOrDefault() ?? throw new InvalidOperationException($"no crop is called {name}");
    }
}
