using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;

namespace EstateKeeper.Core.Money;

/// <summary>Where a budget stands.</summary>
/// <param name="OnHand">Gil the characters in scope carry (plus retainers if included).</param>
/// <param name="InLottery">Deposits held in lottery entries that are not yet settled; they come back if the entry loses.</param>
/// <param name="Goal">The purchase goal.</param>
/// <param name="Planned">Other planned costs: lines plus the wishlist if included.</param>
/// <param name="StaleCharacters">Characters in scope whose gil has never been read.</param>
public sealed record BudgetStatus(long OnHand, long InLottery, long Goal, long Planned, int StaleCharacters)
{
    /// <summary>Gets all gil counting toward the plan.</summary>
    public long Available => OnHand + InLottery;

    /// <summary>Gets the total the plan needs.</summary>
    public long Needed => Goal + Planned;

    /// <summary>Gets what is still missing, or 0.</summary>
    public long Shortfall => Math.Max(0, Needed - Available);

    /// <summary>Gets progress toward the whole plan, 0 to 1.</summary>
    public float Progress => Needed <= 0 ? 1f : (float)Math.Clamp((double)Available / Needed, 0, 1);
}

/// <summary>Works out budgets from gil snapshots, lottery entries and the wishlist.</summary>
public static class BudgetMath
{
    /// <summary>Gets the characters a budget counts.</summary>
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

    /// <summary>Computes a budget's status.</summary>
    public static BudgetStatus Status(
        Budget budget,
        IEnumerable<TrackedCharacter> characters,
        IEnumerable<GilSnapshot> gil,
        IEnumerable<LotteryEntry> entries,
        IEnumerable<WishlistItem> wishlist)
    {
        ArgumentNullException.ThrowIfNull(gil);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(wishlist);

        var inScope = CharactersIn(budget, characters).Select(c => c.ContentId).ToHashSet();
        var snapshots = gil.Where(g => inScope.Contains(g.CharacterId)).ToList();
        var onHand = snapshots.Sum(g => g.Gil + (budget.IncludeRetainers ? g.RetainerGil ?? 0 : 0));
        var stale = inScope.Count(id => snapshots.All(g => g.CharacterId != id));
        var inLottery = entries
            .Where(e => inScope.Contains(e.CharacterId) && e.Outcome is EntryOutcome.Entered or EntryOutcome.Won or EntryOutcome.Lost)
            .Sum(e => e.Deposit);
        var planned = budget.Lines.Sum(l => Math.Max(0, l.Amount)) + (budget.IncludeWishlist ? wishlist.Sum(w => w.RemainingCost) : 0);
        return new BudgetStatus(onHand, inLottery, Math.Max(0, budget.GoalGil), planned, stale);
    }
}
