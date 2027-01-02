using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper;

/// <summary>
/// Automatic gardening (Renomaly, 2026-12-24: "EstateKeeper should water, plant or harvest for you", with a switch to turn
/// it off). It works at the player's own homes and those shared with them, in the yard or in the room they stand in.
/// </summary>
/// <param name="work">All that works in the gardens.</param>
internal sealed class GardenTender(GardenWork work)
{
    // How long after pressing Travel and tend the work still starts by itself.
    private static readonly TimeSpan TravelsAtMost = TimeSpan.FromMinutes(10);

    // How long a home's page still says what was done there.
    private static readonly TimeSpan Remembers = TimeSpan.FromMinutes(30);

    private (Guid Home, DateTimeOffset At, IReadOnlyList<TendStep>? Only)? travelled;

    // The place whose work was started by itself, or that needed none, on this visit.
    private (Guid Home, bool Outside)? visited;

    /// <summary>Gets or sets what does the work, or null while EstateKeeper can't garden: then nothing about it is shown.</summary>
    public IGardenHands? Hands { get; set; }

    /// <summary>Gets or sets how many of an item are in the player's bags. A test has pretend bags.</summary>
    public Func<uint, int> Held { get; set; } = InBags;

    /// <summary>Gets a value indicating whether it can garden at all. Stable can't for now (<see cref="Features.AutomaticGardening"/>).</summary>
    public bool Possible => Features.AutomaticGardening && Hands is not null;

    /// <summary>Gets a value indicating whether it can, and the player lets it.</summary>
    public bool On => Possible && work.Host.Configuration.AutomaticGardening;

    /// <summary>Gets the work at a home: what's going on, or what was done a moment ago.</summary>
    public (Guid Home, TendRun Run)? Last { get; private set; }

    /// <summary>Gets a value indicating whether it's at work, or paused.</summary>
    public bool Working => Last is { Run.End: TendEnd.None };

    /// <summary>Gets the work at a home, or null when there is none and none was done lately.</summary>
    /// <param name="home">The home.</param>
    /// <param name="now">The time now.</param>
    public TendRun? At(Estate home, DateTimeOffset now) =>
        Last is { } last && last.Home == home.Id && !(now - last.Run.EndedAt > Remembers) ? last.Run : null;

    /// <summary>Turns it on. Only the notice does that (<see cref="GardenNotice"/>).</summary>
    public void TurnOn()
    {
        work.Host.Configuration.AutomaticGardening = true;
        foreach (var garden in work.Host.Homes.Select(h => h.Garden).OfType<Garden>())
        {
            garden.LooksFrom = work.Host.Now;
        }

        work.Host.Save();
    }

    /// <summary>
    /// Gets what the player does at a home themselves, or nothing when none of it is due: everything while automatic gardening
    /// is off, and otherwise what they don't let it do.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="indoors">Whether the player is inside, or null for both, when they're somewhere else.</param>
    /// <param name="now">The time now.</param>
    public IReadOnlyList<TendStep> Tasks(Estate home, bool? indoors, DateTimeOffset now)
    {
        if (home.Garden is not { } garden)
        {
            return [];
        }

        var all = All(home, indoors, now);
        if (!On)
        {
            return all;
        }

        var plans = Plans(now);
        var left = TendRules.Left(all, Mine(home, plans, Steps(garden, indoors, work.Host.Configuration.GardeningChoices(), plans, plans.In(home, harvests: true), now)));
        return TendPlan.Due(left, now) ? left : [];
    }

    /// <summary>Gets all there is to do at a home, whoever does it, or nothing when none of it is due.</summary>
    /// <param name="home">The home.</param>
    /// <param name="indoors">Whether the player is inside, or null for both.</param>
    /// <param name="now">The time now.</param>
    public IReadOnlyList<TendStep> All(Estate home, bool? indoors, DateTimeOffset now)
    {
        if (home.Garden is not { } garden)
        {
            return [];
        }

        // Nothing is planted in a garden that's being checked again, until every bed has been seen.
        var (plans, checking) = (Plans(now), garden.Checking);
        bool Holds(Bed bed) => checking || Others(home, bed);
        return Mine(home, plans,
        [
            .. from bed in checking ? Firsts(garden, null) : []
               where indoors is not { } inside || bed.Pot == inside
               select bed,
            .. Steps(garden, indoors, TendChoices.ByHand, plans, plans.In(home, harvests: true, Holds, byHand: !checking), now),
        ]);
    }

    // What there is to do outside the patches that belong to the plans of the player's other characters.
    private static IReadOnlyList<TendStep> Mine(Estate home, CrossShares plans, IReadOnlyList<TendStep> steps)
    {
        var theirs = home.Garden!.Planters.Where(p => plans.Away(home.Id, p) is not null).ToHashSet();
        return theirs.Count == 0 ? steps : [.. steps.Where(s => !theirs.Contains(s.Planter))];
    }

    // Whether a round of another character broke off in a bed, so that only they can tell what became of it.
    private bool Others(Estate home, Bed bed) =>
        work.Host.Data.Rounds?.Exists(r => r.Home == home.Id && !Own(r) && home.Garden!.Planters.Exists(p => p.Beds.Contains(bed) && r.Unsure(p, bed))) == true;

    // Whether a round is this character's. One that was written down without a name is everybody's.
    private bool Own(Round round) => round.Character == 0 || round.Character == work.Host.Character;

    private IReadOnlyList<TendStep> Steps(Garden garden, bool? indoors, TendChoices may, CrossShares plans, CrossTending crosses, DateTimeOffset now) =>
    [
        .. (indoors is { } one ? [one] : new[] { false, true })
            .Select(inside => TendPlan.For(garden, inside, may, 0, now, may.Plant ? Planting.Of(garden, plans.Free) : null, crosses, plans.Free, garden.Checking ? _ => true : null, work.Host.Crosses))
            .Where(there => TendPlan.Due(there, now))
            .SelectMany(there => there),
    ];

    /// <summary>Gets what there is to do for it at a home, or nothing when none of it is due.</summary>
    /// <param name="home">The home.</param>
    /// <param name="indoors">Whether the player is inside, or null for both, when they're somewhere else.</param>
    /// <param name="now">The time now.</param>
    public IReadOnlyList<TendStep> ToDo(Estate home, bool? indoors, DateTimeOffset now)
    {
        if (!On || home.Garden is not { } garden)
        {
            return [];
        }

        var choices = work.Host.Configuration.GardeningChoices();
        // After a round that broke off, its beds are looked at first. What's planted in them is decided once that's done.
        var check = Broken(home);
        var checking = garden.Checking;
        bool Holds(Bed bed) => checking || check?.Holds(bed) == true || garden.Looks(bed) || Others(home, bed);
        var plans = Plans(now);
        var fertilizer = plans.Free(TendPlan.Fertilizer);
        var crosses = plans.In(home, harvests: true, Holds);
        var planting = choices.Plant ? Planting.Of(garden, plans.Free) : null;
        List<TendStep> steps = [];
        foreach (var inside in indoors is { } one ? [one] : new[] { false, true })
        {
            IReadOnlyList<TendStep> there = [.. Working ? [] : check?.Looks(inside) ?? [], .. TendPlan.For(garden, inside, choices, fertilizer, now, planting, crosses, plans.Free, Holds, work.Host.Crosses)];
            if (Working && Last?.Home == home.Id && !TendPlan.Due(there, now))
            {
                // What has just been planted still gets its first Fish Meal.
                steps.AddRange(there.Where(s => s.Job == TendJob.Fertilize));
            }
            else if (TendPlan.Due(there, now) || (!Working && (LeftOver(there) || Asked(inside) || WaitsForLooks(inside))))
            {
                steps.AddRange([.. Working ? [] : Firsts(garden, inside).Where(l => there.All(s => (s.Bed, s.Job) != (l.Bed, l.Job))), .. there]);
            }
        }

        return Mine(home, plans, steps);

        // The player asked to have the garden checked, so looking at its beds is reason enough, with nothing else to do there.
        bool Asked(bool inside) => garden.Rule != TendRule.LeaveAlone && Firsts(garden, inside).Any(l => garden.Checks(l.Bed));

        // What a round that broke off still had to do is finished, also when nothing would have started a round for it: the
        // first Fish Meal of a crop that was just planted.
        bool LeftOver(IReadOnlyList<TendStep> there) => check?.Leaves(there) == true && RoundAt(home) is { Ended: false };

        // Whether there's something to do as soon as its beds have been looked at, such as planting in empty ones.
        bool WaitsForLooks(bool inside)
        {
            bool Broke(Bed bed) => check?.Holds(bed) == true;
            return Firsts(garden, inside).Any() && TendPlan.Due(TendPlan.For(garden, inside, choices, fertilizer, now, planting, plans.In(home, harvests: true, Broke), plans.Free, Broke, work.Host.Crosses), now);
        }
    }

    // The beds to look at first since it was turned on, or since the player asked to have them checked. Without a side it's only the latter.
    private static IEnumerable<TendStep> Firsts(Garden garden, bool? indoors) =>
        from planter in garden.Planters
        where indoors is not { } inside || planter.Kind == PlanterKind.Flowerpot == inside
        from bed in planter.Beds
        where indoors is null ? garden.Checks(bed) : garden.Looks(bed)
        select new TendStep(planter, bed, TendJob.Look, bed.Growing);

    /// <summary>The player wants a garden checked again, or not after all. What the game shows then replaces what was known.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="check">Whether they want it.</param>
    public void Check(Garden garden, bool check)
    {
        ArgumentNullException.ThrowIfNull(garden);
        garden.ChecksFrom = check ? work.Host.Now : null;
        work.Host.Save();
    }

    /// <summary>Gets the soils worth more than the player's limit that free beds of a home would get, which they're still to be asked about.</summary>
    /// <param name="home">The home.</param>
    /// <param name="now">The time now.</param>
    public IReadOnlyList<(uint Soil, int Beds, long Worth)> DearSoils(Estate home, DateTimeOffset now) =>
        home.Garden is { } garden ? Guard.Asks(garden, ToDo(home, null, now), Planned(home, now)) : [];

    /// <summary>Gets whether anything can be done at a home without asking first.</summary>
    /// <param name="home">The home.</param>
    /// <param name="now">The time now.</param>
    public bool Any(Estate home, DateTimeOffset now) => Unasked(home, ToDo(home, null, now), now).Count > 0;

    // What may be done without asking about the soil.
    private IReadOnlyList<TendStep> Unasked(Estate home, IReadOnlyList<TendStep> steps, DateTimeOffset now) =>
        home.Garden is { } garden ? Guard.Allowed(garden, steps, Planned(home, now)) : steps;

    private SoilGuard Guard => new(work.Host.Configuration.GardeningSoilUpTo, Worth);

    // The soils that free beds get, with what they cost on the market board. Nobody is asked about Potting Soil.
    private readonly IGardenPrices soilPrices = work.Host.NewPrices();
    private long soilsLookedUpAt;

    private long? Worth(uint soil)
    {
        var board = soilPrices.Of(soil).ToBuy;
        return work.Host.MerchantPrice(soil) is { } merchant && !(board < merchant) ? merchant : board;
    }

    // Looked up ahead, so that they're known by the time the player presses the button.
    private void LookUpSoils()
    {
        var ticks = Environment.TickCount64;
        if (!On || !work.Host.Configuration.GardeningPlants || ticks - soilsLookedUpAt < 1_000)
        {
            return;
        }

        soilsLookedUpAt = ticks;
        List<uint> soils = [.. work.Host.Homes.Select(h => h.Garden).OfType<Garden>().SelectMany(g => g.SoilsUsed).Where(s => s != Soils.Potting).Distinct().Order()];
        if (soils.Count > 0)
        {
            soilPrices.Want(soils);
        }
    }

    private IReadOnlySet<int> Planned(Estate home, DateTimeOffset now) => Plans(now).In(home, harvests: true).Patches;

    /// <summary>Gets how the round at a home that's going on or broke off compares with its garden, or null when there is none.</summary>
    /// <param name="home">The home.</param>
    public RoundCheck? Broken(Estate home) =>
        home.Garden is { } garden && RoundAt(home) is { } round ? new(round, garden, Held, Working) : null;

    /// <summary>Gets the round at a home that's going on or broke off, or null.</summary>
    /// <param name="home">The home.</param>
    public Round? RoundAt(Estate home) => RoundAt(home.Id);

    private Round? RoundAt(Guid home) => work.Host.Data.Rounds?.Find(r => r.Home == home && Own(r));

    /// <summary>The player doesn't want to go on with a round that broke off.</summary>
    /// <param name="home">The home.</param>
    public void GiveUp(Estate home)
    {
        if (!Working && RoundAt(home) is { } round && !round.GiveUp(Broken(home)))
        {
            work.Host.Data.Rounds!.Remove(round);
        }

        work.Host.Save();
    }

    /// <summary>The player decides about a bed that was found empty with a seed or soil gone.</summary>
    /// <param name="home">The home.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="again">Whether it's planted with another seed.</param>
    public void Decide(Estate home, RoundBed bed, bool again)
    {
        RoundAt(home)?.Decide(bed, again);
        work.Host.Save();
    }

    /// <summary>Gets the player's crossbreeding plans, with the beds, seeds and soils that are kept for each.</summary>
    /// <param name="now">The time now.</param>
    public CrossShares Plans(DateTimeOffset now) =>
        new(work.Host.Data.Crossbreeding ?? [], work.Host.Homes, Held, now, work.Host.Data.Harvests);

    /// <summary>Starts on what there is to do where the player stands.</summary>
    public void Start(Estate home, bool indoors, DateTimeOffset now) => Start(home, ToDo(home, indoors, now));

    /// <summary>Starts on some beds.</summary>
    /// <param name="home">The home.</param>
    /// <param name="steps">What to do there.</param>
    /// <param name="chosen">Whether the player chose just that, with its soil, so there's nothing to ask about.</param>
    public void Start(Estate home, IReadOnlyList<TendStep> steps, bool chosen = false)
    {
        if (!On || Working || work.Gathering.Going)
        {
            return;
        }

        steps = Mine(home, Plans(work.Host.Now), chosen ? steps : Await(home, Unasked(home, steps, work.Host.Now), work.Host.Now));
        if (steps.Count == 0)
        {
            return;
        }

        travelled = null;
        var looks = steps.Any(s => s.Job == TendJob.Look);
        Last = (home.Id, new TendRun(Hands!, steps, Then));

        // A round that broke off goes on. It's written down before anything is done.
        var rounds = work.Host.Data.Rounds ??= [];
        if (RoundAt(home) is { } broken)
        {
            broken.GoOn();
        }
        else
        {
            rounds.Add(new() { Home = home.Id, Character = work.Host.Character, StartedAt = work.Host.Now });
        }

        work.Host.Save();
        Plugin.Log.Information($"[garden] starts on {steps.Count} beds: {TendPlan.Promise(steps)}");

        // What the beds that were looked at need, and then what can be planted with the seeds that were just harvested. The
        // plans are worked out beside the game, so for a moment nobody knows.
        IReadOnlyList<TendStep>? Then()
        {
            // The plans decide with the seeds that came out, and with what turned out to be planted already.
            if (looks && Broken(home) is { } check)
            {
                Round.Settle(check);
            }

            work.Plans.Follow(work.Host.Now, atOnce: true);
            if (work.Plans.Thinking)
            {
                return null;
            }

            var (everything, pots) = (looks, steps[0].Pot);
            looks = false;
            var now = work.Host.Now;
            var all = pots && !everything ? [] : Unasked(home, ToDo(home, pots, now), now);

            // A crop that stayed for others comes out once no plan needs it any more. What it gives can change them again.
            return Await(home, [.. all.Where(s => everything || s.Job is TendJob.Harvest or TendJob.Plant or TendJob.Lend or TendJob.Remove or TendJob.Fertilize).Select(s => s.Job == TendJob.Harvest ? s with { Awaits = false } : s)], now);
        }
    }

    // A harvest changes the plans, and with them what's planted in any of their patches there. So that isn't settled yet.
    private IReadOnlyList<TendStep> Await(Estate home, IReadOnlyList<TendStep> steps, DateTimeOffset now)
    {
        var planned = Planned(home, now);
        bool InPlan(TendStep step) => planned.Contains(step.Planter.Place);
        return steps.Any(s => s.Job == TendJob.Harvest && InPlan(s)) ? [.. steps.Select(s => s.Job is TendJob.Plant or TendJob.Lend or TendJob.Remove && InPlan(s) ? s with { Awaits = true } : s)] : steps;
    }

    /// <summary>Starts once the player gets to a home they're travelling to.</summary>
    /// <param name="home">The home.</param>
    /// <param name="now">The time now.</param>
    /// <param name="only">The beds the player chose, or null for all there is to do.</param>
    public void StartAfterTravel(Estate home, DateTimeOffset now, IReadOnlyList<TendStep>? only = null) => travelled = (home.Id, now, only);

    /// <summary>Forgets that it should start once the player gets somewhere.</summary>
    public void ForgetTravel() => travelled = null;

    /// <summary>
    /// The player left with this character. Their round stays as it was written down, because what was in their bags can only
    /// be told once they're back.
    /// </summary>
    public void LeaveOff()
    {
        if (Working)
        {
            Plugin.Log.Information("[garden] breaks off: the player left with this character");
        }

        (Last, travelled, visited) = (null, null, null);
    }

    /// <summary>Stops at once.</summary>
    public void Stop(DateTimeOffset now) => Last?.Run.Stop(now);

    /// <summary>Goes on with the work. Called every frame.</summary>
    /// <param name="here">The home with a garden the player stands at and whether that's in its yard, or null.</param>
    /// <param name="now">The time now.</param>
    public void Tick((Estate Home, bool Outside)? here, DateTimeOffset now)
    {
        LookUpSoils();
        if (Working)
        {
            Work(now);
            return;
        }

        if (here is not { } at)
        {
            visited = null;
            return;
        }

        // The player pressed Travel and tend, and got here.
        if (travelled is { } trip)
        {
            if (now - trip.At > TravelsAtMost)
            {
                travelled = null;
            }
            else if (trip.Home == at.Home.Id && !work.Host.Travelling)
            {
                visited = (at.Home.Id, at.Outside);
                Start(at.Home, trip.Only is { } only ? [.. only.Where(s => s.Pot != at.Outside)] : ToDo(at.Home, !at.Outside, now), chosen: trip.Only is not null);
                return;
            }
        }

        // By itself once for each time the player comes here, so that Stop is the end of it.
        if (visited != (at.Home.Id, at.Outside))
        {
            visited = (at.Home.Id, at.Outside);
            if (work.Host.Configuration.GardeningStarts == TendStart.InYard)
            {
                Start(at.Home, !at.Outside, now);
            }
        }
    }

    private void Work(DateTimeOffset now)
    {
        var (home, run) = Last!.Value;
        if (!On)
        {
            run.Stop(now);
        }

        run.Tick(now);
        var rounds = work.Host.Data.Rounds;
        var round = RoundAt(home);
        var news = round?.Follow(run, Held, now) == true;
        var garden = work.Host.Homes.FirstOrDefault(h => h.Id == home)?.Garden;
        RoundCheck? Check() => garden is null ? null : new(round!, garden, Held, goesOn: true);
        if ((news || run.Items.Any(i => i.Step.Job == TendJob.Look)) && Check() is { } check)
        {
            news |= Round.Settle(check);
        }

        if (run.End == TendEnd.None)
        {
            if (news)
            {
                work.Host.Save();
            }

            return;
        }

        if (round?.Close(run.End, Check()) == false)
        {
            rounds!.Remove(round);
            work.Host.Data.Rounds = rounds.Count == 0 ? null : rounds;
        }

        work.Host.Save();
        var alone = run.Items.Count(i => i.Stand == TendStand.LeftAlone);
        Plugin.Log.Information($"[garden] {run.End}: {run.Items.Count(i => i.Stand == TendStand.Done)} of {run.Items.Count} done, {alone} left alone");
        Ended?.Invoke(home, run);
    }

    /// <summary>Raised when the work ends, for whatever reason.</summary>
    public event Action<Guid, TendRun>? Ended;

    /// <summary>Gets how many of an item are really in the player's bags.</summary>
    internal static unsafe int InBags(uint item)
    {
        var inventory = Plugin.PlayerState.IsLoaded ? InventoryManager.Instance() : null;
        return inventory == null ? 0 : inventory->GetInventoryItemCount(item) + inventory->GetInventoryItemCount(item, true);
    }
}
