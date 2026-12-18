namespace EstateKeeper.Core.Decorating;

/// <summary>
/// Names a Shopping Planner selection: the open list and the other lists picked to shop with it, in their order. Plan
/// state (a retry, a continued run, the review) belongs to one selection, so opening another list, project or tab
/// doesn't replace it (Decorate and Shopping restructure, Renomaly 2026-12-18).
/// </summary>
public static class PlanSelection
{
    /// <summary>Gets the key of a selection.</summary>
    /// <param name="open">The open list; null for the unsorted wishlist.</param>
    /// <param name="others">The other lists in picked order; Guid.Empty for the unsorted wishlist.</param>
    /// <returns>The key; the same lists in the same order give the same key.</returns>
    public static string Key(Guid? open, IEnumerable<Guid> others)
    {
        var first = open ?? Guid.Empty;
        var rest = others.Where(o => o != first).Distinct().Select(o => o.ToString("N"));
        return string.Join('+', new[] { first.ToString("N") }.Concat(rest));
    }
}

/// <summary>
/// A few values kept per selection key, the least recently used dropped first, so switching between two selections
/// doesn't throw away the other's work.
/// </summary>
/// <typeparam name="T">The value kept per selection.</typeparam>
public sealed class SelectionSlots<T>
    where T : class
{
    private readonly int capacity;
    private readonly LinkedList<(string Key, T Value)> order = new();

    /// <summary>Initializes a new instance of the <see cref="SelectionSlots{T}"/> class.</summary>
    /// <param name="capacity">How many selections are kept.</param>
    public SelectionSlots(int capacity) => this.capacity = Math.Max(1, capacity);

    /// <summary>Gets how many selections are kept now.</summary>
    public int Count => order.Count;

    /// <summary>Gets a selection's value, making it with <paramref name="make"/> when it isn't kept.</summary>
    /// <param name="key">The selection.</param>
    /// <param name="make">Makes a new value.</param>
    /// <returns>The value.</returns>
    public T Get(string key, Func<T> make)
    {
        for (var node = order.First; node is not null; node = node.Next)
        {
            if (node.Value.Key == key)
            {
                order.Remove(node);
                order.AddFirst(node);
                return node.Value.Value;
            }
        }

        var value = make();
        order.AddFirst((key, value));
        while (order.Count > capacity)
        {
            order.RemoveLast();
        }

        return value;
    }

    /// <summary>Gets every value kept.</summary>
    public IEnumerable<T> All => order.Select(o => o.Value);
}
