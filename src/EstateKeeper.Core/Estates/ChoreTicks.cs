namespace EstateKeeper.Core.Estates;

/// <summary>A chore that ticks itself, for the player to add.</summary>
/// <param name="Title">What it's called.</param>
/// <param name="Every">How often it comes round.</param>
/// <param name="Work">What ticks it.</param>
/// <param name="When">When that is, to follow "ticks itself".</param>
public sealed record ChoreSuggestion(string Title, TimeSpan Every, Housework Work, string When)
{
    /// <summary>Makes the chore.</summary>
    public Chore ToChore() => new() { Title = Title, Every = Every, TicksOn = Work, Roulettes = Work == Housework.Roulettes ? [5, 1, 6] : null };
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
        new("Daily roulettes", TimeSpan.FromDays(1), Housework.Roulettes, "as you finish the ones you pick"),
        new("Tribal quests", TimeSpan.FromDays(1), Housework.SocietyQuests, "as you finish the day's quests"),
        new("Tend the garden", TimeSpan.FromDays(1), Housework.Garden, "when you tend a crop at one of your homes"),
        new("Train and feed chocobos", TimeSpan.FromHours(1), Housework.Chocobo, "when you train or feed one"),
        new("Clean the stable", TimeSpan.FromDays(7), Housework.Stable, "when you clean one"),
        new("Check the retainers", TimeSpan.FromDays(1), Housework.Retainers, "when you open your retainers"),
    ];

    // The same work again so soon is the next crop in the same patch: nothing new to save.
    private static readonly TimeSpan SameRound = TimeSpan.FromMinutes(1);

    // Chores that were offered before and aren't suggested any more. A list for all homes has no use for one home's visit,
    // and most players rarely get mail (Renomaly, 2026-12-30). Whoever has one keeps it, and it still ticks itself.
    private const string Mail = "Check the mail";
    private const string MailAndRetainers = "Check the mail and retainers";
    private const string VisitHome = "Visit this home";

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
        return chore.TicksOn ?? chore.Title switch
        {
            Mail => Housework.Mail,
            MailAndRetainers => Housework.Mail | Housework.Retainers,
            VisitHome => Housework.Visit,
            // Not what the game counts by the day: that was never offered without being saved.
            _ => Suggestions.FirstOrDefault(s => s.Title == chore.Title && !GameDay.Counts(s.Work))?.Work ?? Housework.None,
        };
    }

    /// <summary>Gets what a chore the player ticks sounds like, or <see cref="Housework.None"/>. It only ever makes its row ask.</summary>
    public static Housework SoundsLike(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var words = title.ToLowerInvariant().Split([' ', ',', '.', '/', '-', '\''], StringSplitOptions.RemoveEmptyEntries);
        return Hints.FirstOrDefault(h => h.Words.Any(words.Contains)).Work;
    }

    /// <summary>Gets the suggestions that no chore covers yet.</summary>
    public static IReadOnlyList<ChoreSuggestion> NotYet(IReadOnlyList<Chore> chores)
    {
        ArgumentNullException.ThrowIfNull(chores);
        return [.. Suggestions.Where(s => chores.All(c => (WorkOf(c) & s.Work) == 0))];
    }

    /// <summary>Says how a chore ticks itself, or null when the player does it.</summary>
    public static string? About(Chore chore)
    {
        var where = chore is { HomeId: not null } ? "at this home" : "at any of your homes";
        return WorkOf(chore) switch
        {
            Housework.Garden => $"Ticks itself when you tend or plant a crop {where}.",
            Housework.Chocobo => $"Ticks itself when you train or feed a chocobo {where}.",
            Housework.Stable => $"Ticks itself when you clean the stable {where}.",
            Housework.Mail => "Ticks itself when you open your mail, wherever you are.",
            Housework.Retainers => "Ticks itself when you open your retainers, wherever you are.",
            Housework.Visit => $"Ticks itself when you go inside {where[3..]}.",
            Housework.Roulettes => "Ticks itself when the character you're playing has finished all of these. They start over with the game's daily reset.",
            Housework.SocietyQuests => "Ticks itself when the character you're playing has finished this many. They start over with the game's daily reset.",
            Housework.Mail | Housework.Retainers => "Ticks itself once you've opened your mail and your retainers, wherever you are.",
            _ => null,
        };
    }

    /// <summary>Gets a value indicating whether a chore can be for one home. What belongs to a character can't.</summary>
    public static bool CanHaveHome(Chore chore) => WorkOf(chore) is var work && (work == Housework.None || HouseworkSigns.AtHome(work));

    /// <summary>Gets what was seen that may have been a chore the player ticks, while it's due, or null.</summary>
    public static (Housework Work, DateTimeOffset At)? LooksDone(Chore chore, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chore);
        return WorkOf(chore) == Housework.None && chore.IsDue(now) && chore is { SeenWork: { } work, SeenAt: { } at } && now - at <= chore.Every ? (work, at) : null;
    }

    /// <summary>Notes on the chores what the player has just done.</summary>
    /// <param name="chores">The chores.</param>
    /// <param name="seen">What they did, where and when.</param>
    /// <returns>Whether anything changed, so it has to be saved.</returns>
    public static bool Seen(IReadOnlyList<Chore> chores, HouseworkSeen seen)
    {
        ArgumentNullException.ThrowIfNull(chores);
        ArgumentNullException.ThrowIfNull(seen);
        var (work, homes, now) = seen;
        var changed = false;
        foreach (var chore in chores.Where(c => c.HomeId is not { } only || homes.Any(h => h.Id == only)))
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

    /// <summary>
    /// Goes by the game's count for the character being played: the chore is done or it isn't, whoever played before.
    /// </summary>
    /// <returns>Whether anything changed, so it has to be saved.</returns>
    public static bool Counted(IReadOnlyList<Chore> chores, DayCount count, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chores);
        var changed = false;
        foreach (var chore in chores)
        {
            if (GameDay.Progress(chore, count, now) is not { } progress || progress.Done >= progress.Of != chore.IsDue(now))
            {
                continue;
            }

            chore.LastDoneAt = progress.Done >= progress.Of ? now : null;
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Gets the chores with a reminder that came due between two moments. What the game counts by the day comes due with it.
    /// </summary>
    public static IReadOnlyList<Chore> CameDue(IReadOnlyList<Chore> chores, DateTimeOffset since, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chores);
        return [.. chores.Where(c => c.Remind && c.IsDue(now) && (GameDay.Counts(WorkOf(c)) ? GameDay.After(since) <= now : c.LastDoneAt is not null && c.DueAt(now) > since))];
    }

    /// <summary>Gets a chore the player was reminded of while it's still to do, or null once it's done or taken off the list.</summary>
    /// <param name="chores">The chores.</param>
    /// <param name="id">The chore's id.</param>
    /// <param name="now">The time.</param>
    public static Chore? StillDue(IReadOnlyList<Chore> chores, Guid id, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chores);
        return chores.FirstOrDefault(c => c.Id == id && c.IsDue(now));
    }

    /// <summary>
    /// Takes the chores that earlier releases kept with each home into the one list (Renomaly, 2026-12-27: "the Chores list
    /// shouldn't be locked to a home"). One that ticks itself is for every home, and so is one that several homes had. Another
    /// keeps its home, unless there's only one.
    /// </summary>
    /// <param name="chores">The list for all homes.</param>
    /// <param name="homes">The player's homes and the ones shared with them.</param>
    /// <returns>Whether there was anything to move.</returns>
    public static bool Gather(List<Chore> chores, IReadOnlyList<Estate> homes)
    {
        ArgumentNullException.ThrowIfNull(chores);
        ArgumentNullException.ThrowIfNull(homes);
        var moved = false;
        foreach (var home in homes)
        {
            foreach (var chore in home.Chores ?? [])
            {
                moved = true;
                var work = WorkOf(chore);
                var visit = work == Housework.Visit;
                var same = visit ? null : chores.Find(c => work == Housework.None
                    ? WorkOf(c) == Housework.None && string.Equals(c.Title.Trim(), chore.Title.Trim(), StringComparison.OrdinalIgnoreCase)
                    : WorkOf(c) == work);
                if (same is null)
                {
                    chore.HomeId = (work == Housework.None || visit) && homes.Count > 1 ? home.Id : null;
                    chores.Add(chore);
                    continue;
                }

                // Done at one home was done, and none is asked for less often than before.
                same.HomeId = same.HomeId == home.Id ? home.Id : null;
                same.Remind |= chore.Remind;
                same.Every = chore.Every < same.Every ? chore.Every : same.Every;
                if (chore.LastDoneAt > (same.LastDoneAt ?? DateTimeOffset.MinValue))
                {
                    (same.LastDoneAt, same.DoneBefore) = (chore.LastDoneAt, chore.DoneBefore);
                }
            }

            home.Chores = [];
        }

        return moved;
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
