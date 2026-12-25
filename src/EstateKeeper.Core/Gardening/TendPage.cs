using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>One bed in the list of what automatic gardening does.</summary>
/// <param name="Step">What's done to it.</param>
/// <param name="Name">The bed, such as "Bed 3".</param>
/// <param name="Crop">The crop in it.</param>
/// <param name="Stand">How far it is.</param>
/// <param name="Word">The same in a word, such as "watered", or nothing while it's still to come.</param>
public sealed record TendRow(TendStep Step, string Name, string Crop, TendStand Stand, string Word);

/// <summary>The beds the same is done to.</summary>
/// <param name="Name">"Water", "Harvest" or "Fertilize".</param>
/// <param name="Rows">The beds, in order.</param>
public sealed record TendGroup(string Name, IReadOnlyList<TendRow> Rows);

/// <summary>What automatic gardening did, once it ended.</summary>
/// <param name="Name">When it ended, such as "Done at 7:22 PM".</param>
/// <param name="Why">Why it ended early, or nothing.</param>
/// <param name="Jobs">What it did.</param>
public sealed record TendResult(string Name, string Why, IReadOnlyList<GardenJob> Jobs);

/// <summary>
/// What the pages say while EstateKeeper gardens and after it, in the words of the mock-ups Renomaly approved on 24
/// December 2026.
/// </summary>
/// <param name="run">The work.</param>
/// <param name="page">What there is to say about the garden.</param>
public sealed class TendPage(TendRun run, GardenPage page)
{
    /// <summary>The button that starts it.</summary>
    public const string Press = "Tend the garden";

    /// <summary>The button that goes to a home first.</summary>
    public const string TravelFirst = "Travel and tend";

    /// <summary>What else ends it.</summary>
    public const string AlsoStops = "It also stops for a fight or when your bags are full.";

    // The same in a small window, while it works.
    private const string TakeOver = "Move to take over";

    /// <summary>Gets what it does now, such as "Watering bed 3".</summary>
    public string Title => run.Paused || run.Current is not { } item ? "Paused" : $"{Doing(item.Step.Job)} {WhereOf([item.Step])}";

    /// <summary>Gets the line under that.</summary>
    public string Line
    {
        get
        {
            var count = $"{run.Number} of {run.Items.Count}";
            return run.Paused && run.Current is { } next ? $"{Doing(next.Step.Job)} {WhereOf([next.Step])} comes next, {count}."
                : run.Pausing ? $"{count}. It waits once this one is done."
                : $"{count}. Move your character or press Stop to take over.";
        }
    }

    /// <summary>Gets what fits beside Stop and Pause in a small window.</summary>
    public string Short =>
        run.Paused ? run.Current is { } next ? $"Next: {WhereOf([next.Step])}" : "Paused"
        : run.Pausing ? "Waits after this one"
        : TakeOver;

    /// <summary>Gets the line for a small window, such as "2 of 7 in Amberdome".</summary>
    /// <param name="home">The home's name.</param>
    public string LineAt(string home) => $"{run.Number} of {run.Items.Count} in {home}";

    /// <summary>Gets how much is done, being done and still to do, for the bar.</summary>
    public (int Done, int Now, int Left) Parts
    {
        get
        {
            var done = run.Items.Count(i => i.Stand is TendStand.Done or TendStand.LeftAlone);
            var now = run.Items.Count(i => i.Stand == TendStand.Now);
            return (done, now, run.Items.Count - done - now);
        }
    }

    /// <summary>Gets the beds, by what's done to them.</summary>
    public IReadOnlyList<TendGroup> Groups => [.. run.Items
        .GroupBy(i => i.Step.Job)
        .Select(g => new TendGroup(Order(g.Key), [.. g.Select(i => new TendRow(i.Step, NameOf(i.Step), CropOf(i.Step), i.Stand, Word(i)))]))];

    /// <summary>Gets what it did, or null while it works.</summary>
    public TendResult? Result
    {
        get
        {
            if (run is not { End: not TendEnd.None and var end, EndedAt: { } at })
            {
                return null;
            }

            List<GardenJob> jobs = [];
            foreach (var group in run.Items.Where(i => i.Stand == TendStand.Done).GroupBy(i => i.Step.Job))
            {
                var beds = group.Select(i => i.Step).ToList();
                jobs.Add(new(Spots(beds), $"{HeaderWords.Capital(Did(group.Key))} {WhereOf(beds)}", CropsOf(beds), new(string.Empty, Tone.Plain)));
            }

            if (Alone is { Count: > 0 } alone)
            {
                jobs.Add(new(Spots(alone), $"Left {WhereOf(alone)} alone", HaveALook(alone), new(string.Empty, Tone.Attention)));
            }

            return new($"{(end == TendEnd.Done ? "Done" : "Stopped")} {page.Clock.When(at)}", Why(end), jobs);
        }
    }

    /// <summary>Gets what went wrong that the player has to see to, in a sentence or two for chat, or nothing.</summary>
    public string Trouble
    {
        get
        {
            var why = run.End is TendEnd.BagsFull or TendEnd.NoAnswer ? Why(run.End) : string.Empty;
            var left = Alone is { Count: > 0 } alone ? $"EstateKeeper left {WhereOf(alone)} alone. {HaveALook(alone)}" : string.Empty;
            return $"{why} {left}".Trim();
        }
    }

    private List<TendStep> Alone => [.. run.Items.Where(i => i.Stand == TendStand.LeftAlone).Select(i => i.Step).DistinctBy(s => s.Bed)];

    /// <summary>Gets a bed's step while it's worked on or just done, or null.</summary>
    public TendRow? RowOf(BedSpot spot)
    {
        ArgumentNullException.ThrowIfNull(spot);
        return run.End != TendEnd.None ? null : run.Items
            .Where(i => i.Step.Bed == spot.Bed && i.Stand != TendStand.Waiting)
            .Select(i => new TendRow(i.Step, NameOf(i.Step), CropOf(i.Step), i.Stand, Word(i)))
            .LastOrDefault();
    }

    /// <summary>Says what's being done to a bed, such as "Watering now", or what just was, such as "Just watered".</summary>
    public static string NoteOf(TendRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Stand switch
        {
            TendStand.Now => $"{Doing(row.Step.Job)} now",
            TendStand.LeftAlone => "Left alone",
            _ => $"Just {Did(row.Step.Job)}",
        };
    }

    private static string Doing(TendJob job) => job switch { TendJob.Water => "Watering", TendJob.Harvest => "Harvesting", _ => "Fertilizing" };

    private static string Order(TendJob job) => job switch { TendJob.Water => "Water", TendJob.Harvest => "Harvest", _ => "Fertilize" };

    private static string Did(TendJob job) => job switch { TendJob.Water => "watered", TendJob.Harvest => "harvested", _ => "fertilized" };

    private static string Word(TendItem item) => item.Stand switch
    {
        TendStand.Now => "now",
        TendStand.Done => Did(item.Step.Job),
        TendStand.LeftAlone => "left alone",
        _ => string.Empty,
    };

    private static string Why(TendEnd end) => end switch
    {
        TendEnd.Moved => "You moved your character, so the rest is yours.",
        TendEnd.Fight => "A fight started.",
        TendEnd.Left => "You left the garden.",
        TendEnd.BagsFull => "Your bags are full. Make some room and start again.",
        TendEnd.NoAnswer => "The game didn't answer in time. Start again to do the rest.",
        _ => string.Empty,
    };

    private static string HaveALook(List<TendStep> alone) => $"{(alone.Count == 1 ? "It wasn't" : "They weren't")} as expected. Have a look at {(alone.Count == 1 ? "it" : "them")}.";

    private string NameOf(TendStep step) => page.NameOf(Spots([step])[0]) + (page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1 && !step.Pot ? $", patch {step.Planter.Number}" : string.Empty);

    private string CropOf(TendStep step) => step.Crop is { } crop ? page.NameOf(crop) : "Unknown crop";

    private string CropsOf(IEnumerable<TendStep> steps) => GoalWords.Listed([.. steps.Select(CropOf).Distinct()]);

    private string WhereOf(IEnumerable<TendStep> steps) => page.Where(Spots(steps));

    private List<BedSpot> Spots(IEnumerable<TendStep> steps) => [.. steps.Select(s => new BedSpot(s.Planter, s.Bed, BedReading.Of(s.Bed, page.Clock.Now)))];
}
