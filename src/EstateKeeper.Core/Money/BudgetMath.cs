using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;

namespace EstateKeeper.Core.Money;

/// <summary>Where a budget stands.</summary>
/// <param name="OnHand">Gil the characters in scope carry (plus retainers if included).</param>
/// <param name="InLottery">Deposits that can still come back: entries waiting on the draw, or not won with the refund due. A won plot's deposit pays for the plot, so it isn't counted.</param>
/// <param name="Goal">The purchase goal.</param>
/// <param name="Planned">Other planned costs: lines plus the wishlist if included.</param>
/// <param name="StaleCharacters">Characters in scope whose gil has never been read.</param>
public sealed record BudgetStatus(long OnHand, long InLottery, long Goal, long Planned, int StaleCharacters)
{
    /// <summary>Gets the gil that can be spent now. Deposits held in lotteries are not included: they can't be spent, and don't come back if the entry wins.</summary>
    public long Available => OnHand;

    /// <summary>Gets the gil there would be if every lottery deposit came back.</summary>
    public long IfRefunded => OnHand + InLottery;

    /// <summary>Gets the total the plan needs.</summary>
    public long Needed => Goal + Planned;

    /// <summary>Gets what is still missing, or 0.</summary>
    public long Shortfall => Math.Max(0, Needed - Available);

    /// <summary>Gets what would still be missing if every lottery deposit came back, or 0.</summary>
    public long ShortfallIfRefunded => Math.Max(0, Needed - IfRefunded);

    /// <summary>Gets a value indicating whether some of the gil is tied up in lottery deposits.</summary>
    public bool HasCommittedGil => InLottery > 0;

    /// <summary>Gets whether the plan is covered now, only once lottery deposits come back, or not at all.</summary>
    public Funding Funding => Shortfall == 0 ? Funding.FullyFunded : HasCommittedGil && ShortfallIfRefunded == 0 ? Funding.FundedIfRefunded : Funding.Insufficient;

    /// <summary>Gets progress toward the whole plan with spendable gil, 0 to 1.</summary>
    public float Progress => Needed <= 0 ? 1f : (float)Math.Clamp((double)Available / Needed, 0, 1);
}

/// <summary>Whether a budget is covered.</summary>
public enum Funding
{
    /// <summary>Spendable gil covers it.</summary>
    FullyFunded,

    /// <summary>Covered only once lottery deposits come back, which they won't for an entry that wins.</summary>
    FundedIfRefunded,

    /// <summary>Not covered, even with every deposit back.</summary>
    Insufficient,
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
    /// <param name="budget">The budget.</param>
    /// <param name="characters">Tracked characters.</param>
    /// <param name="gil">Gil snapshots.</param>
    /// <param name="entries">Lottery entries.</param>
    /// <param name="wishlist">The budget's wishlist items.</param>
    /// <param name="remainingCost">
    /// What an item still costs. The plugin passes the Decorate tab's own figure (owned pieces counted), so a goal
    /// budget and Decorate agree; the default uses <see cref="WishlistItem.RemainingCost"/>.
    /// </param>
    /// <returns>The status.</returns>
    public static BudgetStatus Status(
        Budget budget,
        IEnumerable<TrackedCharacter> characters,
        IEnumerable<GilSnapshot> gil,
        IEnumerable<LotteryEntry> entries,
        IEnumerable<WishlistItem> wishlist,
        Func<WishlistItem, long>? remainingCost = null)
    {
        ArgumentNullException.ThrowIfNull(gil);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(wishlist);
        remainingCost ??= w => w.RemainingCost;

        var inScope = CharactersIn(budget, characters).Select(c => c.ContentId).ToHashSet();
        var snapshots = gil.Where(g => inScope.Contains(g.CharacterId)).ToList();
        var onHand = snapshots.Sum(g => g.Gil + (budget.IncludeRetainers ? g.RetainerGil ?? 0 : 0));
        var stale = inScope.Count(id => snapshots.All(g => g.CharacterId != id));
        var inLottery = entries
            .Where(e => inScope.Contains(e.CharacterId) && e.Outcome is EntryOutcome.Entered or EntryOutcome.Lost)
            .Sum(e => e.Deposit);
        var planned = budget.Lines.Sum(l => Math.Max(0, l.Amount)) + (budget.IncludeWishlist ? wishlist.Sum(remainingCost) : 0);
        return new BudgetStatus(onHand, inLottery, Math.Max(0, budget.GoalGil), planned, stale);
    }
}
