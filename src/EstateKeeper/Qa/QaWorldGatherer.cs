// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// Stands in for Gather &amp; Chill in a pretend world. It takes one job at a time, gathers as the world's clock goes, and
/// waits for spots that appear later. A test can have it be busy, give up, or disappear.
/// </summary>
/// <param name="world">The world.</param>
internal sealed class QaWorldGatherer(GardenWorld world) : IGardenGatherer
{
    /// <summary>Who the world's books say it was.</summary>
    public const string Who = "Gather & Chill";

    // How many come out of one visit to a spot that only appears for a while. What the real one gives isn't known.
    private const int Visit = 8;

    // As long as one swing and the way to the next spot take.
    private static readonly TimeSpan Each = TimeSpan.FromSeconds(20);

    private readonly Dictionary<Guid, (GathererState State, string Says)> jobs = [];
    private readonly Dictionary<(uint Item, long Day, int From), int> visits = [];
    private Dictionary<uint, int> left = [];
    private Guid job;
    private DateTimeOffset at;
    private bool there = true, busy, silent;
    private int? gives, stays;

    /// <summary>Gets how many jobs it was given.</summary>
    public int Jobs => jobs.Count;

    /// <summary>Gets a value indicating whether it's at work for EstateKeeper.</summary>
    public bool Works => there && jobs.GetValueOrDefault(job).State == GathererState.Running;

    /// <inheritdoc/>
    public string? Missing => there ? null : Who;

    /// <summary>Gets when a spot is there. These are the game's own times.</summary>
    /// <param name="item">The item.</param>
    public static IReadOnlyList<GatherTime> Times(uint item) => item switch
    {
        7760 => [new(19, 3)],
        7763 => [new(6, 3)],
        7766 or 7733 => [new(5, 3)],
        7724 => [new(13, 3)],
        7734 => [new(9, 3)],
        13765 => [new(2, 2), new(14, 2)],
        13767 or 13768 => [new(10, 2), new(22, 2)],
        _ => [],
    };

    /// <summary>Says how it behaves from now on.</summary>
    /// <param name="words">
    /// "works"; "busy": it takes no job; "gone": it isn't there any more; "gives up 5" and "gone 5": that happens after five
    /// more things; "silent": it never brings anything; "player stops": somebody presses its own Stop button.
    /// </param>
    /// <returns>Why not, or null.</returns>
    public string? Behave(string? words)
    {
        Work();
        var parts = (words ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var number = parts.Length > 1 && int.TryParse(parts[^1], out var n) && n >= 0 ? n : (int?)null;
        if (words == "player stops")
        {
            End(GathererState.Cancelled, "Stopped in Gather n Chill");
            return null;
        }

        (there, busy, silent, gives, stays) = (true, false, false, null, null);
        switch (parts)
        {
            case ["works"]:
                return null;
            case ["busy"]:
                busy = true;
                return null;
            case ["silent"]:
                silent = true;
                return null;
            case ["gone"]:
                Vanish();
                return null;
            case ["gone", _] when number is not null:
                stays = number;
                return null;
            case ["gives", "up", _] when number is not null:
                gives = number;
                return null;
            default:
                return "say works, busy, silent, gone, gone 5, gives up 5 or player stops";
        }
    }

    /// <inheritdoc/>
    public bool Can(uint item) => there && world.Shops.TryGetValue(item, out var offer) && offer.Gathered;

    /// <inheritdoc/>
    public (Guid? Job, string Says) Start(IReadOnlyList<GatherLine> lines)
    {
        if (!there || busy || Works)
        {
            return (null, "Gather n Chill is busy");
        }

        if (lines.Count == 0 || lines.Any(l => l.Count <= 0 || !Can(l.Item)))
        {
            return (null, "No gathering route for an item");
        }

        (job, at) = (Guid.NewGuid(), world.Now);
        left = lines.ToDictionary(l => l.Item, l => l.Count);
        jobs[job] = (GathererState.Running, $"Gathering {lines.Count} items");
        return (job, jobs[job].Says);
    }

    /// <inheritdoc/>
    public (GathererState State, string Says)? Look(Guid job)
    {
        Work();
        return !there ? null : jobs.TryGetValue(job, out var stands) ? stands : (GathererState.Unknown, "Unknown job");
    }

    /// <inheritdoc/>
    public void Stop(Guid job)
    {
        Work();
        if (job == this.job)
        {
            End(GathererState.Cancelled, "Cancelled by EstateKeeper");
        }
    }

    // What has come in since it was last looked at.
    private void Work()
    {
        while (Works && at + Each <= world.Now)
        {
            at += Each;
            if (silent || Next() is not { } item)
            {
                continue;
            }

            if (stays == 0)
            {
                Vanish();
            }
            else if (gives == 0 || (world.Room == 0 && !world.Bags.ContainsKey(item)))
            {
                End(GathererState.Failed, "Nothing left to gather on the enabled routes");
            }
            else
            {
                world.Gather(Who, item, 1);
                (stays, gives) = (stays - 1, gives - 1);
                if (Times(item).FirstOrDefault(t => t.IsUp(at)) is { } spot)
                {
                    visits[Of(item, spot)] = visits.GetValueOrDefault(Of(item, spot)) + 1;
                }

                if (--left[item] == 0)
                {
                    left.Remove(item);
                }

                if (left.Count == 0)
                {
                    End(GathererState.Succeeded, "Gathered everything");
                }
            }
        }
    }

    // A spot that's there only now goes first, as with the real one. While all of them are away it waits.
    private uint? Next() => left.Keys.OrderBy(i => Times(i).Count == 0)
        .Where(i => Times(i) is var times && (times.Count == 0 || (times.FirstOrDefault(t => t.IsUp(at)) is { } spot && visits.GetValueOrDefault(Of(i, spot)) < Visit)))
        .Select(i => (uint?)i).FirstOrDefault();

    private (uint Item, long Day, int From) Of(uint item, GatherTime spot) => (item, (at.ToUnixTimeSeconds() - (long)(spot.From * GatherTime.Hour.TotalSeconds)) / (long)(24 * GatherTime.Hour.TotalSeconds), spot.From);

    private void End(GathererState state, string says)
    {
        if (jobs.GetValueOrDefault(job).State == GathererState.Running)
        {
            jobs[job] = (state, says);
        }
    }

    private void Vanish()
    {
        End(GathererState.Cancelled, "Switched off");
        there = false;
    }
}
#endif
