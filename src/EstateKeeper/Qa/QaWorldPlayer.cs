// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// Someone who gardens by hand in a pretend world. They do what today's tasks and the planting guides say, in that order,
/// and EstateKeeper sees what they do.
/// </summary>
/// <param name="world">The world.</param>
/// <param name="gardens">Which of EstateKeeper's beds stand for which of the world's.</param>
/// <param name="data">EstateKeeper's saved data.</param>
internal sealed class QaWorldPlayer(GardenWorld world, QaWorldGardens gardens, EstateData data)
{
    /// <summary>Who the world's books say it was.</summary>
    public const string Who = "the player";

    /// <summary>Does all of today's tasks that can be done now, for all plans, and waters and harvests what else grows there. What a harvest makes free is planted right after it.</summary>
    /// <param name="work">EstateKeeper's gardens and plans.</param>
    /// <param name="only">The one garden to do it in, or null for all.</param>
    /// <param name="leaves">What they leave alone, or null.</param>
    /// <returns>What they did, in the tasks' own words.</returns>
    public IReadOnlyList<string> Follow(GardenWork work, Estate? only = null, Func<PlanTask, bool>? leaves = null)
    {
        List<string> did = [];
        Look(only);
        while (true)
        {
            var next = Tasks(work).FindIndex(t => (only is null || t.Task.Homes.Contains(only)) && Possible(work, t.Use, t.Task) && leaves?.Invoke(t.Task) != true);
            if (next < 0)
            {
                did.AddRange(Others(work, only));
                return did;
            }

            if (did.Count > 200)
            {
                throw new InvalidOperationException($"the tasks never end: {string.Join(", ", did.TakeLast(6))}");
            }

            var (use, task) = Tasks(work)[next];
            Do(work, use, task);
            did.Add($"{task.Title}, {task.Where}");
            work.Plans.Follow(world.Now, atOnce: true);
        }
    }

    /// <summary>Gathers what the plans' next stages leave to the player, or trades something else than gil for it.</summary>
    /// <param name="work">EstateKeeper's gardens and plans.</param>
    /// <returns>Whether each of them could be had.</returns>
    public bool Gather(GardenWork work) => Stage(work, byHand: true).All(k =>
        (world.Shops.GetValueOrDefault(k.Key)?.Trade is null ? world.Gather(Who, k.Key, k.Value) : world.Trade(Who, k.Key, k.Value)) == WorldReply.Done);

    /// <summary>Gets what the plans' pages say the next stages still lack.</summary>
    /// <param name="work">EstateKeeper's gardens and plans.</param>
    /// <param name="byHand">Whether it's what the player gathers or trades something for, and not what's bought. What's gathered for them is neither.</param>
    public Dictionary<uint, int> Stage(GardenWork work, bool byHand)
    {
        var shares = work.Plans.Shares(world.Now);
        return work.Plans.All.Where(u => u is { DoneAt: null, Rests: false })
            .SelectMany(u => (Says(work, u, shares).Next(i => shares.Of(u, i), shares.For(u))?.Items ?? []).Where(i => work.Plans.Offer(i.Item, 0).For(u.GathersNext) is var offer && offer.ByHand == byHand && !(offer.Gathers && u.GathersForMe)))
            .Where(i => i.Comes is null && i.Have < i.Need).GroupBy(i => i.Item).ToDictionary(g => g.Key, g => g.Sum(i => i.Need - i.Have));
    }

    /// <summary>Stands in the gardens, where EstateKeeper sees every bed.</summary>
    /// <param name="only">The one garden, or null for all.</param>
    public void Look(Estate? only = null)
    {
        foreach (var home in gardens.Homes.Where(h => only is null || h == only))
        {
            gardens.Show(home);
        }
    }

    // What grows there besides the plans' crops is on the gardens' own pages.
    private IEnumerable<string> Others(GardenWork work, Estate? only)
    {
        foreach (var home in gardens.Homes.Where(h => only is null || h == only))
        {
            // Each harvest and each planting changes what can follow, so the page is read again after it.
            while (work.Gardener.All(home, null, world.Now).FirstOrDefault(s => s.Job is TendJob.Water or TendJob.Harvest or TendJob.Clear or TendJob.Plant && !s.Awaits && Shows(s) && !Planned(home, s)) is { } step)
            {
                Do(step.Job, step.Planter, step.Bed.Number, step.Crop, step.Soil);
                yield return $"{step.Job} bed {step.Bed.Number}";
            }
        }

        bool Planned(Estate home, TendStep step) => work.Plans.Shares(world.Now).Plans.Any(p => p.Progress.BedsOf(home.Id, step.Planter.Place).Contains(step.Bed.Number));
    }

    // Whether the bed itself shows that it's dry, ripe or free, and what goes in is there.
    private bool Shows(TendStep step) => world.LookAt(gardens.Of(step.Planter, step.Bed).Bed) is var look
        && (step.Job == TendJob.Harvest ? look == WorldLook.Ripe : step.Job == TendJob.Clear ? look == WorldLook.Withered
            : step.Job == TendJob.Plant ? look == WorldLook.Empty && step.Crop is { } crop && world.Held(crop.Seed) > 0 && world.Held(step.Soil) > 0
            : look is WorldLook.Well or WorldLook.Wilting);

    /// <summary>Gets what the plans' pages say there is to do today, with what's done already.</summary>
    /// <param name="work">EstateKeeper's gardens and plans.</param>
    public List<(CrossUse Use, PlanTask Task)> Tasks(GardenWork work)
    {
        var shares = work.Plans.Shares(world.Now);
        return
        [
            .. from plan in shares.Plans
               from task in work.Plans.Today(plan.Use, Says(work, plan.Use, shares), shares, gardens.Homes, world.Held, world.Now)
               select (plan.Use, task),
        ];
    }

    /// <summary>Gets what a plan's page says first.</summary>
    /// <param name="work">EstateKeeper's gardens and plans.</param>
    /// <param name="use">The plan.</param>
    /// <param name="shares">What there is for the plans.</param>
    public PlanToday Says(GardenWork work, CrossUse use, CrossShares shares) =>
        new(use, shares.Plans.First(p => p.Use == use).Progress, new(work.Host.NameOf, c => $"{work.Host.NameOf(c)}s", c => $"{work.Host.NameOf(c)} Seeds"), new(world.Now, TimeZoneInfo.Utc));

    /// <summary>Does something in a bed, whatever the tasks say.</summary>
    /// <param name="job">What.</param>
    /// <param name="planter">EstateKeeper's patch.</param>
    /// <param name="number">The bed's number.</param>
    /// <param name="crop">The crop to plant.</param>
    /// <param name="soil">The soil to plant it in.</param>
    public void Do(TendJob job, Planter planter, int number, Crop? crop = null, uint soil = 0)
    {
        TendStep step = new(planter, planter.Beds[number - 1], job, crop, soil);
        var at = gardens.Of(planter, step.Bed).Bed;
        var (reply, fruit, seed) = job switch
        {
            TendJob.Water => Only(world.Water(Who, at)),
            TendJob.Harvest => world.Harvest(Who, at),
            TendJob.Remove or TendJob.Clear => Only(world.Remove(Who, at)),
            TendJob.Fertilize => Only(world.Fertilize(Who, at)),
            _ => Only(world.Plant(Who, at, crop!.Seed, soil)),
        };
        if (reply != WorldReply.Done)
        {
            throw new InvalidOperationException($"the game doesn't let the player {job} in {at}: {reply}, {world.Books.Lines[^1].Note}, {world.LookAt(at)}, {step.Bed.Look}, ready {step.Bed.ReadyAt}, now {world.Now}");
        }

        gardens.Note(step, fruit, seed, data);

        static (WorldReply Reply, int Fruit, uint Seed) Only(WorldReply reply) => (reply, 0, 0);
    }

    // Everything a guide asks for has to be in the bags, and its beds harvested. Crops may look ripe up to an hour later than
    // expected: the player sees that, and comes back for them.
    private bool Possible(GardenWork work, CrossUse use, PlanTask task) => !task.Done && (task.Guide is not { } guide
        ? task.When.Words is not ("then" or "needs supplies") && Steps(work, use, task).Count > 0
        : task.When.Words == "now" && guide.Missing(world.Held).Count == 0);

    // The plan's beds in the task's gardens that need it.
    private List<TendStep> Steps(GardenWork work, CrossUse use, PlanTask task)
    {
        var progress = new CrossProgress(use, work.Plans.Homes, world.Now);
        return
        [
            .. from home in task.Homes
               from step in task.Job == TendJob.Fertilize ? work.Plans.Shares(world.Now).Wants(use, home) : work.Gardener.All(home, null, world.Now)
               where step.Job == task.Job && progress.BedsOf(home.Id, step.Planter.Place).Contains(step.Bed.Number) && !step.Awaits && Shows(step)
               select step,
        ];
    }

    private void Do(GardenWork work, CrossUse use, PlanTask task)
    {
        if (task.Guide is { } guide)
        {
            // In the guide's order. What was only there for the beds beside it comes out first.
            foreach (var number in guide.Pulls)
            {
                Do(TendJob.Remove, guide.Planter, number);
            }

            foreach (var bed in guide.Beds)
            {
                Do(TendJob.Plant, bed.Pot ?? guide.Planter, bed.Pot?.Beds[0].Number ?? bed.Number, bed.Crop, bed.Twice ? Soils.Potting : bed.Soil);
            }

            foreach (var bed in guide.Beds.Where(b => b.Twice))
            {
                Do(TendJob.Remove, guide.Planter, bed.Number);
                Do(TendJob.Plant, guide.Planter, bed.Number, bed.Crop, bed.Soil);
            }

            return;
        }

        foreach (var step in Steps(work, use, task))
        {
            Do(step.Job, step.Planter, step.Bed.Number);
        }
    }
}
#endif
