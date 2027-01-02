using System.Numerics;

namespace EstateKeeper.Core.Notifications;

/// <summary>
/// Where the alerts stack: in a corner of the screen, or where the player dragged them (Renomaly, 2027-01-02). Their place
/// is the corner of the first card that's nearest to the screen's own, so that cards of any size grow away from the edge.
/// </summary>
/// <param name="Right">Whether the cards' right sides line up, and not their left ones.</param>
/// <param name="Bottom">Whether the others go up from the first one, and not down.</param>
/// <param name="Spot">Where that is as a part of the screen, each from 0 to 1, or null for the screen's corner.</param>
public readonly record struct AlertPlace(bool Right, bool Bottom, Vector2? Spot)
{
    /// <summary>Gets the place of a card that was let go of.</summary>
    /// <param name="from">The card's upper left corner.</param>
    /// <param name="to">The card's lower right corner.</param>
    /// <param name="screen">The screen's upper left corner.</param>
    /// <param name="size">The screen's size.</param>
    /// <returns>The place. The card itself is where it was, and the others are on the side that has more room.</returns>
    public static AlertPlace Of(Vector2 from, Vector2 to, Vector2 screen, Vector2 size)
    {
        var middle = ((from + to) / 2) - screen;
        var (right, bottom) = (middle.X >= size.X / 2, middle.Y >= size.Y / 2);
        var corner = new Vector2(right ? to.X : from.X, bottom ? to.Y : from.Y) - screen;
        return new(right, bottom, Vector2.Clamp(corner / Vector2.Max(size, Vector2.One), Vector2.Zero, Vector2.One));
    }

    /// <summary>Gets where the first card's corner goes, in pixels.</summary>
    /// <param name="screen">The screen's upper left corner.</param>
    /// <param name="size">The screen's size.</param>
    /// <param name="margin">How much is left free between a card in the screen's corner and its edges.</param>
    public Vector2 Corner(Vector2 screen, Vector2 size, float margin) => Spot is { } spot && float.IsFinite(spot.X) && float.IsFinite(spot.Y)
        ? screen + (size * spot)
        : screen + new Vector2(Right ? size.X - margin : margin, Bottom ? size.Y - margin : margin);

    /// <summary>Gets the nearest corner that has all of a card on the screen, which may be smaller than when the place was chosen.</summary>
    /// <param name="corner">The card's corner.</param>
    /// <param name="card">The card's size.</param>
    /// <param name="screen">The screen's upper left corner.</param>
    /// <param name="size">The screen's size.</param>
    public Vector2 Inside(Vector2 corner, Vector2 card, Vector2 screen, Vector2 size)
    {
        // A card larger than the screen starts at its upper left.
        var back = new Vector2(Right ? card.X : 0, Bottom ? card.Y : 0);
        var from = Vector2.Max(screen, Vector2.Min(corner - back, screen + size - card));
        return from + back;
    }
}
