using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Core.Gardening;

/// <summary>What the pages say about gathering for a growing plan (specification approved by Renomaly, 2026-12-26).</summary>
public static class GatherPage
{
    /// <summary>What players know the other plugin as.</summary>
    public const string Name = "Gather & Chill";

    /// <summary>The question before the player lets it gather for the first time.</summary>
    public const string Title = "Let Gather & Chill gather for you?";

    /// <summary>What it will do.</summary>
    public const string Does = "It gathers what the next stage of your plan needs, when you press Gather now or start a round. You need a Botanist and a Miner at about level 50.";

    /// <summary>How to go back.</summary>
    public const string WayBack = "You can stop it at any time, and choose again under Plan limits.";

    /// <summary>Gets how far an order is.</summary>
    /// <param name="order">The order.</param>
    public static string Stands(GatherOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return order.Stopping ? "Stopping" : $"{order.Got:N0} of {order.Wanted:N0} gathered";
    }

    /// <summary>Gets why an order ended early, the longest words first, or nothing when it brought everything.</summary>
    /// <param name="order">The order, or null when nothing is known about it any more.</param>
    public static IReadOnlyList<string> Ended(GatherOrder? order)
    {
        var got = order is null ? string.Empty : $"{order.Got:N0} of {order.Wanted:N0}";
        return order?.End switch
        {
            null => ["The last gathering ended early", "It ended early"],
            GatherEnd.Done => [],
            GatherEnd.Stopped => [$"You stopped it at {got}", $"Stopped at {got}"],
            GatherEnd.Gone => [$"{Name} was closed at {got}", $"Closed at {got}"],
            GatherEnd.Stuck => [$"Nothing more came in after {got}", $"It got {got}"],
            _ => [$"{Name} stopped at {got}", $"Stopped at {got}"],
        };
    }

    /// <summary>Gets what a round says while it waits for what's gathered.</summary>
    /// <param name="plans">How many plans it's for.</param>
    public static string For(int plans) => plans > 1 ? $"Gathering for {HeaderWords.Spelled(plans)} plans" : "Gathering for your plan";
}
