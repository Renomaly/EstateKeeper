using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>How far one step of a round got. Saved as numbers: never renumber them.</summary>
public enum RoundMark
{
    /// <summary>It wasn't started.</summary>
    Waiting = 0,

    /// <summary>It was started, and the game didn't say yet that it's done. When the round breaks off there, nobody knows.</summary>
    Begun = 1,

    /// <summary>The game said it's done.</summary>
    Done = 2,

    /// <summary>The bed is left alone: it wasn't as expected, or the player said so.</summary>
    LeftAlone = 3,
}

/// <summary>One step of a round. Saved.</summary>
public sealed class RoundStep
{
    /// <summary>Gets or sets what it's planted in.</summary>
    public PlanterKind Kind { get; set; }

    /// <summary>Gets or sets the patch's or flowerpot's number.</summary>
    public int Patch { get; set; } = 1;

    /// <summary>Gets or sets the bed's number.</summary>
    public int Bed { get; set; } = 1;

    /// <summary>Gets or sets what is done to it.</summary>
    public TendJob Job { get; set; }

    /// <summary>Gets or sets the crop in it, or the one it gets. 0 when it isn't known.</summary>
    public int Crop { get; set; }

    /// <summary>Gets or sets the soil item it gets, or 0.</summary>
    public uint Soil { get; set; }

    /// <summary>Gets or sets how far it is.</summary>
    public RoundMark Mark { get; set; }

    /// <summary>Gets or sets when it got that far, or null while it waits.</summary>
    public DateTimeOffset? At { get; set; }

    /// <summary>Gets or sets how many seeds, or fertilizers, the player had when it was started.</summary>
    public int Had { get; set; }

    /// <summary>Gets or sets how much of the soil they had then.</summary>
    public int HadSoil { get; set; }

    /// <summary>Gets or sets a value indicating whether the bed was found empty with a seed or soil gone. That stays so when the player gets new ones, until they decide.</summary>
    public bool Lost { get; set; }
}

/// <summary>
/// One round through a garden, written down as it goes: "Persistent progress after confirmed actions" (Renomaly,
/// 2026-12-26). It's saved whenever a step is started or done, so after a lost connection it's known what was done, what
/// wasn't, and which one step isn't certain. Saved.
/// </summary>
public sealed class Round
{
    /// <summary>Gets or sets the home it's at.</summary>
    public Guid Home { get; set; }

    /// <summary>Gets or sets the character who tended the garden, or 0 while nobody knows. Its seeds and soils came out of their bags.</summary>
    public ulong Character { get; set; }

    /// <summary>Gets or sets when it started.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Gets or sets when it broke off, once it goes on; null before that.</summary>
    public DateTimeOffset? BrokeAt { get; set; }

    /// <summary>Gets or sets a value indicating whether the player ended it themselves. Then there's nothing to tell them about it.</summary>
    public bool Ended { get; set; }

    /// <summary>Gets or sets its steps, in the order they came up.</summary>
    public List<RoundStep> Steps { get; set; } = [];

    /// <summary>Gets when it was last at work.</summary>
    internal DateTimeOffset LastAt => Steps.Max(s => s.At) ?? StartedAt;

    /// <summary>Writes down how far the work is. Called after every <see cref="TendRun.Tick"/>, so that a step is saved before the game is told to do it.</summary>
    /// <param name="run">The work.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="now">The time now.</param>
    /// <returns>Whether there's something new to save.</returns>
    public bool Follow(TendRun run, Func<uint, int> held, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(held);
        var found = false;
        foreach (var (step, stand) in run.Items.Where(i => i.Step.Job != TendJob.Look).Select(i => (i.Step, i.Stand)))
        {
            var known = Steps.Find(s => Same(s, step.Planter, step.Bed) && s.Job == step.Job);
            if (known is null)
            {
                known = new() { Kind = step.Planter.Kind, Patch = step.Planter.Number, Bed = step.Bed.Number, Job = step.Job };
                Steps.Add(known);
                found = true;
            }

            var mark = stand switch { TendStand.Now => RoundMark.Begun, TendStand.Done => RoundMark.Done, TendStand.LeftAlone => RoundMark.LeftAlone, _ => RoundMark.Waiting };
            if (known.Mark == RoundMark.Waiting)
            {
                (known.Crop, known.Soil) = (step.Crop?.Id ?? 0, step.Soil);
            }

            // A step the work was at when it ended waits again there. Here it stays one that nobody is sure of.
            if (mark == RoundMark.Waiting || mark == known.Mark)
            {
                continue;
            }

            if (mark == RoundMark.Begun)
            {
                var item = step.Job == TendJob.Fertilize ? TendPlan.Fertilizer : step.Crop?.Seed ?? 0;
                (known.Crop, known.Soil) = (step.Crop?.Id ?? 0, step.Soil);
                (known.Had, known.HadSoil) = (Uses(step.Job) ? held(item) : 0, Plants(step.Job) ? held(step.Soil) : 0);
            }

            (known.Mark, known.At, known.Lost) = (mark, now, false);
            found = true;
        }

        return found;
    }

    /// <summary>
    /// Gets whether nobody is sure what became of a bed, because the round broke off there. Until its own character looks at
    /// it, nobody else plants there.
    /// </summary>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    public bool Unsure(Planter planter, Bed bed)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(bed);
        return Steps.Exists(s => s.Mark == RoundMark.Begun && Uses(s.Job) && Same(s, planter, bed));
    }

    /// <summary>Notes that a round that broke off goes on.</summary>
    public void GoOn() => BrokeAt = Steps.Count > 0 ? LastAt : null;

    /// <summary>
    /// Notes which beds were found empty with a seed or soil gone, and since when the crop grows that the round had planted
    /// after all.
    /// </summary>
    /// <param name="check">How it compares with the garden.</param>
    /// <returns>Whether there's something new to save.</returns>
    public static bool Settle(RoundCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var found = check.Asks.Where(b => !b.Step.Lost).ToList();
        found.ForEach(b => b.Step.Lost = true);

        // It was empty when the round came to it. A seed less isn't asked for here: the player may have got a new one since.
        var after = check.Beds.Where(b => b is { Fate: RoundFate.DoneAfterAll or RoundFate.Changed, Step: { Job: TendJob.Plant or TendJob.Lend, Mark: RoundMark.Begun, At: not null }, Bed: { PlantedAt: null, Look: BedLook.Well or BedLook.Wilting or BedLook.Ready } } && b.Bed.Crop == b.Step.Crop).ToList();
        after.ForEach(b => b.Planter.PlantedAfterAll(b.Bed.Number, b.Step.Soil, b.Step.At!.Value));
        return found.Count + after.Count > 0;
    }

    /// <summary>Notes that the work ended.</summary>
    /// <param name="why">Why.</param>
    /// <param name="check">How it compares with the garden, or null when the garden is gone.</param>
    /// <returns>Whether it has to be kept: the player didn't end it, or a seed or soil may be gone.</returns>
    public bool Close(TendEnd why, RoundCheck? check)
    {
        Ended = why is not (TendEnd.None or TendEnd.Left or TendEnd.NoAnswer);
        return !Ended || GiveUp(check);
    }

    /// <summary>The player doesn't want to go on with it. A bed that isn't settled is still kept, so that nothing is planted twice.</summary>
    /// <param name="check">How it compares with the garden, or null when the garden is gone.</param>
    /// <returns>Whether it has to be kept.</returns>
    public bool GiveUp(RoundCheck? check)
    {
        Ended = true;
        var open = check?.Beds.Where(b => b.Step.Mark == RoundMark.Begun && Uses(b.Step.Job) && b.Fate is RoundFate.Unseen or RoundFate.Unclear).Select(b => b.Step).ToList() ?? [];
        foreach (var step in open)
        {
            var (seeds, soils) = UsedSince(step);
            (step.Had, step.HadSoil) = (step.Had - seeds, step.HadSoil - soils);
        }

        Steps = open;
        return open.Count > 0;
    }

    /// <summary>The player decides about a bed that looking at it doesn't settle.</summary>
    /// <param name="bed">The bed.</param>
    /// <param name="again">Whether it's planted with another seed. Otherwise it's left as it is.</param>
    public void Decide(RoundBed bed, bool again)
    {
        ArgumentNullException.ThrowIfNull(bed);
        (bed.Step.Mark, bed.Step.Lost) = (again ? RoundMark.Waiting : RoundMark.LeftAlone, false);
    }

    /// <summary>Gets how many of the same seeds and soils the round used in other beds after a step. Those aren't missing.</summary>
    internal (int Seeds, int Soils) UsedSince(RoundStep step)
    {
        var since = Steps.Where(s => s.Mark == RoundMark.Done && (s.Job == step.Job || (Plants(s.Job) && Plants(step.Job))) && s.At > step.At).ToList();
        return (since.Count(s => step.Job == TendJob.Fertilize || s.Crop == step.Crop), since.Count(s => s.Soil == step.Soil));
    }

    /// <summary>Whether a job uses something up that the player has to buy or find again.</summary>
    internal static bool Uses(TendJob job) => Plants(job) || job == TendJob.Fertilize;

    /// <summary>Gets a value indicating whether a job plants a seed, for good or for a moment.</summary>
    internal static bool Plants(TendJob job) => job is TendJob.Plant or TendJob.Lend;

    /// <summary>Whether a step is about a bed.</summary>
    internal static bool Same(RoundStep step, Planter planter, Bed bed) => (step.Kind, step.Patch, step.Bed) == (planter.Kind, planter.Number, bed.Number);
}

/// <summary>What became of a bed of a round that broke off.</summary>
public enum RoundFate
{
    /// <summary>It hasn't been looked at since, so nothing is said or done about it.</summary>
    Unseen,

    /// <summary>It's as the round left it.</summary>
    AsLeft,

    /// <summary>The step that wasn't certain was done.</summary>
    DoneAfterAll,

    /// <summary>What's left to do there can still be done.</summary>
    Open,

    /// <summary>Something else grows in it now, or what the round planted is gone.</summary>
    Changed,

    /// <summary>It's empty, and yet a seed or soil is gone. Only the player can say whether another one is used.</summary>
    Unclear,
}

/// <summary>A bed of a round that broke off.</summary>
/// <param name="Planter">Its patch or flowerpot.</param>
/// <param name="Bed">The bed as it is now.</param>
/// <param name="Step">The step it stopped at, or the last one that was done.</param>
/// <param name="Fate">What became of it.</param>
/// <param name="Seeds">How many seeds fewer the player has than when that step was started.</param>
/// <param name="Soils">How much less of the soil.</param>
public sealed record RoundBed(Planter Planter, Bed Bed, RoundStep Step, RoundFate Fate, int Seeds = 0, int Soils = 0);

/// <summary>
/// Compares a round that broke off with the garden and the bags as they are now: "No automatic repetition of uncertain
/// actions. Rechecking beds before resuming. Protection against duplicate seed and soil consumption" (Renomaly,
/// 2026-12-26). What there is still to do isn't taken from the round but planned afresh, with what's in the bags; this
/// says which beds have to be looked at before that and which ones have to wait for the player.
/// </summary>
public sealed class RoundCheck
{
    private readonly HashSet<Bed> left;
    private readonly bool goesOn;

    /// <summary>Initializes a new instance of the <see cref="RoundCheck"/> class.</summary>
    /// <param name="round">The round.</param>
    /// <param name="garden">The garden it was in.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="goesOn">Whether it's going on. Before that, all of its beds have to be looked at.</param>
    public RoundCheck(Round round, Garden garden, Func<uint, int> held, bool goesOn = false)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(held);
        this.goesOn = goesOn;
        var brokeAt = goesOn ? round.BrokeAt ?? round.StartedAt : round.LastAt;
        left = [.. from planter in garden.Planters from bed in planter.Beds where round.Steps.Exists(s => s.Mark == RoundMark.LeftAlone && Round.Same(s, planter, bed)) select bed];
        Beds =
        [
            .. from planter in garden.Planters
               from bed in planter.Beds
               let steps = round.Steps.Where(s => Round.Same(s, planter, bed)).ToList()
               where steps.Count > 0 && !left.Contains(bed)
               select Of(planter, bed, steps, round, brokeAt, held),
        ];
    }

    /// <summary>Gets its beds, in the order of the garden.</summary>
    public IReadOnlyList<RoundBed> Beds { get; }

    /// <summary>Gets a value indicating whether every bed has been looked at since.</summary>
    public bool Looked => Beds.All(b => b.Fate != RoundFate.Unseen);

    /// <summary>Gets the beds the player has to decide about.</summary>
    public IReadOnlyList<RoundBed> Asks => [.. Beds.Where(b => b.Fate == RoundFate.Unclear)];

    /// <summary>Gets the beds to look at before anything else is done.</summary>
    /// <param name="indoors">Whether the player is inside, with the flowerpots.</param>
    public IReadOnlyList<TendStep> Looks(bool indoors) =>
        [.. Beds.Where(b => b.Fate == RoundFate.Unseen && b.Planter.Kind == PlanterKind.Flowerpot == indoors).Select(b => new TendStep(b.Planter, b.Bed, TendJob.Look, b.Bed.Growing))];

    /// <summary>Gets whether any of the work that is to be done is what this round left over.</summary>
    /// <param name="steps">What there is to do.</param>
    public bool Leaves(IReadOnlyList<TendStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return Beds.Any(b => b.Fate == RoundFate.Open && steps.Any(s => s.Bed == b.Bed && s.Job == b.Step.Job));
    }

    /// <summary>Gets whether no seed, soil or fertilizer may be used in a bed: it isn't settled, or it was left alone in this round.</summary>
    /// <param name="bed">The bed.</param>
    public bool Holds(Bed bed) =>
        left.Contains(bed) || Beds.Any(b => b.Bed == bed && (b.Fate == RoundFate.Unclear || (b.Fate == RoundFate.Unseen && (!goesOn || b.Step.Mark == RoundMark.Begun))));

    private static RoundBed Of(Planter planter, Bed bed, List<RoundStep> steps, Round round, DateTimeOffset brokeAt, Func<uint, int> held)
    {
        // A temporary seed that still stands is left to grow: only the work that planted it may pull it out again.
        var lent = steps.Find(s => s is { Job: TendJob.Lend, Mark: not RoundMark.Waiting });
        steps = lent is not null && steps.TrueForAll(s => s.Job != TendJob.Plant || s.Mark == RoundMark.Waiting) && (bed.Look != BedLook.Empty || lent.Mark != RoundMark.Done)
            ? [lent]
            : [.. steps.Where(s => s.Job is not (TendJob.Lend or TendJob.Remove))];

        // A bed that was to be harvested and planted may have been harvested by someone else, and be free by now.
        var step = steps.Where(s => s.Mark != RoundMark.Done).OrderBy(s => s.Job == TendJob.Plant).FirstOrDefault() ?? steps.MaxBy(s => s.At)!;
        if (step.Job == TendJob.Harvest && bed.Look == BedLook.Empty && steps.Find(s => s.Job == TendJob.Plant) is { } plant)
        {
            step = plant;
        }

        if (!(bed.SeenAt > (step.Mark == RoundMark.Waiting ? brokeAt : step.At)))
        {
            return new(planter, bed, step, RoundFate.Unseen);
        }

        var item = step.Job == TendJob.Fertilize ? TendPlan.Fertilizer : Crops.Find(step.Crop)?.Seed ?? 0;
        var begun = step.Mark == RoundMark.Begun;
        var used = round.UsedSince(step);
        var seeds = begun && Round.Uses(step.Job) ? Math.Max(0, step.Had - held(item) - used.Seeds) : 0;
        var soils = begun && Round.Plants(step.Job) ? Math.Max(0, step.HadSoil - held(step.Soil) - used.Soils) : 0;
        return new(planter, bed, step, Fate(), seeds, soils);

        RoundFate Fate()
        {
            var empty = bed.Look == BedLook.Empty;
            var same = !empty && bed.Look != BedLook.Dead && (bed.Crop == step.Crop || step.Crop == 0);
            return step.Job switch
            {
                TendJob.Plant or TendJob.Lend when step.Mark == RoundMark.Done => same ? RoundFate.AsLeft : RoundFate.Changed,
                TendJob.Plant or TendJob.Lend when empty => step.Lost || seeds + soils > 0 ? RoundFate.Unclear : RoundFate.Open,

                // The crop it was to get grows there. A seed less in the bags says it was this round that planted it.
                TendJob.Plant or TendJob.Lend => begun && same && seeds > 0 ? RoundFate.DoneAfterAll : RoundFate.Changed,
                TendJob.Harvest when empty => step.Mark == RoundMark.Done ? RoundFate.AsLeft : begun ? RoundFate.DoneAfterAll : RoundFate.Changed,
                TendJob.Harvest => step.Mark != RoundMark.Done && same && bed.Look == BedLook.Ready ? RoundFate.Open : RoundFate.Changed,
                _ when !same => RoundFate.Changed,
                _ when step.Mark == RoundMark.Done => RoundFate.AsLeft,

                // Water costs nothing, so a crop is rather watered twice than not at all.
                TendJob.Water => begun && bed.WateredAt >= step.At ? RoundFate.DoneAfterAll : RoundFate.Open,
                _ => seeds > 0 ? RoundFate.DoneAfterAll : RoundFate.Open,
            };
        }
    }
}

/// <summary>What the page says about a round that broke off, as drawn on 26 December 2026.</summary>
/// <param name="check">How it compares with the garden.</param>
/// <param name="page">What there is to say about the garden.</param>
public sealed class RoundPage(RoundCheck check, GardenPage page)
{
    /// <summary>Its name until the beds have been looked at.</summary>
    public const string Title = "Round interrupted";

    /// <summary>What it promises.</summary>
    public const string Promise = "Nothing is done twice. EstateKeeper looks at every bed again before it goes on.";

    /// <summary>Gets when a round broke off, such as "yesterday, 7:22 PM".</summary>
    /// <param name="round">The round.</param>
    public string BrokeOff(Round round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return page.Clock.Past(round.LastAt);
    }

    /// <summary>Gets what there is to know about a bed the player has to decide about: that it's empty, and what's gone.</summary>
    /// <param name="bed">The bed.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="itemName">What the game calls an item.</param>
    public IReadOnlyList<TendDeed> Choice(RoundBed bed, Func<uint, int> held, Func<uint, string> itemName)
    {
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(itemName);
        List<TendDeed> lines = [new(null, bed.Planter.Kind == PlanterKind.Flowerpot ? "The flowerpot is empty" : "The bed is empty", bed.Bed.LookedAt is { } at ? $"Seen {page.Clock.Past(at)}" : "Seen since", Tone.Plain)];
        void Add(uint item, int gone, int had)
        {
            if (item != 0 && had > 0)
            {
                lines.Add(new(null, gone > 0 ? $"{(gone == 1 ? "One" : HeaderWords.Capital(HeaderWords.Spelled(gone)))} {itemName(item)} {(gone == 1 ? "is" : "are")} gone" : $"No {itemName(item)} is gone", $"{held(item)} left, {had} before that", gone > 0 ? Tone.Attention : Tone.Plain));
            }
        }

        Add(bed.Step.Job == TendJob.Fertilize ? TendPlan.Fertilizer : Crops.Find(bed.Step.Crop)?.Seed ?? 0, bed.Seeds, bed.Step.Had);
        Add(bed.Step.Soil, bed.Soils, bed.Step.HadSoil);
        return lines;
    }

    /// <summary>Gets what was done, what isn't certain and what's left, as far as that's known without looking.</summary>
    /// <param name="round">The round.</param>
    public IReadOnlyList<TendDeed> Before(Round round)
    {
        ArgumentNullException.ThrowIfNull(round);
        List<TendDeed> lines = [];
        foreach (var (job, did) in new[] { (TendJob.Water, "watered"), (TendJob.Harvest, "harvested"), (TendJob.Plant, "planted"), (TendJob.Fertilize, "fertilised") })
        {
            var beds = Beds(round, s => s.Job == job && s.Mark == RoundMark.Done);
            if (beds.Count > 0)
            {
                lines.Add(new(beds[0].Crop, Sentence(beds, $"was {did}", $"were {did}"), CropsOf(beds), Tone.Good));
            }
        }

        // One that was only planted for its neighbours, and wasn't pulled out any more.
        bool Lent(RoundStep step) => step is { Job: TendJob.Lend, Mark: RoundMark.Done } && !round.Steps.Exists(s => s is { Job: TendJob.Remove or TendJob.Plant, Mark: not RoundMark.Waiting } && (s.Kind, s.Patch, s.Bed) == (step.Kind, step.Patch, step.Bed));
        var lent = Beds(round, Lent);
        if (lent.Count > 0)
        {
            lines.Add(new(lent[0].Crop, Sentence(lent, "keeps its temporary seed", "keep their temporary seeds"), "It grows on like any other", Tone.Plain));
        }

        foreach (var (step, doing) in round.Steps.Where(s => s.Mark == RoundMark.Begun).Select(s => (s, s.Job switch { TendJob.Water => "watered", TendJob.Harvest => "harvested", TendJob.Plant or TendJob.Lend => "planted", TendJob.Remove => "cleared", _ => "fertilised" })))
        {
            var beds = Beds(round, s => s == step);
            if (beds.Count > 0)
            {
                lines.Add(new(beds[0].Crop, Sentence(beds, "isn't certain", "aren't certain"), $"It was being {doing} at that moment", Tone.Attention));
            }
        }

        var left = Beds(round, s => s.Mark == RoundMark.Waiting).Where(b => !round.Steps.Any(s => Round.Same(s, b.Planter, b.Bed) && (s.Mark == RoundMark.Begun || Lent(s)))).DistinctBy(b => b.Bed).ToList();
        if (left.Count > 0)
        {
            lines.Add(new(left[0].Crop, Sentence(left, "wasn't started", "weren't started"), CropsOf(left), Tone.Plain));
        }

        return lines;
    }

    /// <summary>Gets what looking at the beds showed, what needs the player first.</summary>
    public IReadOnlyList<TendDeed> Found =>
    [
        .. from bed in check.Beds
           where bed.Fate != RoundFate.Unseen
           let crop = bed.Bed.Growing
           group bed by (bed.Fate, Crop: bed.Fate is RoundFate.Unclear ? Crops.Find(bed.Step.Crop) : crop, Emptied: crop is null) into same
           orderby same.Key.Fate switch { RoundFate.Unclear => 0, RoundFate.Changed => 1, RoundFate.DoneAfterAll => 2, RoundFate.Open => 3, _ => 4 }
           select Line(same.Key.Fate, same.Key.Crop, [.. same]),
    ];

    private TendDeed Line(RoundFate fate, Crop? crop, List<RoundBed> beds)
    {
        var steps = beds.Select(b => new TendStep(b.Planter, b.Bed, b.Step.Job, crop)).ToList();
        var before = Crops.Find(beds[0].Step.Crop);
        var name = crop is null ? string.Empty : page.NameOf(crop);
        return fate switch
        {
            RoundFate.Unclear => new(crop, Sentence(steps, "needs your choice", "need your choice"), $"Empty, but {Gone(beds[0])} is gone", Tone.Attention),
            RoundFate.Changed when crop is null => new(before, Sentence(steps, "was emptied since", "were emptied since"), "Not by this round", Tone.Plain),
            RoundFate.Changed when beds.All(b => b.Bed.Look == BedLook.Dead) => new(crop, Sentence(steps, "has died", "have died"), name, Tone.Plain),
            RoundFate.Changed => new(crop, Sentence(steps, "was planted since", "were planted since"), $"{name}, not by this round. {(beds.Count == 1 ? "It stays" : "They stay")}.", Tone.Plain),
            RoundFate.DoneAfterAll => new(crop ?? before, Sentence(steps, "was done after all", "were done after all"), "So nothing is done there again", Tone.Good),
            RoundFate.Open => new(crop ?? before, Sentence(steps, "is still to do", "are still to do"), "Nothing was used there yet", Tone.Plain),
            _ => new(crop, Sentence(steps, "is as you left it", "are as you left them"), name, Tone.Good),
        };
    }

    private static string Gone(RoundBed bed) => (bed.Seeds > 0, bed.Soils > 0) switch { (true, true) => "a seed and a soil", (false, true) => "a soil", _ => "a seed" };

    private string Sentence(List<TendStep> beds, string one, string many)
    {
        // "Patch 3" is all of its beds.
        var where = page.Where([.. beds.Select(s => new BedSpot(s.Planter, s.Bed, BedReading.Of(s.Bed, page.Clock.Now)))]);
        var several = new[] { "beds ", "flowerpots", " and " }.Any(w => where.Contains(w, StringComparison.Ordinal)) || where.EndsWith("beds", StringComparison.Ordinal);
        return $"{HeaderWords.Capital(where)} {(several ? many : one)}";
    }

    private string CropsOf(List<TendStep> beds) => GoalWords.Listed([.. beds.Select(b => b.Crop).OfType<Crop>().Distinct().Select(page.NameOf)]);

    private List<TendStep> Beds(Round round, Func<RoundStep, bool> which) =>
    [
        .. from step in round.Steps.Where(which)
           from planter in page.Garden.Planters
           from bed in planter.Beds
           where Round.Same(step, planter, bed)
           orderby planter.Number, bed.Number
           select new TendStep(planter, bed, step.Job, Crops.Find(step.Crop)),
    ];
}
