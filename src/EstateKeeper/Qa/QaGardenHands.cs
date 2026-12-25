// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Diagnostics;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Qa;

/// <summary>
/// Tends the made-up gardens of <see cref="QaGarden"/>, so that the pages, the pause and every way it can stop are checked
/// without walking anywhere. It writes to the pretend beds what the game would have said, and never touches the game.
/// </summary>
internal sealed class QaGardenHands : IGardenHands
{
    private static readonly TimeSpan EachBed = TimeSpan.FromSeconds(1.5);

    private readonly Stopwatch since = new();
    private TendStep? step;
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

    /// <inheritdoc/>
    public void Begin(TendStep step)
    {
        this.step = step;
        since.Restart();
    }

    /// <inheritdoc/>
    public TendReply Work()
    {
        if (step is null || since.Elapsed < EachBed || hinder == "silent")
        {
            return TendReply.Busy;
        }

        if (hinder == "odd")
        {
            return TendReply.NotAsExpected;
        }

        var now = DateTimeOffset.UtcNow;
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
            default:
                step.Bed.Fertilize(now);
                break;
        }

        return TendReply.Done;
    }

    /// <inheritdoc/>
    public void LetGo() => step = null;
}
#endif
