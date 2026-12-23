using EstateKeeper.Core.Characters;

namespace EstateKeeper.Core.Money;

/// <summary>Which characters a goal counts on, and the gil they have.</summary>
public static class BudgetMath
{
    /// <summary>Gets the characters a goal counts.</summary>
    public static IReadOnlyList<TrackedCharacter> CharactersIn(Budget budget, IEnumerable<TrackedCharacter> characters)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(characters);
        return budget.Scope switch
        {
            BudgetScope.Account => characters.Where(c => string.Equals(c.AccountTag, budget.AccountTag, StringComparison.OrdinalIgnoreCase)).ToList(),
            BudgetScope.Character => characters.Where(c => c.ContentId == budget.CharacterId).ToList(),
            _ => characters.ToList(),
        };
    }

    /// <summary>
    /// Gets all the gil of the characters a goal counts, whatever other goals need of it, with that of their retainers where
    /// the goal counts those too. Null when none of it was ever read. What a goal is left with is in <see cref="SavingPlan"/>.
    /// </summary>
    public static long? GilFor(Budget budget, IEnumerable<TrackedCharacter> characters, IEnumerable<GilSnapshot> gil)
    {
        ArgumentNullException.ThrowIfNull(gil);
        var counted = CharactersIn(budget, characters).Select(c => c.ContentId).ToHashSet();
        var seen = gil.Where(g => counted.Contains(g.CharacterId)).ToList();
        return seen.Count == 0 ? null : seen.Sum(g => g.Gil + (budget.IncludeRetainers ? g.RetainerGil ?? 0 : 0));
    }
}
