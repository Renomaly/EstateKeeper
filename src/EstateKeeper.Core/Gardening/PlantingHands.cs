namespace EstateKeeper.Core.Gardening;

/// <summary>What the game shows after "Plant Seeds" or "Fertilize Crop" was chosen from a bed's menu, and what can be clicked there.</summary>
public interface IPlantingGame
{
    /// <summary>Gets what the game says it's choosing items for, or null when it can't be told. It keeps the last one afterwards.</summary>
    uint? ChoosesFor { get; }

    /// <summary>Gets a value indicating whether the planting window is open. Choosing fertilizer doesn't open it.</summary>
    bool WindowOpen { get; }

    /// <summary>Gets a value indicating whether the player's bags are open.</summary>
    bool BagsOpen { get; }

    /// <summary>Gets a value indicating whether the planting window asks if it's to be planted.</summary>
    bool Asks { get; }

    /// <summary>Gets a value indicating whether the menu of an item in the bags is open.</summary>
    bool ItemMenuOpen { get; }

    /// <summary>Gets the line of that menu that fertilizes, by its words, or null when it has none that can be chosen.</summary>
    int? FertilizeLine { get; }

    /// <summary>Puts a soil and a seed into the planting window.</summary>
    /// <param name="soil">The soil item.</param>
    /// <param name="seed">The seed item.</param>
    /// <returns>Whether both are in the bags.</returns>
    bool HandOver(uint soil, uint seed);

    /// <summary>Gets whether the planting window holds them, and both are still where they were.</summary>
    /// <param name="soil">The soil item.</param>
    /// <param name="seed">The seed item.</param>
    bool Holds(uint soil, uint seed);

    /// <summary>Answers the planting window's question.</summary>
    /// <param name="yes">Whether it's to be planted.</param>
    void Answer(bool yes);

    /// <summary>Opens the menu of an item in the bags.</summary>
    /// <param name="item">The item.</param>
    /// <returns>Whether it's in the bags.</returns>
    bool OpenItemMenu(uint item);

    /// <summary>Chooses a line of that menu.</summary>
    /// <param name="line">The line, from 0.</param>
    void ChooseLine(int line);

    /// <summary>Closes that menu.</summary>
    void CloseItemMenu();

    /// <summary>Closes the planting window.</summary>
    void CloseWindow();

    /// <summary>Closes the player's bags, which ends choosing a fertilizer.</summary>
    void CloseBags();
}

/// <summary>
/// Hands a bed what it gets. The planting window keeps the soil and the seed that were picked, and asks before it uses them. For
/// fertilizer there's no window: the bags open, and the item's own menu has "Fertilize" in it, beside "Discard" (recorded in the
/// game by DalamudQA, 2026-12-27 and 2027-01-02).
/// </summary>
/// <param name="game">What the game shows, and clicks on it.</param>
/// <param name="clock">The time in milliseconds.</param>
public sealed class PlantingHands(IPlantingGame game, Func<long> clock)
{
    /// <summary>What the game chooses items for: a bed's seed, a flowerpot's seed, and the fertilizer of either.</summary>
    public const uint PlantsBed = 14, PlantsPot = 27, Fertilizes = 15;

    /// <summary>The time between two clicks, in milliseconds.</summary>
    public const long BeatMs = 300;

    /// <summary>How long the game may take to answer a click, in milliseconds.</summary>
    public const long AnswerMs = 4_000;

    private TendJob? job;
    private long openedBy;
    private long? handedAt;
    private bool agreed;
    private long next;

    /// <summary>Goes on handing it over. Called every frame until the game says what came of it.</summary>
    /// <param name="step">What's to be done, and with what.</param>
    /// <returns>Whether that may still work.</returns>
    public bool Give(TendStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var now = clock();
        if (job is null)
        {
            (job, openedBy) = (step.Job, now + AnswerMs);
        }

        if (now > (handedAt + AnswerMs ?? openedBy))
        {
            return false;
        }

        if (now < next)
        {
            return true;
        }

        next = now + BeatMs;
        return step.Job == TendJob.Fertilize ? Fertilize(now) : Plant(step, now);
    }

    /// <summary>Takes back what wasn't used, and closes what was opened for it.</summary>
    public void TakeBack()
    {
        if (job == TendJob.Fertilize)
        {
            if (game.ItemMenuOpen)
            {
                game.CloseItemMenu();
            }

            // As long as the bags are open the game waits for a fertilizer, and the next bed can't be clicked.
            if (game.ChoosesFor == Fertilizes && game.BagsOpen)
            {
                game.CloseBags();
            }
        }
        else if (job is not null && game.WindowOpen)
        {
            if (game.Asks)
            {
                game.Answer(false);
            }

            if (game.ItemMenuOpen)
            {
                game.CloseItemMenu();
            }

            game.CloseWindow();
        }

        (job, handedAt, agreed, next) = (null, null, false, 0);
    }

    private bool Plant(TendStep step, long now)
    {
        // It takes a moment to open, and is closed once it's done.
        if (!game.WindowOpen)
        {
            return true;
        }

        if (game.ChoosesFor is not (PlantsBed or PlantsPot))
        {
            return false;
        }

        var (soil, seed) = (step.Soil, step.Crop!.Seed);
        if (handedAt is null)
        {
            handedAt = now;
            return game.HandOver(soil, seed);
        }

        if (agreed || !game.Asks)
        {
            return true;
        }

        // Only what was handed over is used up, and only as long as it's still where it was.
        agreed = game.Holds(soil, seed);
        if (agreed)
        {
            handedAt = now;
            game.Answer(true);
        }

        return agreed;
    }

    private bool Fertilize(long now)
    {
        // The planting window isn't open for this, and never says so. Its number and the bags do.
        if (agreed || game.ChoosesFor != Fertilizes || !game.BagsOpen)
        {
            return true;
        }

        if (!game.ItemMenuOpen)
        {
            handedAt ??= now;
            return game.OpenItemMenu(TendPlan.Fertilizer);
        }

        if (handedAt is not null && game.FertilizeLine is { } line)
        {
            (agreed, handedAt) = (true, now);
            game.ChooseLine(line);
            return true;
        }

        // The menu of something else, or one from before the game was ready. The next one is opened afresh.
        game.CloseItemMenu();
        return true;
    }
}
