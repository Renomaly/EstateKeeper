// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// Tends the gardens of a pretend world for EstateKeeper, as the real hands will tend the game's: they look at a bed, do
/// something to it only if it's as expected, and write down what the world says came of it.
/// </summary>
/// <param name="world">The world.</param>
/// <param name="gardens">Which of EstateKeeper's beds stand for which of the world's.</param>
/// <param name="data">EstateKeeper's saved data.</param>
internal class QaWorldHands(GardenWorld world, QaWorldGardens gardens, EstateData data) : IGardenHands
{
    /// <summary>Who the world's books say it was.</summary>
    public const string Who = "EstateKeeper";

    private static readonly TimeSpan EachBed = TimeSpan.FromSeconds(1.5);

    private TendStep? step;
    private DateTimeOffset since;
    private string hinder = string.Empty;

    /// <inheritdoc/>
    public TendEnd Hindered => hinder switch { "moved" => TendEnd.Moved, "fight" => TendEnd.Fight, "left" => TendEnd.Left, _ => TendEnd.None };

    /// <summary>Has something go wrong.</summary>
    /// <param name="how">
    /// "moved", "fight" or "left" end the work. "silent": the game doesn't answer any more. "unseen": it does the next step
    /// and then the connection breaks, so EstateKeeper never hears of it. Nothing lets it work again.
    /// </param>
    /// <returns>Why not, or null.</returns>
    public string? Hinder(string? how)
    {
        if (how is not (null or "" or "moved" or "fight" or "left" or "silent" or "unseen"))
        {
            return "say moved, fight, left, silent, unseen or nothing";
        }

        hinder = how ?? string.Empty;
        return null;
    }

    /// <inheritdoc/>
    public void Begin(TendStep step) => (this.step, since) = (step, world.Now);

    /// <inheritdoc/>
    public TendReply Work()
    {
        if (step is null || world.Now - since < EachBed || hinder == "silent")
        {
            return TendReply.Busy;
        }

        var (home, at) = gardens.Of(step.Planter, step.Bed);
        if (hinder == "unseen")
        {
            Do(step, at);
            hinder = "silent";
            return TendReply.Busy;
        }

        // What it sees counts, whatever it expected.
        var look = world.LookAt(at);
        var same = step.Crop is null || at.Seed == step.Crop.Seed;
        var fits = step.Job switch
        {
            TendJob.Look => true,
            TendJob.Plant or TendJob.Lend => look == WorldLook.Empty,
            TendJob.Harvest => look == WorldLook.Ripe && same,
            _ => look is WorldLook.Well or WorldLook.Wilting && same,
        };
        if (!fits || step.Job == TendJob.Look)
        {
            gardens.Show(step.Bed, at);
            return fits ? TendReply.Done : TendReply.NotAsExpected;
        }

        var (reply, fruit, seed) = Do(step, at);
        if (reply != WorldReply.Done)
        {
            return reply == WorldReply.BagsFull ? TendReply.BagsFull : TendReply.NotAsExpected;
        }

        switch (step.Job)
        {
            case TendJob.Water:
                step.Bed.Water(world.Now);
                break;
            case TendJob.Harvest:
                (data.Harvests ??= new()).Add(home.Id, step.Planter, step.Bed, fruit, Crops.OfSeed(seed)?.Id ?? 0, world.Now);
                step.Bed.Clear(world.Now);
                break;
            case TendJob.Remove:
                step.Bed.Clear(world.Now);
                break;
            case TendJob.Plant or TendJob.Lend:
                step.Planter.Plant(step.Bed.Number, step.Crop!, step.Soil, world.Now);
                break;
            default:
                step.Bed.Fertilize(world.Now);
                break;
        }

        return TendReply.Done;
    }

    /// <inheritdoc/>
    public void LetGo() => step = null;

    /// <summary>Does something in the world.</summary>
    /// <param name="step">What.</param>
    /// <param name="at">Where.</param>
    protected virtual (WorldReply Reply, int Fruit, uint Seed) Do(TendStep step, WorldBed at) => step.Job switch
    {
        TendJob.Water => (world.Water(Who, at), 0, 0),
        TendJob.Harvest => world.Harvest(Who, at),
        TendJob.Plant or TendJob.Lend => (world.Plant(Who, at, step.Crop!.Seed, step.Soil), 0, 0),
        TendJob.Remove => (world.Remove(Who, at), 0, 0),
        TendJob.Fertilize => (world.Fertilize(Who, at), 0, 0),
        _ => (WorldReply.Done, 0, 0),
    };
}
#endif
