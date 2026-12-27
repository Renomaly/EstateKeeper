namespace EstateKeeper.Core.Estates;

/// <summary>A chore that ticks itself, for the player to add.</summary>
/// <param name="Title">What it's called.</param>
/// <param name="Every">How often it comes round.</param>
/// <param name="Work">What ticks it.</param>
/// <param name="When">When that is, to follow "ticks itself".</param>
public sealed record ChoreSuggestion(string Title, TimeSpan Every, Housework Work, string When)
{
    /// <summary>Makes the chore.</summary>
    public Chore ToChore() => new() { Title = Title, Every = Every, TicksOn = Work };
}

/// <summary>
/// What seen housework does to the chores (Renomaly, 2026-12-27: "chores that tick themselves"). One that EstateKeeper
/// suggested is ticked. One the player named is theirs to tick: when it sounds like what was seen, its row asks whether
/// that was it.
/// </summary>
public static class ChoreTicks
{
    /// <summary>
    /// The chores EstateKeeper suggests, which all tick themselves (Renomaly, 2026-12-27: "have suggested chores that tick
    /// themselves that the player can add to their chores"). A chore the player makes is ticked by hand.
    /// </summary>
    public static IReadOnlyList<ChoreSuggestion> Suggestions { get; } =
    [
        new("Tend the garden", TimeSpan.FromDays(1), Housework.Garden, "when you tend a crop here"),
        new("Train and feed chocobos", TimeSpan.FromHours(1), Housework.Chocobo, "when you train or feed one here"),
        new("Clean the stable", TimeSpan.FromDays(7), Housework.Stable, "when you clean it here"),
        new("Check the mail", TimeSpan.FromDays(1), Housework.Mail, "when you open your mail"),
        new("Check the retainers", TimeSpan.FromDays(1), Housework.Retainers, "when you open your retainers"),
        new("Visit this home", TimeSpan.FromDays(7), Housework.Visit, "when you go inside"),
    ];

    // The same work again so soon is the next crop in the same patch: nothing new to save.
    private static readonly TimeSpan SameRound = TimeSpan.FromMinutes(1);

    // The one chore earlier releases offered that isn't suggested any more.
    private const string MailAndRetainers = "Check the mail and retainers";

    // What the player's own chores may be about, by their words. English only, as is the plugin.
    private static readonly (string[] Words, Housework Work)[] Hints =
    [
        (["stable", "stables"], Housework.Stable),
        (["garden", "gardening", "crop", "crops", "flowerpot", "flowerpots"], Housework.Garden),
        (["chocobo", "chocobos"], Housework.Chocobo),
        (["mail", "letters", "mailbox"], Housework.Mail),
        (["retainer", "retainers", "ventures"], Housework.Retainers),
        (["visit"], Housework.Visit),
    ];

    /// <summary>
    /// Gets what ticks a chore, or <see cref="Housework.None"/> when the player does. One from before chores ticked themselves
    /// has nothing saved: it goes by its name, when that is exactly one that EstateKeeper offered.
    /// </summary>
    public static Housework WorkOf(Chore chore)
    {
        ArgumentNullException.ThrowIfNull(chore);
        return chore.TicksOn ?? (chore.Title == MailAndRetainers ? Housework.Mail | Housework.Retainers : Suggestions.FirstOrDefault(s => s.Title == chore.Title)?.Work ?? Housework.None);
    }

    /// <summary>Gets what a chore the player ticks sounds like, or <see cref="Housework.None"/>. It only ever makes its row ask.</summary>
    public static Housework SoundsLike(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var words = title.ToLowerInvariant().Split([' ', ',', '.', '/', '-', '\''], StringSplitOptions.RemoveEmptyEntries);
        return Hints.FirstOrDefault(h => h.Words.Any(words.Contains)).Work;
    }

    /// <summary>
    /// Gets the suggestions that no chore of a home covers yet. A visit is only suggested where the game doesn't count the
    /// days: a house has its visit timer.
    /// </summary>
    public static IReadOnlyList<ChoreSuggestion> NotYet(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return [.. Suggestions.Where(s => home.Chores.TrueForAll(c => (WorkOf(c) & s.Work) == 0) && (s.Work != Housework.Visit || !home.CanBeDemolished))];
    }

    /// <summary>Says how a chore ticks itself, or null when the player does it.</summary>
    public static string? About(Chore chore) => WorkOf(chore) switch
    {
        Housework.Garden => "Ticks itself when you tend or plant a crop here.",
        Housework.Chocobo => "Ticks itself when you train or feed a chocobo here.",
        Housework.Stable => "Ticks itself when you clean the stable here.",
        Housework.Mail => "Ticks itself when you open your mail, wherever you are.",
        Housework.Retainers => "Ticks itself when you open your retainers, wherever you are.",
        Housework.Visit => "Ticks itself when you go inside.",
        Housework.Mail | Housework.Retainers => "Ticks itself once you've opened your mail and your retainers, wherever you are.",
        _ => null,
    };

    /// <summary>Gets what was seen that may have been a chore the player ticks, while it's due, or null.</summary>
    public static (Housework Work, DateTimeOffset At)? LooksDone(Chore chore, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chore);
        return WorkOf(chore) == Housework.None && chore.IsDue(now) && chore is { SeenWork: { } work, SeenAt: { } at } && now - at <= chore.Every ? (work, at) : null;
    }

    /// <summary>Notes on the chores what the player has just done.</summary>
    /// <param name="seen">What they did, for which homes and when.</param>
    /// <returns>Whether anything changed, so it has to be saved.</returns>
    public static bool Seen(HouseworkSeen seen)
    {
        ArgumentNullException.ThrowIfNull(seen);
        var (work, homes, now) = seen;
        var changed = false;
        foreach (var chore in homes.SelectMany(h => h.Chores))
        {
            var all = WorkOf(chore);
            if (all == Housework.None)
            {
                // The player's own: its row asks, and only while there's something to tick.
                if (SoundsLike(chore.Title) == work && chore.IsDue(now) && !(chore.SeenAt is { } last && now >= last && now - last < SameRound))
                {
                    (chore.SeenWork, chore.SeenAt) = (work, now);
                    changed = true;
                }

                continue;
            }

            if ((all & work) == 0 || (chore.LastDoneAt is { } done && now >= done && now - done < SameRound))
            {
                continue;
            }

            // A chore of two halves waits for the other one, for as long as its round.
            var half = chore.SeenAt is { } at && now - at <= chore.Every ? chore.SeenWork ?? Housework.None : Housework.None;
            if ((all & ~(half | work)) == 0)
            {
                Tick(chore, now);
                changed = true;
            }
            else if (half != (half | (all & work)))
            {
                (chore.SeenWork, chore.SeenAt) = (half | (all & work), now);
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Marks a chore done.</summary>
    public static void Tick(Chore chore, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chore);

        // Done again before it's due is the same time round, so taking the tick away goes back to before it.
        if (chore.IsDue(now))
        {
            chore.DoneBefore = chore.LastDoneAt;
        }

        (chore.LastDoneAt, chore.SeenWork, chore.SeenAt) = (now, null, null);
    }

    /// <summary>Takes a chore's tick away: it's due again when it was before.</summary>
    public static void Untick(Chore chore)
    {
        ArgumentNullException.ThrowIfNull(chore);
        (chore.LastDoneAt, chore.DoneBefore) = (chore.DoneBefore, null);
    }
}
