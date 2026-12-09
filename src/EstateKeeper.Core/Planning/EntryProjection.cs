using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Planning;

/// <summary>A projected final entry count: a likely value and a range.</summary>
/// <param name="Low">The low end of the likely range.</param>
/// <param name="Likely">The most likely final count.</param>
/// <param name="High">The high end of the likely range.</param>
/// <param name="Learned">Whether the growth came from logged cycles rather than the built-in guess.</param>
public sealed record ProjectedEntries(int Low, int Likely, int High, bool Learned);

/// <summary>
/// Projects how many entries a plot will have when entries close, from its count now and how far into
/// the 5-day entry period it is. Starts from a built-in guess (counts grow most early on) and switches,
/// stage by stage, to growth learned from the player's own logged cycles once there are enough of them.
/// </summary>
public sealed class EntryProjection
{
    /// <summary>Samples a stage needs before learned growth replaces the guess.</summary>
    public const int SamplesNeeded = 8;

    private const int Stages = 5;

    // Built-in guess: final count ÷ count now, by stage of the entry period (low, likely, high).
    private static readonly (double Low, double Likely, double High)[] Guess =
    [
        (1.8, 2.6, 4.0),
        (1.4, 1.8, 2.5),
        (1.2, 1.45, 1.8),
        (1.08, 1.2, 1.4),
        (1.0, 1.05, 1.15),
    ];

    private readonly (double Low, double Likely, double High)?[] learned = new (double, double, double)?[Stages];

    /// <summary>Learns growth from finished entry periods in <paramref name="history"/>.</summary>
    public EntryProjection(IEnumerable<EntrySnapshot> history, LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(clock);
        var samples = Enumerable.Range(0, Stages).Select(_ => new List<double>()).ToArray();
        foreach (var plot in history.GroupBy(s => (s.World.ToUpperInvariant(), s.District, s.Ward, s.Plot, s.CycleStart)))
        {
            var cycle = clock.CycleAt(plot.Key.CycleStart);
            if (cycle.ResultsStartAt > now)
            {
                continue;
            }

            // The final count is the last one seen in the last 12 hours of entries.
            var final = plot.Where(s => cycle.ResultsStartAt - s.At <= TimeSpan.FromHours(12)).MaxBy(s => s.At);
            if (final is null || final.Entries <= 0)
            {
                continue;
            }

            foreach (var snapshot in plot.Where(s => s.Entries > 0 && s.At < final.At))
            {
                samples[Stage(Progress(cycle, snapshot.At))].Add((double)final.Entries / snapshot.Entries);
            }
        }

        for (var i = 0; i < Stages; i++)
        {
            if (samples[i].Count >= SamplesNeeded)
            {
                var sorted = samples[i].Order().ToList();
                learned[i] = (Quantile(sorted, 0.25), Quantile(sorted, 0.5), Quantile(sorted, 0.75));
            }
        }
    }

    /// <summary>Gets how far through the entry period an instant is, from 0 to 1.</summary>
    public static double Progress(LotteryCycle cycle, DateTimeOffset at) =>
        Math.Clamp((at - cycle.EntryStartsAt) / (cycle.ResultsStartAt - cycle.EntryStartsAt), 0, 1);

    /// <summary>Gets a value indicating whether any stage uses learned growth.</summary>
    public bool HasLearned => learned.Any(l => l is not null);

    /// <summary>
    /// Projects the final count for a plot with <paramref name="entries"/> entries at
    /// <paramref name="progress"/> (0 to 1) through the entry period. Returns null when it can't
    /// say anything useful: nobody has entered and there is still plenty of time.
    /// </summary>
    public ProjectedEntries? Project(int entries, double progress)
    {
        if (entries <= 0)
        {
            return progress >= 0.8 ? new ProjectedEntries(0, 0, 1, false) : null;
        }

        var stage = Stage(progress);
        var growth = learned[stage] ?? Guess[stage];
        int Scale(double ratio) => Math.Max(entries, (int)Math.Round(entries * Math.Max(1, ratio)));
        return new ProjectedEntries(Scale(growth.Low), Scale(growth.Likely), Scale(growth.High), learned[stage] is not null);
    }

    private static int Stage(double progress) => Math.Clamp((int)(progress * Stages), 0, Stages - 1);

    private static double Quantile(List<double> sorted, double q)
    {
        var position = (sorted.Count - 1) * q;
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }
}
