using System.Globalization;

namespace EstateKeeper.Core.Gardening;

/// <summary>Two crops that give the seeds of others when one is planted beside the other.</summary>
/// <param name="One">The one crop (<see cref="Crop.Id"/>).</param>
/// <param name="Other">The other crop.</param>
/// <param name="Gives">What a cross of them can give: one of these each time.</param>
public sealed record CrossPair(int One, int Other, IReadOnlyList<int> Gives)
{
    // Pairs of two kinds that give one seed of their own all the same: Blood Peppers, Cloudsbreath and Royal Ferns.
    private static readonly (int One, int Other)[] Own = [(42, 66), (10, 68), (65, 69)];

    /// <summary>
    /// Gets how much of what crosses gives a certain seed, from 0 to 1. Two crops of one kind only give one seed. Of two
    /// kinds the game takes either half of the time, and looks up what that kind has for the two: often that's nothing at
    /// all, so a pair that's only known to give one seed gives it half as often as it seems.
    /// </summary>
    /// <remarks>
    /// From the game's official guide of 2016, as Japanese players pass it on (cer.mods.jp/ff14/tane.html).
    /// All known pairs keep to it (CrossRuleTests), and 1,800 crosses with shards measured by FFXIV Gardening gave half of
    /// what the soil promises.
    /// </remarks>
    /// <param name="gives">The crop whose seed it is.</param>
    public double Share(int gives)
    {
        if (!Gives.Contains(gives))
        {
            return 0;
        }

        var (one, other, kind) = (KindOf(One), KindOf(Other), KindOf(gives));
        return (one == other || Own.Contains((Math.Min(One, Other), Math.Max(One, Other))) ? 1.0 : 0.5) / Gives.Count(g => KindOf(g) == kind);
    }

    private static CropKind? KindOf(int crop) => Crops.Find(crop)?.Kind;
}

/// <summary>
/// Which crops give which when crossed. The game's own data doesn't say, so this comes from what players found out
/// (<see cref="Known"/>), and the rules work with any such list.
/// </summary>
public sealed class CrossTable
{
    private static readonly Lazy<CrossTable> Built = new(ReadKnown);
    private readonly Dictionary<int, CrossPair[]> pairs;
    private readonly Dictionary<(int One, int Other), CrossPair> both;

    /// <summary>Initializes a new instance of the <see cref="CrossTable"/> class.</summary>
    /// <param name="crosses">What two crops give, in any order. The same cross may be in it twice.</param>
    public CrossTable(IEnumerable<(int Gives, int One, int Other)> crosses)
    {
        ArgumentNullException.ThrowIfNull(crosses);
        var known = crosses
            .Where(c => c.One != c.Other)
            .GroupBy(c => (One: Math.Min(c.One, c.Other), Other: Math.Max(c.One, c.Other)))
            .Select(g => new CrossPair(g.Key.One, g.Key.Other, [.. g.Select(c => c.Gives).Distinct().Order()]));
        both = known.ToDictionary(p => (p.One, p.Other));
        pairs = both.Values
            .SelectMany(p => p.Gives.Select(g => (Gives: g, Pair: p)))
            .GroupBy(c => c.Gives)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Pair).OrderBy(p => (p.One, p.Other)).ToArray());
    }

    /// <summary>Gets a table without any cross.</summary>
    public static CrossTable Empty { get; } = new([]);

    /// <summary>
    /// Gets the crosses found out by FFXIV Gardening (www.ffxivgardening.com), who let EstateKeeper use them: their
    /// seed pages as they were on 26 December 2026.
    /// </summary>
    public static CrossTable Known => Built.Value;

    /// <summary>Gets the crops that can be crossed, in the game's order.</summary>
    public IEnumerable<int> Crossed => pairs.Keys.Order();

    /// <summary>Reads a table with one crossed crop to a line, as in "46: 9+49 12+44".</summary>
    /// <exception cref="FormatException">A line isn't like that, or names a crop the game doesn't have.</exception>
    public static CrossTable Read(TextReader text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<(int, int, int)> crosses = [];
        while (text.ReadLine() is { } line)
        {
            // Who made the list stands above it.
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split(':');
            if (parts.Length != 2)
            {
                throw new FormatException($"Not a line of crosses: {line}");
            }

            var gives = Id(parts[0]);
            foreach (var pair in parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var both = pair.Split('+');
                if (both.Length != 2)
                {
                    throw new FormatException($"Not a cross: {pair}");
                }

                crosses.Add((gives, Id(both[0]), Id(both[1])));
            }
        }

        return new CrossTable(crosses);
    }

    /// <summary>Gets the pairs that can give a crop, or none when it can't be crossed.</summary>
    public IReadOnlyList<CrossPair> For(int crop) => pairs.TryGetValue(crop, out var known) ? known : [];

    /// <summary>Gets what two crops give, or null when they give nothing.</summary>
    /// <param name="one">The one crop.</param>
    /// <param name="other">The other crop.</param>
    public CrossPair? Of(int one, int other) => both.GetValueOrDefault((Math.Min(one, other), Math.Max(one, other)));

    /// <summary>Gets every pair that has a crop in it.</summary>
    /// <param name="crop">The crop.</param>
    public IEnumerable<CrossPair> With(int crop) => both.Values.Where(p => p.One == crop || p.Other == crop).OrderBy(p => (p.One, p.Other));

    private static CrossTable ReadKnown()
    {
        using var stream = typeof(CrossTable).Assembly.GetManifestResourceStream("Crosses.txt") ?? throw new FileNotFoundException("The crosses aren't inside the plugin", "Crosses.txt");
        using var reader = new StreamReader(stream);
        return Read(reader);
    }

    private static int Id(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Crops.Find(id) is not null ? id : throw new FormatException($"Not a crop: {text}");
}
