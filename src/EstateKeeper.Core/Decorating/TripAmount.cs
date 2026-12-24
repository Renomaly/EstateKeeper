using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>
/// How many pieces of a line the next shopping trip buys, when the player wants fewer than are missing (Renomaly, 2026-12-24:
/// "The amount should be easily editable by clicking on it"). The project still needs them all.
/// </summary>
public sealed class TripAmount
{
    /// <summary>Gets or sets how many to buy.</summary>
    public int Buy { get; set; }

    /// <summary>Gets or sets how many of the wanted pieces weren't missing when the player said so. What has come since counts.</summary>
    public int Had { get; set; }

    /// <summary>Says how many pieces of a line the next trip buys. All of them, or more, takes the choice back.</summary>
    /// <param name="line">The line.</param>
    /// <param name="buy">How many.</param>
    /// <param name="all">How many a trip could buy.</param>
    /// <param name="have">What the player has of it.</param>
    public static void Set(WishlistItem line, int buy, int all, ItemAvailability have)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(have);
        line.ThisTrip = buy > 0 && buy < all ? new TripAmount { Buy = buy, Had = have.Required - have.Missing } : null;
    }

    /// <summary>Gets how many pieces of a line the next trip still has to buy by the player's choice.</summary>
    /// <param name="line">The line.</param>
    /// <param name="have">What the player has of it.</param>
    /// <returns>The pieces, or null when it buys whatever is missing.</returns>
    public static int? Of(WishlistItem line, ItemAvailability have)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(have);
        return line.ThisTrip?.Left(have) is > 0 and var left ? left : null;
    }

    /// <summary>
    /// Drops the choice of every line whose trip is over, because its pieces are there. Without this it would come back when
    /// the player uses one of them somewhere else.
    /// </summary>
    /// <param name="lines">The lines.</param>
    /// <param name="have">Gets what the player has of a line.</param>
    /// <returns>Whether any was dropped.</returns>
    public static bool Settle(IEnumerable<WishlistItem> lines, Func<WishlistItem, ItemAvailability> have)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(have);
        var over = lines.Where(l => l.ThisTrip is not null && Of(l, have(l)) is null).ToList();
        over.ForEach(l => l.ThisTrip = null);
        return over.Count > 0;
    }

    private int Left(ItemAvailability have) => Buy - Math.Max(0, have.Required - have.Missing - Had);
}
