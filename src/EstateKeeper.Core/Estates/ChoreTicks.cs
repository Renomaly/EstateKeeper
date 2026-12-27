namespace EstateKeeper.Core.Estates;

/// <summary>What EstateKeeper can see a player do for a chore. Saved as a number, so keep the values.</summary>
[Flags]
public enum ChoreWork
{
    /// <summary>Nothing: the player ticks the chore.</summary>
    None = 0,

    /// <summary>Tending or planting a crop, in a garden patch or a flowerpot.</summary>
    Garden = 1,

    /// <summary>Training or feeding a stabled chocobo.</summary>
    Chocobo = 2,

    /// <summary>Cleaning the chocobo stable.</summary>
    Stable = 4,

    /// <summary>Opening the letters at a mailbox or a delivery moogle.</summary>
    Mail = 8,

    /// <summary>Opening the retainers at a summoning bell.</summary>
    Retainers = 16,
}

/// <summary>
/// Ticks chores by what the player is seen doing (Renomaly, 2026-12-27: "chores that tick themselves"). It only goes by the
/// game's numbered messages and the windows the player opens, so it works in every client language and sends nothing.
/// </summary>
public static class ChoreTicks
{
    /// <summary>What can be chosen for a chore, with the words for each.</summary>
    public static IReadOnlyList<(ChoreWork Work, string Words)> Choices { get; } =
    [
        (ChoreWork.None, "Only when I tick it"),
        (ChoreWork.Garden, "When I tend the garden"),
        (ChoreWork.Chocobo, "When I train or feed a chocobo"),
        (ChoreWork.Stable, "When I clean the stable"),
        (ChoreWork.Mail, "When I open my mail"),
        (ChoreWork.Retainers, "When I open my retainers"),
        (ChoreWork.Mail | ChoreWork.Retainers, "After my mail and retainers"),
    ];

    // The same work again so soon is the next crop in the same patch: nothing new to save.
    private static readonly TimeSpan SameRound = TimeSpan.FromMinutes(1);

    // The chores offered in the menu, now and in earlier releases. Only these tick by themselves without being told to:
    // a chore the player named could mean something else.
    private static readonly Dictionary<string, ChoreWork> Offered = new(StringComparer.Ordinal)
    {
        ["Tend the garden"] = ChoreWork.Garden,
        ["Train and feed chocobos"] = ChoreWork.Chocobo,
        ["Check the mail"] = ChoreWork.Mail,
        ["Check the retainers"] = ChoreWork.Retainers,
        ["Check the mail and retainers"] = ChoreWork.Mail | ChoreWork.Retainers,
    };

    private static readonly (string[] Words, ChoreWork Work)[] Hints =
    [
        (["stable", "stables"], ChoreWork.Stable),
        (["garden", "crop", "crops", "flowerpot", "flowerpots", "water"], ChoreWork.Garden),
        (["chocobo", "chocobos"], ChoreWork.Chocobo),
        (["mail", "letters", "mailbox"], ChoreWork.Mail),
        (["retainer", "retainers", "ventures"], ChoreWork.Retainers),
    ];

    /// <summary>Gets the work one of the game's messages stands for. The numbers are rows of its LogMessage sheet.</summary>
    /// <param name="logMessage">The message's number.</param>
    /// <returns>The work, or <see cref="ChoreWork.None"/>.</returns>
    public static ChoreWork OfMessage(uint logMessage) => logMessage switch
    {
        // Planted in a patch, tended; planted in a flowerpot, tended.
        4015 or 4017 or 3448 or 3450 => ChoreWork.Garden,

        // The chocobo gained experience; it ate.
        4466 or 4495 => ChoreWork.Chocobo,
        4474 => ChoreWork.Stable,
        _ => ChoreWork.None,
    };

    /// <summary>Gets a value indicating whether the work is done at one home. The mail and the retainers are the same everywhere.</summary>
    public static bool AtHome(ChoreWork work) => (work & (ChoreWork.Garden | ChoreWork.Chocobo | ChoreWork.Stable)) != 0;

    /// <summary>Gets what ticks a chore: what the player chose or, for one that EstateKeeper offered, what it's for.</summary>
    public static ChoreWork WorkOf(Chore chore)
    {
        ArgumentNullException.ThrowIfNull(chore);
        return chore.TicksOn ?? Offered.GetValueOrDefault(chore.Title);
    }

    /// <summary>Guesses what a new chore is for from its name, to fill in the choice the player sees and can change.</summary>
    public static ChoreWork Suggest(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (Offered.TryGetValue(title.Trim(), out var offered))
        {
            return offered;
        }

        var words = title.ToLowerInvariant().Split([' ', ',', '.', '/', '-', '\''], StringSplitOptions.RemoveEmptyEntries);
        var found = Hints.Where(h => h.Words.Any(words.Contains)).Select(h => h.Work).ToList();
        return found switch
        {
            [] => ChoreWork.None,
            [ChoreWork.Mail, ChoreWork.Retainers] => ChoreWork.Mail | ChoreWork.Retainers,
            _ => found[0],
        };
    }

    /// <summary>Gets the words for a choice.</summary>
    public static string WordsOf(ChoreWork work) =>
        Choices.FirstOrDefault(c => c.Work == work) is { Words: { } words } ? words : Choices[0].Words;

    /// <summary>Says how a chore ticks itself, or null when the player does it.</summary>
    public static string? About(Chore chore) => WorkOf(chore) switch
    {
        ChoreWork.Garden => "Ticks itself when you tend or plant a crop here.",
        ChoreWork.Chocobo => "Ticks itself when you train or feed a chocobo here.",
        ChoreWork.Stable => "Ticks itself when you clean the stable here.",
        ChoreWork.Mail => "Ticks itself when you open your mail, wherever you are.",
        ChoreWork.Retainers => "Ticks itself when you open your retainers, wherever you are.",
        ChoreWork.Mail | ChoreWork.Retainers => "Ticks itself once you've opened your mail and your retainers, wherever you are.",
        _ => null,
    };

    /// <summary>Ticks what the player has just done.</summary>
    /// <param name="homes">The homes it was done for: the one they're at, or all of the character's.</param>
    /// <param name="work">What they did.</param>
    /// <param name="now">When.</param>
    /// <returns>Whether anything changed, so it has to be saved.</returns>
    public static bool Seen(IEnumerable<Estate> homes, ChoreWork work, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(homes);
        var changed = false;
        foreach (var chore in homes.SelectMany(h => h.Chores))
        {
            var all = WorkOf(chore);
            if ((all & work) == 0 || (chore.LastDoneAt is { } done && now >= done && now - done < SameRound))
            {
                continue;
            }

            // A chore of two halves waits for the other one, for as long as its round.
            var half = chore.HalfAt is { } at && now - at <= chore.Every ? chore.HalfDone ?? ChoreWork.None : ChoreWork.None;
            if ((all & ~(half | work)) == 0)
            {
                Tick(chore, now);
                changed = true;
            }
            else if (half != (half | (all & work)))
            {
                (chore.HalfDone, chore.HalfAt) = (half | (all & work), now);
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Marks a chore done.</summary>
    public static void Tick(Chore chore, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chore);

        // Done again while its tick still shows is the same time round, so taking the tick away goes back to before it.
        if (ChoreText.When(chore, now, TimeZoneInfo.Utc).State != ChoreState.Done)
        {
            chore.DoneBefore = chore.LastDoneAt;
        }

        (chore.LastDoneAt, chore.HalfDone, chore.HalfAt) = (now, null, null);
    }

    /// <summary>Takes a chore's tick away: it's due again when it was before.</summary>
    public static void Untick(Chore chore)
    {
        ArgumentNullException.ThrowIfNull(chore);
        (chore.LastDoneAt, chore.DoneBefore) = (chore.DoneBefore, null);
    }
}
