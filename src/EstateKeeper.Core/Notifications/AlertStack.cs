namespace EstateKeeper.Core.Notifications;

/// <summary>How many alerts show at once. The others wait their turn, so that every card is on the screen as a whole.</summary>
public static class AlertStack
{
    /// <summary>The most that show at once, however small they are.</summary>
    public const int Most = 3;

    /// <summary>Gets how many of the alerts to draw, from the oldest.</summary>
    /// <param name="heights">How tall each alert is, the oldest first, or null for one that hasn't been measured yet.</param>
    /// <param name="room">How much of the screen they may take.</param>
    /// <param name="gap">How much is left free between two of them.</param>
    /// <remarks>
    /// The oldest always shows, or nothing ever would on a small screen. One that hasn't been measured counts too, because
    /// drawing it is what measures it, but nothing behind it does.
    /// </remarks>
    public static int Showing(IEnumerable<float?> heights, float room, float gap)
    {
        ArgumentNullException.ThrowIfNull(heights);
        var (count, used) = (0, 0f);
        foreach (var height in heights.Take(Most))
        {
            if (height is not { } tall)
            {
                return count + 1;
            }

            used += (count > 0 ? gap : 0) + tall;
            if (count > 0 && used > room)
            {
                break;
            }

            count++;
        }

        return count;
    }
}
