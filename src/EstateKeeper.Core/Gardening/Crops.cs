namespace EstateKeeper.Core.Gardening;

/// <summary>The game's kinds of crops. Which kinds two crops are decides what comes of crossing them.</summary>
public enum CropKind
{
    /// <summary>Vegetables, such as cabbages and Blood Peppers.</summary>
    Vegetable,

    /// <summary>Herbs, teas and nuts, and the mandragoras.</summary>
    Herb,

    /// <summary>Fruit, such as apples and Glazenuts.</summary>
    Fruit,

    /// <summary>What chocobos eat, such as Krakka Roots and Thavnairian Onions.</summary>
    ChocoboFood,

    /// <summary>The shrubs that give shards.</summary>
    Shard,

    /// <summary>Flowers for a flowerpot, which are never crossed.</summary>
    Flower,
}

/// <summary>One of the game's crops, and what it needs.</summary>
/// <param name="Id">Its row in the game's GardeningSeed sheet. A seed item names it as its additional data.</param>
/// <param name="Seed">The item it's planted from.</param>
/// <param name="Item">The item it gives. Flowers come in more colours: this is the first one.</param>
/// <param name="GrowHours">How long it grows without fertilizer.</param>
/// <param name="WiltHours">How long it does well after a watering, or null when it's ready before it could wilt.</param>
/// <param name="PotOnly">Whether it only grows in a flowerpot.</param>
public sealed record Crop(int Id, uint Seed, uint Item, double GrowHours, int? WiltHours, bool PotOnly = false)
{
    /// <summary>Gets its kind.</summary>
    public CropKind Kind => PotOnly ? CropKind.Flower : Id switch
    {
        <= 10 or 35 or 38 or 66 or 67 or 69 or 85 or 94 => CropKind.Vegetable,
        (>= 11 and <= 20) or 36 or 37 or 40 or 42 or 65 or 81 => CropKind.Fruit,
        (>= 44 and <= 50) or (>= 57 and <= 64) => CropKind.ChocoboFood,
        >= 71 and <= 76 => CropKind.Shard,
        _ => CropKind.Herb,
    };

    /// <summary>Gets how long it grows without fertilizer.</summary>
    public TimeSpan Grows => TimeSpan.FromHours(GrowHours);

    /// <summary>Gets how long it does well after a watering, or null when it's ready before it could wilt.</summary>
    public TimeSpan? Wilts => WiltHours is { } hours ? TimeSpan.FromHours(hours) : null;

    /// <summary>
    /// Gets how many crops one bed gives, in a plain soil and in the Shroud's topsoils from grade 1 to 3. Those are
    /// players' measurements too, from the seed pages of FFXIV Gardening, read on 26 December 2026.
    /// </summary>
    public IReadOnlyList<int> Yields => Id switch
    {
        <= 30 or 57 => [12, 15, 18, 24],
        (>= 31 and <= 33) or (>= 40 and <= 43) or (>= 50 and <= 56) or 69 or 94 => [1, 1, 1, 1],
        (>= 34 and <= 39) or 81 => [5, 6, 7, 10],
        >= 44 and <= 49 => [9, 11, 13, 18],
        >= 58 and <= 63 => [18, 23, 27, 36],
        65 or 67 or 68 => [3, 3, 4, 6],
        66 => [2, 2, 3, 4],
        >= 71 and <= 76 => [50, 65, 75, 100],
        77 or 78 => [2, 2, 3, 3],
        _ => [1, 1, 1, 2],
    };

    /// <summary>Gets how many crops one bed gives in a soil.</summary>
    /// <param name="soil">The soil item.</param>
    public int YieldIn(uint soil) => Yields[soil is >= 7761 and <= 7763 ? (int)(soil - 7760) : 0];
}

/// <summary>
/// Every crop of the game (patch 7.5). The game's own data has the seeds and what they give, and no times: those are
/// players' measurements, from the seed list of FFXIV Gardening (www.ffxivgardening.com), read on 25 December 2026.
/// Cornflowers weren't on it yet, and grow a day like every other potted flower. Names come from the game when shown.
/// </summary>
public static class Crops
{
    /// <summary>Gets all crops, in the game's order.</summary>
    public static IReadOnlyList<Crop> All { get; } =
    [
        new(1, 7715, 4785, 120, 48), // Paprika
        new(2, 7716, 4777, 120, 48), // Wild Onion
        new(3, 7717, 4778, 120, 48), // Coerthan Carrot
        new(4, 7718, 4782, 120, 48), // La Noscean Lettuce
        new(5, 7719, 4804, 120, 48), // Cinderfoot Olive
        new(6, 7720, 4787, 120, 48), // Popoto
        new(7, 7721, 4821, 120, 48), // Millioncorn
        new(8, 7722, 4788, 120, 48), // Wizard Eggplant
        new(9, 7723, 4789, 120, 48), // Midland Cabbage
        new(10, 7724, 6148, 120, 48), // Dzemael Tomato
        new(11, 7725, 4809, 120, 48), // La Noscean Orange
        new(12, 7726, 4808, 120, 48), // Lowland Grapes
        new(13, 7727, 4810, 120, 48), // Faerie Apple
        new(14, 7728, 4811, 120, 48), // Sun Lemon
        new(15, 7729, 4812, 120, 48), // Pixie Plums
        new(16, 7730, 4814, 120, 48), // Blood Currants
        new(17, 7731, 6146, 120, 48), // Mirror Apple
        new(18, 7732, 4815, 120, 48), // Rolanberry
        new(19, 7733, 6147, 120, 48), // Honey Lemon
        new(20, 7734, 4816, 120, 48), // Prickly Pineapple
        new(21, 7735, 4829, 120, 48), // Garlean Garlic
        new(22, 7736, 5539, 120, 48), // Lavender
        new(23, 7737, 4830, 120, 48), // Black Pepper
        new(24, 7738, 4835, 120, 48), // Ala Mhigan Mustard
        new(25, 7739, 4836, 120, 48), // Pearl Ginger
        new(26, 7740, 5542, 120, 48), // Chamomile
        new(27, 7741, 5346, 120, 48), // Flax
        new(28, 7742, 4837, 120, 48), // Midland Basil
        new(29, 7743, 5543, 120, 48), // Mandrake
        new(30, 7744, 4842, 120, 48), // Almonds
        new(31, 7745, 7768, 144, 36), // Halone Gerbera
        new(32, 7746, 7769, 144, 36), // Azeyma Rose
        new(33, 7747, 7770, 144, 36), // Nymeia Lily
        new(34, 7748, 7602, 144, 36), // Star Anise
        new(35, 7749, 7603, 144, 36), // Dalamud Popoto
        new(36, 7750, 7604, 144, 36), // Royal Kukuru Bean
        new(37, 7751, 7592, 144, 36), // Apricot
        new(38, 7752, 7593, 144, 36), // La Noscean Leek
        new(39, 7753, 7591, 144, 36), // Shroud Tea Leaves
        new(40, 7754, 7773, 168, 24), // Umbrella Fig
        new(41, 7755, 7774, 168, 24), // Jute
        new(42, 7756, 7775, 168, 24), // Glazenut
        new(43, 7757, 7776, 168, 24), // Broombush
        new(44, 8169, 7894, 120, 48), // Curiel Root
        new(45, 8170, 7895, 120, 48), // Sylkis Bud
        new(46, 8171, 7897, 120, 48), // Mimett Gourd
        new(47, 8172, 7898, 120, 48), // Tantalplant
        new(48, 8173, 7900, 120, 48), // Pahsana Fruit
        new(49, 8182, 8165, 72, 24), // Krakka Root
        new(50, 8183, 8166, 240, 24), // Thavnairian Onion
        new(51, 8184, 8192, 168, 24), // Onion Prince
        new(52, 8185, 8193, 168, 24), // Eggplant Knight
        new(53, 8186, 8194, 168, 24), // Garlic Jester
        new(54, 8187, 8195, 168, 24), // Tomato King
        new(55, 8188, 8196, 168, 24), // Mandragora Queen
        new(56, 8167, 8023, 144, 36), // Pearl Roselle
        new(57, 8572, 4868, 72, 24), // Gysahl Greens
        new(58, 8174, 8157, 48, null), // Xelphatol Apple
        new(59, 8175, 8158, 48, null), // Doman Plum
        new(60, 8176, 8159, 48, null), // Mamook Pear
        new(61, 8177, 8160, 48, null), // Valfruit
        new(62, 8178, 8161, 48, null), // O'Ghomoro Berries
        new(63, 8179, 8162, 48, null), // Cieldalaes Pineapple
        new(64, 8180, 8163, 48, null), // Han Lemon
        new(65, 13765, 12896, 120, 48), // Old World Fig
        new(66, 13766, 12884, 120, 48), // Chives
        new(67, 13767, 12877, 120, 48), // Pearl Sprouts
        new(68, 13768, 12882, 120, 48), // Coerthan Tea Leaves
        new(69, 13755, 13754, 168, 24), // Blood Pepper
        new(70, 14007, 14071, 24, null, true), // Red Oldroses
        new(71, 15865, 2, 18, null), // Fire Shard
        new(72, 15866, 3, 18, null), // Ice Shard
        new(73, 15867, 4, 18, null), // Wind Shard
        new(74, 15868, 5, 18, null), // Earth Shard
        new(75, 15869, 6, 18, null), // Lightning Shard
        new(76, 15870, 7, 18, null), // Water Shard
        new(77, 15855, 15857, 22, null), // Althyk Lavender
        new(78, 15856, 15858, 12, null), // Voidrake
        new(79, 16016, 16022, 24, null, true), // Purple Violas
        new(80, 17546, 17048, 24, null, true), // Red Cherry Blossoms
        new(81, 17547, 17548, 24, null), // Cloud Acorn
        new(82, 17996, 17999, 24, null, true), // Yellow Daisies
        new(83, 20795, 20796, 24, null, true), // Red Brightlilies
        new(84, 20792, 20791, 120, 48), // Cloudsbreath
        new(85, 20794, 20793, 120, 24), // Royal Fern
        new(86, 21875, 21876, 24, null, true), // Red Tulips
        new(87, 22589, 22590, 24, null, true), // Red Dahlias
        new(88, 24165, 24166, 24, null, true), // Red Arums
        new(89, 24541, 24542, 24, null, true), // Red Lilies of the Valley
        new(90, 27320, 27321, 24, null, true), // Red Hydrangeas
        new(91, 28175, 28176, 24, null, true), // Red Campanulas
        new(92, 28947, 28953, 24, null, true), // Purple Hyacinths
        new(93, 30365, 30371, 24, null, true), // Purple Cosmos
        new(94, 30364, 30873, 168, 24), // Allagan Melon
        new(95, 32812, 32813, 24, null, true), // Red Carnations
        new(96, 33306, 33307, 24, null, true), // Red Moth Orchids
        new(97, 35744, 35745, 24, null, true), // Red Triteleia
        new(98, 37302, 37303, 24, null, true), // Red Byregotia
        new(99, 38659, 38660, 24, null, true), // Red Sweet Peas
        new(100, 39460, 39461, 24, null, true), // Red Morning Glories
        new(101, 40686, 40687, 24, null, true), // Red Chrysanthemums
        new(102, 41160, 41161, 24, null, true), // Red Lupins
        new(103, 43962, 43963, 24, null, true), // Red Sunflowers
        new(104, 44832, 44833, 24, null, true), // Red Cattleyas
        new(105, 47950, 47951, 24, null, true), // Red Paperflowers
        new(106, 46803, 46804, 24, null, true), // Red Champa
        new(107, 49773, 49774, 24, null, true), // Red Tea Flowers
        new(108, 51189, 51190, 24, null, true), // Red Cornflowers
    ];

    private static readonly Dictionary<int, Crop> ById = All.ToDictionary(c => c.Id);
    private static readonly Dictionary<uint, Crop> BySeed = All.ToDictionary(c => c.Seed);

    /// <summary>Finds a crop by its row in the game's GardeningSeed sheet.</summary>
    public static Crop? Find(int id) => ById.GetValueOrDefault(id);

    /// <summary>Finds the crop that a seed item grows into.</summary>
    public static Crop? OfSeed(uint item) => BySeed.GetValueOrDefault(item);
}
