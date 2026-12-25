using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Shopping;

/// <summary>
/// What a new amount in the To buy list does (Renomaly, 2026-12-24: "The amount should be easily editable by clicking on it").
/// On the player's own list it's how many to buy. A project goes on needing what it needs: fewer is only for the next trip,
/// and more is more for the project.
/// </summary>
public static class BuyAmounts
{
    /// <summary>Takes a new amount for a line.</summary>
    /// <param name="line">The line.</param>
    /// <param name="amount">How many to buy, at least one.</param>
    /// <param name="all">How many a trip could buy so far.</param>
    /// <param name="most">The most a line can ask for.</param>
    /// <param name="ownList">Whether it's on a list of the player's own.</param>
    /// <param name="have">What the player has of it.</param>
    /// <returns>Whether the list or the project needs another number now.</returns>
    public static bool Set(WishlistItem line, int amount, int all, int most, bool ownList, ItemAvailability have)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (!ownList)
        {
            TripAmount.Set(line, amount, all, have);
            if (amount <= all)
            {
                return false;
            }
        }

        var before = line.Quantity;
        line.Quantity = Math.Clamp(line.Quantity + amount - all, 1, Math.Max(1, most));
        return line.Quantity != before;
    }

    /// <summary>
    /// Makes sure a trip buys at least one of an item that the player picked to buy. A list counts what they have of it, so
    /// for something they have already it has to ask for one more than that.
    /// </summary>
    /// <param name="line">The line on the player's own list.</param>
    /// <param name="most">The most a line can ask for.</param>
    /// <param name="missing">Counts how many pieces of the line are still missing, with the number it asks for now.</param>
    public static void AtLeastOne(WishlistItem line, int most, Func<int> missing)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(missing);
        if (line.Quantity >= most || missing() > 0)
        {
            return;
        }

        // Asking for the most tells how many are there.
        line.Quantity = most;
        line.Quantity = Math.Min(most, most - missing() + 1);
    }
}
