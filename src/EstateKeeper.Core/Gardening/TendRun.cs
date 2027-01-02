namespace EstateKeeper.Core.Gardening;

/// <summary>Why automatic gardening ended.</summary>
public enum TendEnd
{
    /// <summary>It hasn't.</summary>
    None,

    /// <summary>Everything is done.</summary>
    Done,

    /// <summary>The player pressed Stop.</summary>
    Stopped,

    /// <summary>The player moved their character.</summary>
    Moved,

    /// <summary>A fight started.</summary>
    Fight,

    /// <summary>The player isn't at the garden any more.</summary>
    Left,

    /// <summary>There's no room in the player's bags for a harvest.</summary>
    BagsFull,

    /// <summary>The game didn't answer.</summary>
    NoAnswer,

    /// <summary>There's no way to the next bed.</summary>
    TooFar,

    /// <summary>The next bed is too far away, and there's no plugin that walks for EstateKeeper.</summary>
    CantWalk,

    /// <summary>The game allows no more planting or harvesting for today.</summary>
    EnoughToday,
}

/// <summary>How far one step is.</summary>
public enum TendStand
{
    /// <summary>It's still to come.</summary>
    Waiting,

    /// <summary>It's being done.</summary>
    Now,

    /// <summary>It's done.</summary>
    Done,

    /// <summary>The bed wasn't as expected, so nothing was done to it.</summary>
    LeftAlone,
}

/// <summary>How the work on a bed goes.</summary>
public enum TendReply
{
    /// <summary>It's being worked on.</summary>
    Busy,

    /// <summary>The game says it's done.</summary>
    Done,

    /// <summary>Another crop grows in it, or it's in another state than expected.</summary>
    NotAsExpected,

    /// <summary>There's no room in the player's bags.</summary>
    BagsFull,
}

/// <summary>What works in the garden: the game itself, or a pretend garden of a test.</summary>
public interface IGardenHands
{
    /// <summary>Gets why the work can't go on, or <see cref="TendEnd.None"/>. Asked while a bed is worked on.</summary>
    TendEnd Hindered { get; }

    /// <summary>
    /// Starts on a bed: walks to it and looks at it. Nothing is done to it before <see cref="Work"/>. All beds of a patch stand at the
    /// same place in the game, so the bed is found by its number (<see cref="BedMark"/>) and never by where it is.
    /// </summary>
    void Begin(TendStep step);

    /// <summary>Goes on with the bed it began on.</summary>
    TendReply Work();

    /// <summary>Stops walking and closes the bed's menu.</summary>
    void LetGo();
}

/// <summary>One step and how far it is.</summary>
public sealed class TendItem(TendStep step)
{
    /// <summary>Gets the step.</summary>
    public TendStep Step => step;

    /// <summary>Gets how far it is.</summary>
    public TendStand Stand { get; internal set; }
}

/// <summary>
/// Works through what there is to do in a garden, one bed at a time. The player can pause and stop it, or take over by
/// moving; it also stops for a fight, when the bags are full and when the game doesn't answer. It writes nothing down about
/// the beds: what the game says while it works is recorded as it is when the player does the same. How far it got is kept
/// in a <see cref="Round"/>.
/// </summary>
public sealed class TendRun
{
    /// <summary>How long a bed may take, with the walk to it, before the game counts as not answering.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    // A patch that's planted in halves takes the most: harvest and plant one half, then the other, and then fertilize both.
    private const int Turns = 5;

    private readonly IGardenHands hands;
    private readonly List<TendItem> items;
    private readonly Func<IReadOnlyList<TendStep>?>? then;
    private int asks;
    private bool asking;
    private DateTimeOffset since;

    /// <summary>Initializes a new instance of the <see cref="TendRun"/> class.</summary>
    /// <param name="hands">What does the work.</param>
    /// <param name="steps">What there is to do, in order.</param>
    /// <param name="then">Asked when all of that is done or only what awaits it is left (<see cref="TendStep.Awaits"/>): what there is to do now, with the seeds that were just harvested. Null while nobody knows yet, and then the work waits. It's asked again when that gave more to do: beds that were looked at first may have crops to harvest, and those that stayed beside them come last.</param>
    public TendRun(IGardenHands hands, IReadOnlyList<TendStep> steps, Func<IReadOnlyList<TendStep>?>? then = null)
    {
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(steps);
        this.hands = hands;
        this.then = then;
        asks = then is null ? 0 : steps.Any(s => s.Job == TendJob.Look) ? Turns + 1 : Turns;
        items = [.. steps.Select(s => new TendItem(s))];
    }

    /// <summary>Gets the steps.</summary>
    public IReadOnlyList<TendItem> Items => items;

    /// <summary>Gets the step that's being done, or that comes next while it's paused. Null once it ended.</summary>
    public TendItem? Current => End != TendEnd.None ? null : Items.FirstOrDefault(i => i.Stand is TendStand.Now) ?? Items.FirstOrDefault(i => i.Stand is TendStand.Waiting);

    /// <summary>Gets which step that is, from 1.</summary>
    public int Number => Current is { } now ? Items.TakeWhile(i => i != now).Count() + 1 : Items.Count;

    /// <summary>Gets a value indicating whether the player asked it to pause. The bed it's at is finished first.</summary>
    public bool Pausing { get; private set; }

    /// <summary>Gets a value indicating whether it waits for the player.</summary>
    public bool Paused => Pausing && End == TendEnd.None && Items.All(i => i.Stand != TendStand.Now);

    /// <summary>Gets why it ended.</summary>
    public TendEnd End { get; private set; }

    /// <summary>Gets when it ended.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Goes on with the work. Called every frame.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (End != TendEnd.None || Paused)
        {
            return;
        }

        if (!asking && Current is null)
        {
            Finish(TendEnd.Done, now);
            return;
        }

        if (hands.Hindered is not TendEnd.None and var why)
        {
            Finish(why, now);
            return;
        }

        if (asking)
        {
            Ask(now);
            return;
        }

        // Nothing is planted in a bed that turned out to be another than expected. Only a seed that this very work planted
        // for a moment is pulled out.
        var item = Current!;
        if ((item.Step.Job is TendJob.Plant or TendJob.Lend or TendJob.Remove && Items.Any(i => i.Step.Bed == item.Step.Bed && i.Stand == TendStand.LeftAlone))
            || (item.Step.Job == TendJob.Remove && !Items.Any(i => i.Step.Bed == item.Step.Bed && i is { Step.Job: TendJob.Lend, Stand: TendStand.Done })))
        {
            Next(TendStand.LeftAlone);
            return;
        }

        if (item.Stand == TendStand.Waiting)
        {
            (item.Stand, since) = (TendStand.Now, now);
            hands.Begin(item.Step);
            return;
        }

        switch (hands.Work())
        {
            case TendReply.Done:
                Next(TendStand.Done);
                break;
            case TendReply.NotAsExpected:
                Next(TendStand.LeftAlone);
                break;
            case TendReply.BagsFull:
                Finish(TendEnd.BagsFull, now);
                break;
            case TendReply.Busy when now - since > Patience:
                Finish(TendEnd.NoAnswer, now);
                break;
        }

        void Next(TendStand stand)
        {
            item.Stand = stand;
            hands.LetGo();
            since = now;
            Ask(now);
        }
    }

    // What waited for the harvest is decided now.
    private void Ask(DateTimeOffset now)
    {
        asking = false;
        while (Current is null or { Step.Awaits: true } && asks > 0)
        {
            if (then!() is not { } more)
            {
                asking = now - since <= Patience;
                if (asking)
                {
                    return;
                }

                // Without an answer it leaves the rest as it is.
                more = [];
                asks = 1;
            }

            asks--;
            items.RemoveAll(i => i.Stand == TendStand.Waiting && (i.Step.Awaits || i.Step.Job is TendJob.Plant or TendJob.Lend or TendJob.Remove || more.Any(s => s.Bed == i.Step.Bed && s.Job == i.Step.Job)));
            items.AddRange(more.Where(s => items.All(i => i.Step.Bed != s.Bed || i.Stand != TendStand.LeftAlone)).Select(s => new TendItem(s)));
            if (more.Count == 0)
            {
                break;
            }
        }

        if (Current is null)
        {
            Finish(TendEnd.Done, now);
        }
    }

    /// <summary>Waits once the bed it's at is finished.</summary>
    public void Pause() => Pausing = End == TendEnd.None;

    /// <summary>Goes on after a pause.</summary>
    public void Resume() => Pausing = false;

    /// <summary>Stops at once. What's done stays done.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="why">Why.</param>
    public void Stop(DateTimeOffset now, TendEnd why = TendEnd.Stopped)
    {
        if (End == TendEnd.None)
        {
            Finish(why, now);
        }
    }

    private void Finish(TendEnd end, DateTimeOffset now)
    {
        foreach (var item in Items.Where(i => i.Stand == TendStand.Now))
        {
            item.Stand = TendStand.Waiting;
        }

        (End, EndedAt, Pausing, asking) = (end, now, false, false);
        hands.LetGo();
    }
}
