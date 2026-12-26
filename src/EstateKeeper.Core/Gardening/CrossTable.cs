using System.Globalization;

namespace EstateKeeper.Core.Gardening;

/// <summary>Two crops that give the seeds of others when one is planted beside the other.</summary>
/// <param name="One">The one crop (<see cref="Crop.Id"/>).</param>
/// <param name="Other">The other crop.</param>
/// <param name="Gives">What a cross of them can give: one of these each time.</param>
public sealed record CrossPair(int One, int Other, IReadOnlyList<int> Gives);

/// <summary>
/// Which crops give which when crossed. The game's own data doesn't say, so this comes from what players found out
/// (<see cref="Known"/>), and the rules work with any such list.
/// </summary>
public sealed class CrossTable
{
    private static readonly Lazy<CrossTable> Built = new(ReadKnown);
    private readonly Dictionary<int, CrossPair[]> pairs;

    /// <summary>Initializes a new instance of the <see cref="CrossTable"/> class.</summary>
    /// <param name="crosses">What two crops give, in any order. The same cross may be in it twice.</param>
    public CrossTable(IEnumerable<(int Gives, int One, int Other)> crosses)
    {
        ArgumentNullException.ThrowIfNull(crosses);
        var known = crosses
            .Where(c => c.One != c.Other)
            .GroupBy(c => (One: Math.Min(c.One, c.Other), Other: Math.Max(c.One, c.Other)))
            .Select(g => new CrossPair(g.Key.One, g.Key.Other, [.. g.Select(c => c.Gives).Distinct().Order()]));
        pairs = known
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

    private static CrossTable ReadKnown()
    {
        using var stream = typeof(CrossTable).Assembly.GetManifestResourceStream("Crosses.txt") ?? throw new FileNotFoundException("The crosses aren't inside the plugin", "Crosses.txt");
        using var reader = new StreamReader(stream);
        return Read(reader);
    }

    private static int Id(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Crops.Find(id) is not null ? id : throw new FormatException($"Not a crop: {text}");
}
