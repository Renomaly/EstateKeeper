namespace EstateKeeper.Core.Decorating;

/// <summary>Pieces of one item to take from one retainer.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">Its name.</param>
/// <param name="Quantity">The pieces to take.</param>
/// <param name="RetainerId">The retainer.</param>
/// <param name="Retainer">The retainer's name as last seen, for the player's own screens only.</param>
/// <param name="SeenAt">When that retainer's inventory was last read.</param>
public sealed record CollectNeed(uint ItemId, string Name, int Quantity, ulong RetainerId, string Retainer, DateTimeOffset SeenAt);

/// <summary>
/// Works out what a list can collect from the player's retainers (plan Phase 7; Renomaly chose "Retrieve from
/// retainers" and approved estatekeeper/retainer-collect-concept.png, 2026-12-15). EstateKeeper only knows what each
/// retainer held when its inventory was last open, so every line carries when that was. The storeroom isn't included:
/// it can only be reached inside the house.
/// </summary>
public static class RetainerCollection
{
    /// <summary>The start of a retainer stock's key; the retainer's id follows.</summary>
    public const string KeyPrefix = "retainer:";

    /// <summary>Plans the pieces to take, per retainer, never more than a retainer was seen holding.</summary>
    /// <param name="wanted">Per list line: the item, its name, the pieces the list counts as "needs retrieval", and where the item is.</param>
    /// <param name="skipped">Items the player unticked.</param>
    /// <returns>What to take, in the order of the lines, the retainer holding the most first.</returns>
    public static IReadOnlyList<CollectNeed> Plan(
        IEnumerable<(uint ItemId, string Name, int ToRetrieve, IReadOnlyList<(StockLocation Location, OwnershipState State)> Places)> wanted,
        IReadOnlySet<uint>? skipped = null)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var used = new Dictionary<(string Key, uint Item), int>();
        var plan = new List<CollectNeed>();
        foreach (var (itemId, name, toRetrieve, places) in wanted)
        {
            var left = toRetrieve;
            if (left <= 0 || itemId == 0 || skipped?.Contains(itemId) == true)
            {
                continue;
            }

            var held = places
                .Where(p => p.State == OwnershipState.NeedsRetrieval && p.Location.Stock.Place == StockPlace.Retainer && IdOf(p.Location.Stock) != 0)
                .OrderByDescending(p => p.Location.Count)
                .ThenBy(p => p.Location.Stock.Key, StringComparer.Ordinal);
            foreach (var (location, _) in held)
            {
                if (left <= 0)
                {
                    break;
                }

                var key = (location.Stock.Key, itemId);
                var free = location.Count - used.GetValueOrDefault(key);
                var take = Math.Min(left, free);
                if (take <= 0)
                {
                    continue;
                }

                used[key] = used.GetValueOrDefault(key) + take;
                left -= take;
                var at = plan.FindIndex(p => p.ItemId == itemId && p.RetainerId == IdOf(location.Stock));
                if (at >= 0)
                {
                    plan[at] = plan[at] with { Quantity = plan[at].Quantity + take };
                }
                else
                {
                    plan.Add(new CollectNeed(itemId, name, take, IdOf(location.Stock), location.Stock.Label, location.Stock.SeenAt));
                }
            }
        }

        return plan;
    }

    /// <summary>Gets a retainer stock's retainer id, or 0 when the stock isn't a retainer's.</summary>
    /// <param name="stock">The stock.</param>
    /// <returns>The id.</returns>
    public static ulong IdOf(FurnishingStock stock)
    {
        ArgumentNullException.ThrowIfNull(stock);
        return stock.Key.StartsWith(KeyPrefix, StringComparison.Ordinal) && ulong.TryParse(stock.Key.AsSpan(KeyPrefix.Length), out var id) ? id : 0;
    }

    /// <summary>Says how long ago a retainer was seen: "seen today", "seen yesterday", "seen 3 days ago".</summary>
    /// <param name="seenAt">When its inventory was last read.</param>
    /// <param name="now">Now.</param>
    /// <returns>The words.</returns>
    public static string Seen(DateTimeOffset seenAt, DateTimeOffset now)
    {
        var days = (int)Math.Floor((now - seenAt).TotalDays);
        return days <= 0 ? "seen today" : days == 1 ? "seen yesterday" : $"seen {days} days ago";
    }
}
