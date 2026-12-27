namespace EstateKeeper.Core.Gardening;

/// <summary>A seed or a soil to gather.</summary>
/// <param name="Item">The item.</param>
/// <param name="Count">How many more.</param>
public sealed record GatherLine(uint Item, int Count);

/// <summary>How a job stands that another plugin gathers. The numbers are Gather &amp; Chill's own.</summary>
public enum GathererState
{
    /// <summary>It doesn't know the job, or not any more.</summary>
    Unknown = 0,

    /// <summary>It gathers, or waits for a spot that appears later.</summary>
    Running = 1,

    /// <summary>It has stopped, and is still on the way or at a spot.</summary>
    Stopping = 2,

    /// <summary>It has everything.</summary>
    Succeeded = 3,

    /// <summary>It gave up.</summary>
    Failed = 4,

    /// <summary>Somebody stopped it.</summary>
    Cancelled = 5,
}

/// <summary>Why an order ended.</summary>
public enum GatherEnd
{
    /// <summary>Everything is there.</summary>
    Done,

    /// <summary>The player stopped it in EstateKeeper.</summary>
    Stopped,

    /// <summary>The other plugin gave up, or was stopped there.</summary>
    Short,

    /// <summary>The other plugin isn't there any more.</summary>
    Gone,

    /// <summary>Nothing was gathered for a long time.</summary>
    Stuck,
}

/// <summary>
/// One order for seeds and soils that another plugin gathers (specification approved by Renomaly, 2026-12-26). What has been
/// gathered is counted in the player's own bags, and never taken from what the other plugin says.
/// </summary>
public sealed class GatherOrder
{
    /// <summary>
    /// How long nothing may come in before it's given up. The rarest spots appear once in 70 minutes, so two of their visits
    /// have gone by without anything then.
    /// </summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(150);

    /// <summary>How long the other plugin may take to put its hands down after it was stopped.</summary>
    public static readonly TimeSpan Settles = TimeSpan.FromMinutes(2);

    private readonly Dictionary<uint, int> had;
    private DateTimeOffset cameAt;
    private DateTimeOffset? stoppedAt;
    private GatherEnd ends;

    /// <summary>Initializes a new instance of the <see cref="GatherOrder"/> class.</summary>
    /// <param name="lines">What it's for.</param>
    /// <param name="bags">How many of an item are in the player's bags.</param>
    /// <param name="now">The time now.</param>
    public GatherOrder(IReadOnlyList<GatherLine> lines, Func<uint, int> bags, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(bags);
        Lines = lines;
        had = lines.ToDictionary(l => l.Item, l => bags(l.Item));
        (StartedAt, cameAt) = (now, now);
    }

    /// <summary>Gets what it's for.</summary>
    public IReadOnlyList<GatherLine> Lines { get; }

    /// <summary>Gets when it began.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>Gets how many things it's for.</summary>
    public int Wanted => Lines.Sum(l => l.Count);

    /// <summary>Gets how many of them have come in.</summary>
    public int Got { get; private set; }

    /// <summary>Gets a value indicating whether it was stopped and the other plugin is still putting its hands down.</summary>
    public bool Stopping => stoppedAt is not null && End is null;

    /// <summary>Gets why it ended, or null while it goes on.</summary>
    public GatherEnd? End { get; private set; }

    /// <summary>Gets what the other plugin said when it gave up.</summary>
    public string Says { get; private set; } = string.Empty;

    /// <summary>Gets how many of an item have come in, and never more than it's for.</summary>
    /// <param name="item">The item.</param>
    /// <param name="bags">How many of an item are in the player's bags.</param>
    public int Of(uint item, Func<uint, int> bags)
    {
        ArgumentNullException.ThrowIfNull(bags);
        return Lines.FirstOrDefault(l => l.Item == item) is { } line ? Math.Clamp(bags(item) - had[item], 0, line.Count) : 0;
    }

    /// <summary>The player stops it.</summary>
    /// <param name="now">The time now.</param>
    /// <returns>Whether the other plugin has to be told.</returns>
    public bool Stop(DateTimeOffset now) => Ask(GatherEnd.Stopped, now);

    /// <summary>Goes on with it.</summary>
    /// <param name="state">How the job stands with the other plugin, or null when that isn't there any more.</param>
    /// <param name="says">What it says about it.</param>
    /// <param name="bags">How many of an item are in the player's bags.</param>
    /// <param name="now">The time now.</param>
    /// <returns>Whether the other plugin has to be told to stop.</returns>
    public bool Follow(GathererState? state, string says, Func<uint, int> bags, DateTimeOffset now)
    {
        if (End is not null)
        {
            return false;
        }

        var got = Lines.Sum(l => Of(l.Item, bags));
        if (got > Got)
        {
            cameAt = now;
        }

        // Something that was used or put away meanwhile was gathered all the same.
        Got = Math.Max(Got, got);
        var all = got == Wanted;
        if (state is GathererState.Running)
        {
            return stoppedAt is { } at ? Over(now - at > Settles, ends, says)
                : all ? Ask(GatherEnd.Done, now)
                : now - cameAt > Patience && Ask(GatherEnd.Stuck, now);
        }

        if (state is GathererState.Stopping)
        {
            // Whoever stopped it, it's over once the player can move again.
            stoppedAt ??= Begin(all ? GatherEnd.Done : GatherEnd.Short, now);
            return Over(now - stoppedAt > Settles, ends, says);
        }

        return Over(true, all ? GatherEnd.Done : stoppedAt is not null ? ends : state is null ? GatherEnd.Gone : GatherEnd.Short, says);
    }

    private DateTimeOffset Begin(GatherEnd why, DateTimeOffset now)
    {
        ends = why;
        return now;
    }

    private bool Ask(GatherEnd why, DateTimeOffset now)
    {
        if (End is not null || stoppedAt is not null)
        {
            return false;
        }

        stoppedAt = Begin(why, now);
        return true;
    }

    // Never has the other plugin told anything.
    private bool Over(bool over, GatherEnd why, string says)
    {
        if (over)
        {
            (End, Says) = (why, says);
        }

        return false;
    }
}
