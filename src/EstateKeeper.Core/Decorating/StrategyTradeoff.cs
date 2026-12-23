namespace EstateKeeper.Core.Decorating;

/// <summary>
/// One plain sentence on what a travel-lighter strategy trades against another, worked out from the two plans
/// (Renomaly approved estatekeeper/decorate-split-concept.png, 2026-12-16): worlds, data centre transfers and gil.
/// Plans that don't buy the same pieces are never compared on price.
/// </summary>
public static class StrategyTradeoff
{
    /// <summary>Describes <paramref name="lighter"/> against <paramref name="other"/>.</summary>
    /// <param name="lighter">The strategy that aims to travel less.</param>
    /// <param name="other">The strategy it's compared with.</param>
    /// <returns>The sentence.</returns>
    public static string Describe(StrategyResult lighter, StrategyResult other)
    {
        ArgumentNullException.ThrowIfNull(lighter);
        ArgumentNullException.ThrowIfNull(other);
        var a = StrategyResult.Label(lighter.Plan.Strategy);
        var b = StrategyResult.Label(other.Plan.Strategy);
        if (lighter.LeftOut != other.LeftOut)
        {
            var (more, fewer, extra) = lighter.LeftOut > other.LeftOut ? (a, b, lighter.LeftOut - other.LeftOut) : (b, a, other.LeftOut - lighter.LeftOut);
            return $"{more} leaves {Pieces(extra)} unplanned that {fewer} buys, so their prices aren't compared.";
        }

        var worlds = other.Plan.Worlds - lighter.Plan.Worlds;
        var transfers = other.Plan.Transfers - lighter.Plan.Transfers;
        var gil = lighter.Plan.Cost - other.Plan.Cost;
        var cost = gil > 0 ? $"for {gil:N0} gil more" : gil < 0 ? $"and costs {-gil:N0} gil less" : "for the same gil";
        if (worlds == 0 && transfers == 0)
        {
            // The same number of stops, but one of them is the world the player is already on: that is a trip less.
            var trips = other.Plan.Trips - lighter.Plan.Trips;
            if (trips != 0)
            {
                return $"{a} travels to {Math.Abs(trips)} {(trips > 0 ? "fewer" : "more")} world{(Math.Abs(trips) == 1 ? string.Empty : "s")} than {b} {cost}, because {(trips > 0 ? a : b)} also buys on the world you're on.";
            }

            return gil == 0
                ? $"{a} and {b} plan the same route."
                : $"{a} visits as many worlds as {b} and costs {Math.Abs(gil):N0} gil {(gil > 0 ? "more" : "less")}.";
        }

        var travel = new List<string>();
        if (worlds != 0)
        {
            travel.Add($"{Math.Abs(worlds)} {(worlds > 0 ? "fewer" : "more")} world{(Math.Abs(worlds) == 1 ? string.Empty : "s")}");
        }

        if (transfers != 0)
        {
            travel.Add($"{Math.Abs(transfers)} {(transfers > 0 ? "fewer" : "more")} data centre transfer{(Math.Abs(transfers) == 1 ? string.Empty : "s")}");
        }

        var verb = worlds != 0 ? "visits " + string.Join(" and makes ", travel) : "makes " + travel[0];
        return $"{a} {verb} than {b} {cost}.";
    }

    private static string Pieces(int n) => $"{n} more piece{(n == 1 ? string.Empty : "s")}";
}
