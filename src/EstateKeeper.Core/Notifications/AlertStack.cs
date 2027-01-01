namespace EstateKeeper.Core.Notifications;

/// <summary>How many alerts show at once. The others wait their turn, so that every card is on the screen as a whole.</summary>
public static class AlertStack
{
    /// <summary>The most that show at once, however small they are.</summary>
    public const int Most = 3;

    /// <summary>Gets where the edge of a card goes that starts the stack or goes on from it, so that it stays clear of Caretaker.</summary>
    /// <param name="edge">The card's edge on the stack's side: its lower one in a stack from the bottom, its upper one in one from the top.</param>
    /// <param name="tall">How tall the card is.</param>
    /// <param name="screen">The part of the screen that cards may take.</param>
    /// <param name="taken">What Caretaker covers of the card's column, or null.</param>
    /// <param name="gap">How much is left free between them.</param>
    /// <returns>The edge, on the far side of Caretaker when it would touch the card. Without room for the card there, it stays where it was.</returns>
    public static float Place(float edge, float tall, AlertScreen screen, (float From, float To)? taken, float gap)
    {
        if (taken is not var (start, end) || !Touches(edge, tall, screen, taken, gap))
        {
            return edge;
        }

        var beyond = screen.Bottom ? start - gap : end + gap;
        return screen.Bottom ? beyond - tall >= screen.From ? beyond : edge : beyond + tall <= screen.To ? beyond : edge;
    }

    /// <summary>Gets how many of the alerts to draw, from the oldest.</summary>
    /// <param name="cards">How tall each alert is, the oldest first, or null for one that hasn't been measured yet, and what Caretaker covers of its column.</param>
    /// <param name="screen">The part of the screen that they may take.</param>
    /// <param name="gap">How much is left free between two of them.</param>
    /// <remarks>
    /// The oldest always shows, or nothing ever would on a small screen. The others wait when they'd be behind Caretaker. One that hasn't been measured counts too, because
    /// drawing it is what measures it, but nothing behind it does.
    /// </remarks>
    public static int Showing(IEnumerable<(float? Tall, (float From, float To)? Taken)> cards, AlertScreen screen, float gap)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var (count, edge) = (0, screen.Bottom ? screen.To : screen.From);
        foreach (var (height, taken) in cards.Take(Most))
        {
            if (height is not { } tall)
            {
                return count + 1;
            }

            edge = Place(edge, tall, screen, taken, gap);
            if (count > 0 && (Touches(edge, tall, screen, taken, gap) || (screen.Bottom ? edge - tall < screen.From : edge + tall > screen.To)))
            {
                break;
            }

            edge += (screen.Bottom ? -1 : 1) * (tall + gap);
            count++;
        }

        return count;
    }

    private static bool Touches(float edge, float tall, AlertScreen screen, (float From, float To)? taken, float gap)
    {
        var (from, to) = screen.Bottom ? (edge - tall, edge) : (edge, edge + tall);
        return taken is var (start, end) && to > start - gap && from < end + gap;
    }
}

/// <summary>The part of the screen that alerts may take, from top to bottom.</summary>
/// <param name="From">Its upper edge.</param>
/// <param name="To">Its lower edge.</param>
/// <param name="Bottom">Whether the first one is at the bottom, and the others go up from there.</param>
public readonly record struct AlertScreen(float From, float To, bool Bottom);
