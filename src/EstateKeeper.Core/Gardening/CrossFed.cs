using System.Collections.Concurrent;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// The ways to a crop with every choice about Fish Meal: "they can see the completion time estimation change as they input more
/// or less fertiliser" (Renomaly, 2026-12-27). A way stays the same but for its Fish Meal, so nothing else moves its dates and
/// costs. Each choice is only worked out once, and that can be done beside the game.
/// </summary>
/// <param name="asking">What the ways follow from.</param>
/// <param name="found">The ways, as they were found without any.</param>
public sealed class CrossFed(CrossAsking asking, CrossChoice found)
{
    // When the player leaves it to EstateKeeper, Fish Meal may cost this part of what growing saves against buying.
    private const double Share = 0.1;

    private readonly ConcurrentDictionary<string, CrossWay?> known = [];

    // What buying them costs, or 0 when nobody sells them.
    private readonly double buy = CrossWays.Buying(asking) is { Works: true } offer ? offer.Spend : 0;

    /// <summary>Gets the ways as they were found without any.</summary>
    public CrossChoice Found => found;

    /// <summary>Works out what a way comes to with a choice, or null when it doesn't get there. Buying stays what it is.</summary>
    /// <param name="way">The way.</param>
    /// <param name="feeds">How it's fertilised.</param>
    public CrossWay? Of(CrossWay way, CrossFeeding feeds)
    {
        ArgumentNullException.ThrowIfNull(way);
        return way.Kind == CrossWayKind.Buy ? way
            : feeds == CrossFeeding.Worth ? Better(Of(way, CrossFeeding.None), Of(way, CrossFeeding.Daily))
            : Same(way, feeds) is var same && known.GetOrAdd(same.Key, _ => new CrossSearch(asking with { Feeds = feeds }).Whole(same, way.Kind, tries: CrossOutlook.Finely)) is { } fed ? fed with { Kind = way.Kind }
            : null;
    }

    /// <summary>Gets the same when it has been worked out, or null until then.</summary>
    /// <param name="way">The way.</param>
    /// <param name="feeds">How it's fertilised.</param>
    public CrossWay? Known(CrossWay way, CrossFeeding feeds)
    {
        ArgumentNullException.ThrowIfNull(way);
        return way.Kind == CrossWayKind.Buy ? way
            : feeds == CrossFeeding.Worth ? Known(way, CrossFeeding.None) is { } none && Known(way, CrossFeeding.Daily) is { } daily ? Better(none, daily) : null
            : known.GetValueOrDefault(Same(way, feeds).Key) is { } fed ? fed with { Kind = way.Kind } : null;
    }

    /// <summary>Gets whether that has been worked out, also when the way doesn't get there with it.</summary>
    /// <param name="way">The way.</param>
    /// <param name="feeds">How it's fertilised.</param>
    public bool Knows(CrossWay way, CrossFeeding feeds)
    {
        ArgumentNullException.ThrowIfNull(way);
        return way.Kind == CrossWayKind.Buy || (feeds == CrossFeeding.Worth ? Knows(way, CrossFeeding.None) && Knows(way, CrossFeeding.Daily) : known.ContainsKey(Same(way, feeds).Key));
    }

    /// <summary>Gets all ways with a choice and the one to go for then, or null until all of them have been worked out.</summary>
    /// <param name="feeds">How they're fertilised.</param>
    public CrossChoice? With(CrossFeeding feeds)
    {
        List<CrossWay> all = [.. found.All.Select(w => Known(w, feeds)).OfType<CrossWay>()];
        return found.All.All(w => Knows(w, feeds)) ? found with { All = all, Best = BestOf(all), Feeds = feeds } : null;
    }

    /// <summary>Works out what <see cref="With"/> gets.</summary>
    /// <param name="feeds">How they're fertilised.</param>
    public CrossChoice Work(CrossFeeding feeds)
    {
        List<CrossWay> all = [.. found.All.Select(w => Of(w, feeds)).OfType<CrossWay>()];
        return found with { All = all, Best = BestOf(all), Feeds = feeds };
    }

    private static CrossStrategy Same(CrossWay way, CrossFeeding feeds)
    {
        var same = way.Strategy.Copy();
        same.Feeds = feeds;
        return same;
    }

    // "EstateKeeper should Fertilise as well" (Renomaly, 2026-12-26), so it does unless it eats up what the player grows them for.
    // Of crops that nobody sells, a day less has to be worth it.
    private CrossWay? Better(CrossWay? none, CrossWay? daily) =>
        none?.Dates is not { } plain || daily?.Dates is not { } fed ? none
        : (buy > 0 ? fed.Spend - plain.Spend <= Math.Max(0, buy - plain.Spend) * Share : fed.Spend - plain.Spend <= (plain.Days - fed.Days) * Math.Max(found.Day, CrossWays.VisitWorth)) ? daily : none;

    // The one that was the best still is, unless its Fish Meal costs more than the player has, or than the crops are worth.
    private CrossWay? BestOf(List<CrossWay> ways)
    {
        if (found.Best?.Kind == CrossWayKind.Buy)
        {
            return found.Best;
        }

        var buys = ways.Find(w => w is { Kind: CrossWayKind.Buy, Works: true } && w.Spend <= asking.Gil);
        return ways.Find(w => w.Kind == (found.Best?.Kind ?? CrossWayKind.Balanced)) is { } grown && Payable(grown) && (buys is null || Score(grown) < buys.Spend) ? grown
            : buys ?? ways.Where(Payable).MinBy(w => w.Spend);
    }

    private double Score(CrossWay way) => CrossWays.Score(way.Dates!.Spend, way.Dates.Days, way.Dates.Visits, found.Day);

    private bool Payable(CrossWay way) => way.Dates is { } dates && (dates.Flow is { } flow ? Math.Round(flow.Monthly) : way.Spend) <= asking.Gil;
}
