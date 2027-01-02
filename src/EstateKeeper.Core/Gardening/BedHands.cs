namespace EstateKeeper.Core.Gardening;

/// <summary>What the menu of a bed or flowerpot offers.</summary>
public enum BedLine
{
    /// <summary>"Plant Seeds"</summary>
    Plant,

    /// <summary>"Fertilize Crop"</summary>
    Fertilize,

    /// <summary>"Tend Crop"</summary>
    Tend,

    /// <summary>"Remove Crop"</summary>
    Remove,

    /// <summary>"Harvest Crop"</summary>
    Harvest,

    /// <summary>"Quit"</summary>
    Quit,

    /// <summary>"Yes", when the game asks whether the crop is to be removed.</summary>
    Yes,

    /// <summary>"No" to that.</summary>
    No,
}

/// <summary>The beds as whoever clicks them sees them: the game's own, or those of a test.</summary>
public interface IBedGame
{
    /// <summary>Gets why the work can't go on, or <see cref="TendEnd.None"/>.</summary>
    TendEnd Hindered { get; }

    /// <summary>Gets a value indicating whether the character can click something: it stands there and isn't busy with anything.</summary>
    bool Free { get; }

    /// <summary>Gets when the game last said that it won't do something to a bed, and whether that's for the rest of the day.</summary>
    (DateTimeOffset At, bool ForToday)? Refusal { get; }

    /// <summary>Gets a value indicating whether there's room in the player's bags for a harvest.</summary>
    bool HasRoom { get; }

    /// <summary>Gets a value indicating whether the game is telling something, and waits for a click to go on.</summary>
    bool Talks { get; }

    /// <summary>Gets a value indicating whether the game asks in a window of its own if the crop is to be removed.</summary>
    bool Asks { get; }

    /// <summary>Gets the lines of the open menu, or null when none is open. A line that a bed doesn't have is null.</summary>
    IReadOnlyList<BedLine?>? Menu { get; }

    /// <summary>Gets whether the character reaches a bed from where they are, or null when its patch doesn't stand there.</summary>
    /// <param name="step">What's to be done, and where.</param>
    bool? Reaches(TendStep step);

    /// <summary>Goes on walking to it.</summary>
    /// <param name="step">What's to be done, and where.</param>
    /// <returns>Why the character can't get there, or <see cref="TendEnd.None"/>.</returns>
    TendEnd Approach(TendStep step);

    /// <summary>Stands still.</summary>
    void Stay();

    /// <summary>Clicks the bed.</summary>
    /// <param name="step">What's to be done, and where.</param>
    void Click(TendStep step);

    /// <summary>Clicks what the game is telling away.</summary>
    void HearOn();

    /// <summary>Chooses a line of the open menu.</summary>
    /// <param name="line">The line, from 0.</param>
    void Choose(int line);

    /// <summary>Answers what the game asks.</summary>
    /// <param name="yes">The answer.</param>
    void Answer(bool yes);

    /// <summary>Hands over the seed and the soil, or the fertilizer, once the game wants them.</summary>
    /// <param name="step">What's to be done, and with what.</param>
    /// <returns>Whether that may still work.</returns>
    bool Give(TendStep step);

    /// <summary>Takes back what was handed over and not used, and closes the window for it.</summary>
    void TakeBack();
}

/// <summary>
/// Works on the beds of the game the way a player does: goes there, clicks a bed, reads what the game says about it, and chooses from
/// its menu only if everything is as expected. Whether it worked shows in what EstateKeeper knows about the bed, because the game's
/// answer is recorded as it is when the player does the same (<see cref="GardenSight"/>).
/// </summary>
/// <param name="game">The game.</param>
/// <param name="clock">The time that the garden goes by.</param>
public sealed class BedHands(IBedGame game, Func<DateTimeOffset> clock) : IGardenHands
{
    /// <summary>The time between two clicks.</summary>
    public static readonly TimeSpan Beat = TimeSpan.FromSeconds(0.3);

    /// <summary>How long after a click that opened nothing the bed is clicked again.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(3);

    private TendStep? step;
    private DateTimeOffset? clicked;
    private DateTimeOffset? chosen;
    private DateTimeOffset last;
    private int fertilized;
    private TendEnd stuck;

    /// <inheritdoc/>
    public TendEnd Hindered => game.Hindered switch
    {
        // Between two rounds the player may walk about.
        TendEnd.Moved when step is null => TendEnd.None,
        TendEnd.None when stuck is not TendEnd.None => stuck,
        TendEnd.None when game.Refusal is { ForToday: true } no && no.At >= chosen => TendEnd.EnoughToday,
        var why => why,
    };

    /// <inheritdoc/>
    public void Begin(TendStep step) => (this.step, clicked, chosen, stuck) = (step, null, null, TendEnd.None);

    /// <inheritdoc/>
    public TendReply Work()
    {
        if (step is null)
        {
            return TendReply.Busy;
        }

        var now = clock();
        if (chosen is { } since && Told(step, since) is { } told)
        {
            return told;
        }

        // One click after the other, as a hand does.
        if (now - last < Beat)
        {
            return TendReply.Busy;
        }

        if (game.Asks)
        {
            var yes = chosen is not null && step.Job == TendJob.Remove;
            Do(() => game.Answer(yes), now);
            return yes || clicked is null ? TendReply.Busy : TendReply.NotAsExpected;
        }

        if (game.Talks)
        {
            Do(game.HearOn, now);
            return TendReply.Busy;
        }

        if (game.Menu is { } menu)
        {
            return Choose(menu, now);
        }

        if (chosen is not null)
        {
            return step.Job is TendJob.Plant or TendJob.Lend or TendJob.Fertilize && !game.Give(step) ? TendReply.NotAsExpected : TendReply.Busy;
        }

        if (clicked is null && !Near())
        {
            return game.Reaches(step) is null ? TendReply.NotAsExpected : TendReply.Busy;
        }

        if (game.Free && (clicked is null || now - clicked >= Again))
        {
            clicked = now;
            Do(() => game.Click(step), now);
        }

        return TendReply.Busy;
    }

    /// <inheritdoc/>
    public void LetGo()
    {
        game.Stay();
        game.TakeBack();
        if (step is not null)
        {
            if (game.Asks)
            {
                game.Answer(false);
            }
            else if (game.Menu is { } menu)
            {
                Quit(menu);
            }
        }

        step = null;
    }

    // Goes to the bed, and stands still once it's in reach.
    private bool Near()
    {
        if (game.Reaches(step!) == true)
        {
            game.Stay();
            return true;
        }

        if (game.Reaches(step!) == false)
        {
            stuck = game.Approach(step!);
        }

        return false;
    }

    private TendReply Choose(IReadOnlyList<BedLine?> menu, DateTimeOffset now)
    {
        // The menu of another bed, or of this one from before.
        if (clicked is not { } since)
        {
            Do(() => Quit(menu), now);
            return TendReply.Busy;
        }

        if (chosen is not null)
        {
            // Removing asks once more. Any other menu only comes back when nothing came of it.
            if (step!.Job == TendJob.Remove && Line(menu, BedLine.Yes) is { } yes)
            {
                Do(() => game.Choose(yes), now);
                return TendReply.Busy;
            }

            return now - chosen >= Again ? TendReply.NotAsExpected : TendReply.Busy;
        }

        // What the game says about the bed counts, whatever was expected. Without that nothing is done to it.
        var bed = step!.Bed;
        if (!(bed.SeenAt >= since))
        {
            return TendReply.NotAsExpected;
        }

        if (step.Job == TendJob.Look)
        {
            return TendReply.Done;
        }

        var same = step.Crop is null || bed.Crop == step.Crop.Id;
        var (fits, choice) = step.Job switch
        {
            TendJob.Water => (bed.Look is BedLook.Well or BedLook.Wilting && same, BedLine.Tend),
            TendJob.Fertilize => (bed.Look is BedLook.Well or BedLook.Wilting && same, BedLine.Fertilize),
            TendJob.Harvest => (bed.Look == BedLook.Ready && same, BedLine.Harvest),
            TendJob.Remove => (bed.Look is BedLook.Well or BedLook.Wilting && step.Crop is not null && same, BedLine.Remove),
            TendJob.Plant or TendJob.Lend => (bed.Look == BedLook.Empty && step.Crop is not null, BedLine.Plant),
            _ => (false, BedLine.Quit),
        };
        if (!fits || Line(menu, choice) is not { } line)
        {
            return TendReply.NotAsExpected;
        }

        if (step.Job == TendJob.Harvest && !game.HasRoom)
        {
            return TendReply.BagsFull;
        }

        (chosen, fertilized) = (now, bed.Fertilized);
        Do(() => game.Choose(line), now);
        return TendReply.Busy;
    }

    // What became of it, by what is known about the bed since it was chosen. Null while the game hasn't said anything.
    private TendReply? Told(TendStep step, DateTimeOffset since)
    {
        var bed = step.Bed;
        var done = step.Job switch
        {
            TendJob.Water => bed.WateredAt >= since,
            TendJob.Harvest or TendJob.Remove => bed.Look == BedLook.Empty && bed.SeenAt >= since,
            TendJob.Plant or TendJob.Lend => bed.PlantedAt >= since && bed.Crop == step.Crop!.Id,
            TendJob.Fertilize => bed.Fertilized > fertilized,
            _ => false,
        };
        return done ? TendReply.Done : game.Refusal is { ForToday: false } no && no.At >= since ? TendReply.NotAsExpected : null;
    }

    private void Do(Action click, DateTimeOffset now)
    {
        last = now;
        click();
    }

    private void Quit(IReadOnlyList<BedLine?> menu)
    {
        if ((Line(menu, BedLine.Quit) ?? Line(menu, BedLine.No)) is { } line)
        {
            game.Choose(line);
        }
    }

    private static int? Line(IReadOnlyList<BedLine?> menu, BedLine choice)
    {
        for (var i = 0; i < menu.Count; i++)
        {
            if (menu[i] == choice)
            {
                return i;
            }
        }

        return null;
    }
}
