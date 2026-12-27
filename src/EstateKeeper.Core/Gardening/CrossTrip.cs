using System.Text.Json.Serialization;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a shopping trip bought of one item for a plan. Saved.</summary>
public sealed class CrossBuy
{
    /// <summary>Gets or sets the seed, soil or crop.</summary>
    public uint Item { get; set; }

    /// <summary>Gets or sets how many of it.</summary>
    public int Count { get; set; }

    /// <summary>Gets or sets what they cost, tax included.</summary>
    public long Gil { get; set; }
}

/// <summary>
/// One shopping trip of a plan, as Shopping's own record of it says. A trip has one entry however often it's read, so an
/// interrupted one is never counted twice, and a purchase that's confirmed late is still counted. Saved.
/// </summary>
public sealed class CrossTrip
{
    /// <summary>Gets or sets the trip (<see cref="RunLedger.RunId"/>).</summary>
    public Guid Run { get; set; }

    /// <summary>Gets or sets when it first bought something.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets what it bought for the plan.</summary>
    public List<CrossBuy> Bought { get; set; } = [];

    /// <summary>Gets what it spent for the plan.</summary>
    [JsonIgnore]
    public long Gil => Bought.Sum(b => b.Gil);

    /// <summary>Writes down what a trip has bought for a plan by now.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="list">Its shopping list.</param>
    /// <param name="ledger">Shopping's record of the trip.</param>
    /// <param name="now">The time in the gardens.</param>
    /// <returns>Whether there was something new.</returns>
    public static bool Note(CrossUse use, Guid list, RunLedger ledger, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(ledger);
        List<CrossBuy> bought =
        [
            .. from part in ledger.Parts()
               where part.ProjectId == list && part.Pieces > 0
               group part by part.ItemId into item
               orderby item.Key
               select new CrossBuy { Item = item.Key, Count = item.Sum(p => p.Pieces), Gil = item.Sum(p => p.Gil) },
        ];
        var trip = use.Trips.Find(t => t.Run == ledger.RunId);
        if (trip is null ? bought.Count == 0 : trip.Bought.Select(b => (b.Item, b.Count, b.Gil)).SequenceEqual(bought.Select(b => (b.Item, b.Count, b.Gil))))
        {
            return false;
        }

        if (trip is null)
        {
            use.Trips.Add(trip = new() { Run = ledger.RunId, At = now });
        }

        trip.Bought = bought;
        return true;
    }

    /// <summary>Gets how many of each item the trips of a plan bought, and for how much: all of them, or this month's when it keeps growing.</summary>
    /// <param name="use">The plan.</param>
    public static Dictionary<uint, (int Count, long Gil)> Of(CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use.Trips.Where(t => t.At >= use.CountsFrom).SelectMany(t => t.Bought).GroupBy(b => b.Item).ToDictionary(g => g.Key, g => (g.Sum(b => b.Count), g.Sum(b => b.Gil)));
    }
}
