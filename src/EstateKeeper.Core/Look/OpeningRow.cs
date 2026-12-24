namespace EstateKeeper.Core.Look;

/// <summary>
/// How a list scrolls when one of its rows opens a card under itself. The row stays under the pointer, also when the card of a
/// row above it closes at the same time. It only moves up when its own card wouldn't fit otherwise.
/// </summary>
public static class OpeningRow
{
    /// <summary>How far the list is scrolled once the row is open.</summary>
    /// <param name="scroll">How far it's scrolled now.</param>
    /// <param name="row">Where the row starts, from the top of what is seen of the list.</param>
    /// <param name="end">Where its card ends, from there as well.</param>
    /// <param name="seen">How much of the list is seen.</param>
    /// <param name="closing">How tall the card above it is that closes.</param>
    public static float ScrollFor(float scroll, float row, float end, float seen, float closing)
    {
        var stands = Math.Max(0, row - Math.Max(0, end - seen));
        return Math.Max(0, scroll + row - closing - stands);
    }
}
