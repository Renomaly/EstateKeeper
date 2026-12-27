// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Qa;

/// <summary>
/// Tends the made-up gardens of <see cref="QaGarden"/>, so that the pages, the pause and every way it can stop are checked
/// without walking anywhere. It writes to the pretend beds what the game would have said, and never touches the game.
/// </summary>
/// <param name="clock">The time.</param>
internal sealed class QaGardenHands(Func<DateTimeOffset> clock) : IGardenHands
{
    private static readonly TimeSpan EachBed = TimeSpan.FromSeconds(1.5);

    private readonly Dictionary<uint, int> bags = [];
    private TendStep? step;
    private DateTimeOffset since;
    private string hinder = string.Empty;

    /// <inheritdoc/>
    public TendEnd Hindered => hinder switch { "moved" => TendEnd.Moved, "fight" => TendEnd.Fight, "left" => TendEnd.Left, _ => TendEnd.None };

    /// <summary>Has something go wrong at the next bed.</summary>
    /// <param name="how">"moved", "fight", "left", "bags", "silent" or "odd" (a bed that isn't as expected). Nothing lets it work again.</param>
    /// <returns>Why not, or null.</returns>
    public string? Hinder(string? how)
    {
        if (how is not (null or "" or "moved" or "fight" or "left" or "bags" or "silent" or "odd"))
        {
            return "say moved, fight, left, bags, silent, odd or nothing";
        }

        hinder = how ?? string.Empty;
        return null;
    }

    /// <summary>Gets how many of an item are in the pretend bags.</summary>
    public int Held(uint item) => bags.GetValueOrDefault(item);

    /// <summary>Fills the pretend bags again: seeds of two crops, two soils and some fertilizer.</summary>
    public void FillBags()
    {
        bags.Clear();
        (bags[8182], bags[8183], bags[Soils.Potting], bags[Soils.Best.Item], bags[TendPlan.Fertilizer]) = (6, 1, 12, 4, 5);
    }

    /// <inheritdoc/>
    public void Begin(TendStep step) => (this.step, since) = (step, clock());

    /// <inheritdoc/>
    public TendReply Work()
    {
        if (step is null || clock() - since < EachBed || hinder == "silent")
        {
            return TendReply.Busy;
        }

        if (hinder == "odd")
        {
            return TendReply.NotAsExpected;
        }

        var now = clock();
        switch (step.Job)
        {
            case TendJob.Harvest when hinder == "bags":
                return TendReply.BagsFull;
            case TendJob.Harvest:
                step.Bed.Clear(now);
                break;
            case TendJob.Water:
                step.Bed.Water(now);
                break;
            case TendJob.Look:
                step.Bed.LookedAt = step.Bed.SeenAt = now;
                break;
            case TendJob.Plant or TendJob.Lend when step.Crop is { } crop && step.Bed.Look == BedLook.Empty && Held(crop.Seed) > 0 && Held(step.Soil) > 0:
                bags[crop.Seed]--;
                bags[step.Soil]--;
                step.Planter.Plant(step.Bed.Number, crop, step.Soil, now);
                break;
            case TendJob.Remove when step.Bed.Growing == step.Crop:
                step.Bed.Clear(now);
                break;
            case TendJob.Plant or TendJob.Lend or TendJob.Remove:
                return TendReply.NotAsExpected;
            default:
                bags[TendPlan.Fertilizer] = Math.Max(0, Held(TendPlan.Fertilizer) - 1);
                step.Bed.Fertilize(now);
                break;
        }

        return TendReply.Done;
    }

    /// <inheritdoc/>
    public void LetGo() => step = null;
}
#endif
