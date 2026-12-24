using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Money;

/// <summary>
/// Finds the win that reaches a goal, so a goal whose plot is won stops asking for the plot's gil and for more entries. The
/// player says when it's done: there may still be a house to build and rooms to furnish.
/// </summary>
public static class GoalWins
{
    /// <summary>
    /// Gets the win for each goal that has one. A win counts for one goal: the first that asked for just such a plot, and that
    /// the player had when the results came out.
    /// </summary>
    /// <param name="goals">The goals, the first in line first.</param>
    /// <param name="entries">The entries.</param>
    /// <param name="characters">The player's characters.</param>
    /// <param name="now">The time.</param>
    public static IReadOnlyDictionary<Guid, LotteryEntry> Of(IEnumerable<Budget> goals, EntryLedger entries, IReadOnlyList<TrackedCharacter> characters, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(characters);

        // A win that nobody claimed in time is gone, unless the player says that it was claimed.
        var won = entries.All.Where(e => e.Outcome == EntryOutcome.Claimed || (e.Outcome == EntryOutcome.Won && now < entries.CycleOf(e).EndsAt)).ToList();
        var wins = new Dictionary<Guid, LotteryEntry>();
        foreach (var goal in goals.Where(g => g.IsActive && g.IsHouse))
        {
            if (won.FirstOrDefault(e => Reaches(goal, e, characters) && HadThen(goal, entries, e, now)) is { } win)
            {
                wins[goal.Id] = win;
                won.Remove(win);
            }
        }

        return wins;
    }

    /// <summary>
    /// Gets the goals that a win of an earlier lottery has reached. Nobody has to enter for those any more.
    /// </summary>
    /// <param name="period">The start of the entry period that counts as this lottery.</param>
    /// <param name="goals">Every goal.</param>
    /// <param name="entries">The entries.</param>
    /// <param name="characters">The player's characters.</param>
    /// <param name="now">The time.</param>
    public static IReadOnlySet<Guid> Before(DateTimeOffset period, IEnumerable<Budget> goals, EntryLedger entries, IReadOnlyList<TrackedCharacter> characters, DateTimeOffset now) =>
        Of(HousingGoals.Active(goals), entries, characters, now).Where(w => w.Value.CycleStart < period).Select(w => w.Key).ToHashSet();

    private static bool Reaches(Budget goal, LotteryEntry entry, IReadOnlyList<TrackedCharacter> characters) =>
        entry.Buyer == goal.Buyer
        && entry.Size == goal.Size
        && (goal.Districts.Count == 0 || goal.Districts.Contains(entry.District))
        && (goal.World.Length == 0 || string.Equals(goal.World, entry.World, StringComparison.OrdinalIgnoreCase))
        && (goal.Buyer == BuyerType.FreeCompany || BudgetMath.CharactersIn(goal, characters).Any(c => c.ContentId == entry.CharacterId));

    // A goal has a reading of its gil from its first day on. Without one, only a win of this lottery is sure to be newer.
    private static bool HadThen(Budget goal, EntryLedger entries, LotteryEntry entry, DateTimeOffset now) =>
        goal.Progress.Count > 0 ? entries.CycleOf(entry).ResultsStartAt >= goal.Progress[0].Day : now < entries.CycleOf(entry).EndsAt;
}
