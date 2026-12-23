using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Money;

/// <summary>
/// The rules for a house that takes the place of another. On a path such as "a small FC house now, a large one later" the
/// second step is a move: a Free Company can only own one house, so about 15% of the first plot's price comes off the second
/// (<see cref="RelocationMath"/>), and the house brings its construction permit along.
/// </summary>
public static class GoalPathMath
{
    /// <summary>Gets whether a budget line is a construction permit.</summary>
    public static bool IsPermit(BudgetLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Title.EndsWith("construction permit", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets whether a house moves to <paramref name="goal"/>'s plot, or a new one is built there. It moves when the goal
    /// replaces a house the player owns, and when it follows a goal for the same kind of owner and the same characters: a
    /// Free Company owns one house, and a personal upgrade moves the house the earlier step bought.
    /// </summary>
    /// <param name="goal">The goal.</param>
    /// <param name="previous">The goal that leads to it, if any.</param>
    public static bool Moves(Budget goal, Budget? previous)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return goal.IsHouse
            && (goal.ReplacesEstateId is not null || (previous is { IsHouse: true } && previous.Buyer == goal.Buyer && SameCharacters(previous, goal)));
    }

    /// <summary>
    /// Gets whether two goals count the same characters' gil, so they're for the same owner: two personal goals for
    /// different characters are two houses, not a move.
    /// </summary>
    public static bool SameCharacters(Budget a, Budget b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Scope == b.Scope && a.Scope switch
        {
            BudgetScope.Character => a.CharacterId == b.CharacterId,
            BudgetScope.Account => string.Equals(a.AccountTag, b.AccountTag, StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }

    /// <summary>Gets what comes off a new plot for the one bought at <paramref name="fromPrice"/>.</summary>
    public static long RelocationCredit(long fromPrice) => (long)Math.Round(Math.Max(0, fromPrice) * RelocationMath.RefundShare);
}
