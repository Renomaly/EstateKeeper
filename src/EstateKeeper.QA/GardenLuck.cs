namespace EstateKeeper.QA;

/// <summary>
/// Decides which crosses take in the pretend world and what they give. Every kind of luck comes out the same each time, so
/// a test that fails fails again, and two strategies can be compared with the same luck.
/// </summary>
public sealed class GardenLuck
{
    private readonly Func<string, int, IReadOnlyList<uint>, uint> decide;

    private GardenLuck(string name, Func<string, int, IReadOnlyList<uint>, uint> decide) => (Name, this.decide) = (name, decide);

    /// <summary>Gets what it's called, such as "average".</summary>
    public string Name { get; }

    /// <summary>Gets luck as in the game, rolled anew for each seed. The same number always rolls the same.</summary>
    /// <param name="number">Any number.</param>
    public static GardenLuck Rolled(int number) => Roll($"rolled {number}", number, 1);

    /// <summary>Gets luck of which only half as many crosses take as should.</summary>
    /// <param name="number">Any number.</param>
    public static GardenLuck Poor(int number) => Roll($"poor {number}", number, 0.5);

    /// <summary>Gets luck that never is any: every pair gives as many of each seed as it should, to the nearest whole one.</summary>
    public static GardenLuck Average()
    {
        Dictionary<string, Dictionary<uint, double>> owed = [];
        return new("average", (pair, in100, gives) =>
        {
            var mine = owed.TryGetValue(pair, out var known) ? known : owed[pair] = [];
            mine[0] = mine.GetValueOrDefault(0u) + ((100 - in100) / 100.0);
            foreach (var seed in gives)
            {
                mine[seed] = mine.GetValueOrDefault(seed) + (in100 / 100.0 / gives.Count);
            }

            // Whatever is owed the most comes now.
            var next = gives.Append(0u).MaxBy(seed => mine[seed]);
            mine[next]--;
            return next;
        });
    }

    /// <summary>Gets luck of which no cross ever takes.</summary>
    public static GardenLuck None() => new("none", (_, _, _) => 0);

    /// <summary>Gets luck that never gives a certain seed: a cross that could gives its other one, or none.</summary>
    /// <param name="seed">The seed.</param>
    /// <param name="number">Any number.</param>
    public static GardenLuck Without(uint seed, int number)
    {
        var rolls = Rolled(number);
        return new($"without {GardenRules.Of(seed)?.Name ?? $"{seed}"} {number}", (pair, in100, gives) => rolls.decide(pair, in100, gives) switch
        {
            0 => 0,
            var given when given != seed => given,
            _ => gives.FirstOrDefault(g => g != seed),
        });
    }

    /// <summary>Decides about one seed.</summary>
    /// <param name="pair">The two crops and the soil, by name.</param>
    /// <param name="in100">How many of a hundred should take.</param>
    /// <param name="gives">What it can give.</param>
    /// <returns>The seed it gives, or 0 for none.</returns>
    internal uint Decide(string pair, int in100, IReadOnlyList<uint> gives) => gives.Count == 0 ? 0 : decide(pair, in100, gives);

    private static GardenLuck Roll(string name, int number, double share)
    {
        // .NET keeps what a numbered Random gives the same from version to version. Each seed takes two rolls, whatever
        // comes of the first, so that the same seeds have the same luck in another plan too.
        var rolls = new Random(number);
        return new(name, (_, in100, gives) =>
        {
            var (takes, which) = (rolls.NextDouble() < in100 / 100.0 * share, rolls.Next(gives.Count));
            return takes ? gives[which] : 0;
        });
    }
}
