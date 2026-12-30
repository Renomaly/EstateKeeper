using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Dashboard;

/// <summary>Something that has just happened to the player and that Caretaker shares with them.</summary>
public enum MomentKind
{
    /// <summary>One of their entries has won.</summary>
    Won,

    /// <summary>One of their entries hasn't won.</summary>
    Lost,

    /// <summary>They have harvested for the first time.</summary>
    FirstHarvest,
}

/// <summary>Something that has just happened.</summary>
/// <param name="Kind">What.</param>
public sealed record Moment(MomentKind Kind)
{
    /// <summary>Gets the entry it's about, or null.</summary>
    public LotteryEntry? Entry { get; init; }

    /// <summary>Gets what was harvested, or null.</summary>
    public Harvest? Harvest { get; init; }
}

/// <summary>
/// Notices a win, a loss and the first harvest when they happen (Renomaly, 2026-12-27: "All of them!"). It compares what's
/// known now with a moment ago and saves nothing, so results from before EstateKeeper was started stay what they are.
/// </summary>
public sealed class MomentWatch
{
    // A harvest that's older has only come back with other saved data.
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);

    private Dictionary<Guid, EntryOutcome>? outcomes;
    private bool harvested;

    /// <summary>Gets what has happened since the last look. The first look only takes note.</summary>
    /// <param name="entries">All entries.</param>
    /// <param name="harvests">What the gardens gave, or null when nothing is known.</param>
    /// <param name="cycle">When the entry period of the lottery that runs now started.</param>
    /// <param name="now">The time in the gardens.</param>
    public IReadOnlyList<Moment> Look(IEnumerable<LotteryEntry> entries, HarvestLog? harvests, DateTimeOffset cycle, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entries);
        List<Moment> all = [];
        Dictionary<Guid, EntryOutcome> found = [];
        foreach (var entry in entries)
        {
            found[entry.Id] = entry.Outcome;
            if (outcomes is null)
            {
                continue;
            }

            // A win at the placard can be the first that EstateKeeper hears of an entry.
            var known = outcomes.TryGetValue(entry.Id, out var before);
            if (known ? before == EntryOutcome.Entered : entry.Outcome == EntryOutcome.Won && entry.CycleStart == cycle)
            {
                switch (entry.Outcome)
                {
                    case EntryOutcome.Won or EntryOutcome.Claimed:
                        all.Add(new(MomentKind.Won) { Entry = entry });
                        break;
                    case EntryOutcome.Lost or EntryOutcome.Refunded:
                        all.Add(new(MomentKind.Lost) { Entry = entry });
                        break;
                }
            }
        }

        var has = harvests is { Crops.Count: > 0 };
        if (has && !harvested && outcomes is not null && harvests!.Latest is [var first, ..] && (now - first.At).Duration() <= Fresh)
        {
            all.Add(new(MomentKind.FirstHarvest) { Harvest = first });
        }

        (outcomes, harvested) = (found, has);
        return all;
    }
}
