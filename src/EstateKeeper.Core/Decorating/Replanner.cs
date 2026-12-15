namespace EstateKeeper.Core.Decorating;

/// <summary>What a change of plan mid-run means for the player.</summary>
public enum ReplanKind
{
    /// <summary>No world can supply what's left within what the run may still spend.</summary>
    None,

    /// <summary>A world the run is on or still going to: carry on and log it.</summary>
    CarryOn,

    /// <summary>A world that isn't on the route, on a data centre the run visits anyway.</summary>
    NewWorld,

    /// <summary>A world on a data centre the run wasn't going to: a new transfer.</summary>
    NewTransfer,
}

/// <summary>Where the pieces an item still needs could come from after its planned listing fell through.</summary>
/// <param name="Kind">How big a change it is.</param>
/// <param name="World">The world to buy on; empty when there's none.</param>
/// <param name="UnitPrice">The price there before tax.</param>
/// <param name="Cost">What the outstanding pieces would cost there, tax included.</param>
/// <param name="Note">Why nothing fits, when a world was found but is over what's left.</param>
public sealed record ReplanChoice(ReplanKind Kind, string World, long UnitPrice, long Cost, string? Note);

/// <summary>
/// Replanning during a run (plan Phase 5): only the pieces still outstanding, only within the authorisation that's
/// left, and a change that adds a stop is told apart from one that doesn't so the run can ask first.
/// </summary>
public static class Replanner
{
    /// <summary>The most worlds one item is tried on in a run.</summary>
    public const int MaxWorldsPerItem = 4;

    /// <summary>Picks the next world for an item's outstanding pieces.</summary>
    /// <param name="options">Other worlds with a price before tax, cheapest first.</param>
    /// <param name="tried">Worlds this item was already tried on.</param>
    /// <param name="outstanding">Pieces still to buy.</param>
    /// <param name="room">What the run may still spend.</param>
    /// <param name="currentWorld">The world the player is on.</param>
    /// <param name="ahead">Worlds the route still visits.</param>
    /// <param name="dataCentreOf">A world's data centre.</param>
    /// <param name="reachable">Whether a world can be travelled to.</param>
    /// <param name="ceiling">The most one piece may cost on another world, before tax; null when only <paramref name="room"/> limits it.</param>
    /// <param name="worldMustSave">What a world that isn't on the route must save, tax included, over one that needs less travel (the strategy's threshold).</param>
    /// <param name="transferMustSave">The same for a world on a data centre the run wasn't going to.</param>
    /// <returns>The choice; <see cref="ReplanKind.None"/> when nothing fits.</returns>
    public static ReplanChoice Decide(
        IReadOnlyList<(string World, long Price)> options,
        IReadOnlyCollection<string> tried,
        int outstanding,
        long room,
        string currentWorld,
        IReadOnlyCollection<string> ahead,
        Func<string, string> dataCentreOf,
        Func<string, bool> reachable,
        long? ceiling = null,
        long worldMustSave = 0,
        long transferMustSave = 0)
    {
        var none = new ReplanChoice(ReplanKind.None, string.Empty, 0, 0, null);
        if (outstanding <= 0 || tried.Count >= MaxWorldsPerItem)
        {
            return none;
        }

        bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
        var open = options.Where(o => !tried.Any(t => Same(t, o.World)) && (Same(o.World, currentWorld) || reachable(o.World))).ToList();
        if (open.Count == 0)
        {
            return none;
        }

        // The fallback ceiling first (counted from the price first planned), then what the run may still spend.
        if (ceiling is { } most)
        {
            var within = open.Where(o => o.Price <= most).ToList();
            if (within.Count == 0)
            {
                var dear = open[0];
                return none with { Note = $"the next cheapest world, {dear.World} at {MarketRun.WithTax(dear.Price):N0} with tax, is above the {MarketRun.WithTax(most):N0} another world may charge for it" };
            }

            open = within;
        }

        long Cost((string World, long Price) o) => MarketRun.WithTax(o.Price) * outstanding;
        var fits = open.Where(o => Cost(o) <= room).ToList();
        if (fits.Count == 0)
        {
            var over = open[0];
            return none with { Note = $"the next cheapest world, {over.World} at {MarketRun.WithTax(over.Price):N0} with tax, would take the run over what it may still spend ({Math.Max(0, room):N0} gil)" };
        }

        var centres = ahead.Append(currentWorld).Where(w => w.Length > 0).Select(dataCentreOf).ToList();
        ReplanKind KindOf((string World, long Price) o) =>
            Same(o.World, currentWorld) || ahead.Any(w => Same(w, o.World)) ? ReplanKind.CarryOn
            : centres.Any(c => Same(c, dataCentreOf(o.World))) ? ReplanKind.NewWorld
            : ReplanKind.NewTransfer;

        // The cheapest world, unless one that needs less travel costs less than the strategy's threshold more:
        // a fallback follows the same travel rules as the plan did (Renomaly, 2026-12-15).
        var pick = fits[0];
        foreach (var calmer in new[] { ReplanKind.NewWorld, ReplanKind.CarryOn })
        {
            var kindNow = KindOf(pick);
            if (kindNow <= calmer)
            {
                continue;
            }

            var mustSave = kindNow == ReplanKind.NewTransfer ? transferMustSave : worldMustSave;
            var other = fits.Where(o => KindOf(o) == calmer).Cast<(string World, long Price)?>().FirstOrDefault();
            if (other is { } near && mustSave > 0 && Cost(near) - Cost(pick) < mustSave)
            {
                pick = near;
            }
        }

        return new ReplanChoice(KindOf(pick), pick.World, pick.Price, Cost(pick), null);
    }

    /// <summary>
    /// How dear another seller's listing on the board the run is at may be, before tax, when the planned listing is
    /// gone: within the fallback ceiling, and not so far above the next world's price that going there would save
    /// what the strategy asks of a new stop. A world already on the route costs no extra travel, so it only has to
    /// be cheaper.
    /// </summary>
    /// <param name="ceiling">The fallback ceiling from the price first planned; null for none.</param>
    /// <param name="next">Where the pieces would go otherwise.</param>
    /// <param name="outstanding">Pieces still to buy.</param>
    /// <param name="worldMustSave">What a new world must save, tax included.</param>
    /// <param name="transferMustSave">What a new data centre transfer must save, tax included.</param>
    /// <returns>The most one may cost on this board.</returns>
    public static long Reach(long? ceiling, ReplanChoice next, int outstanding, long worldMustSave, long transferMustSave)
    {
        ArgumentNullException.ThrowIfNull(next);
        var most = ceiling ?? long.MaxValue;
        if (next.Kind == ReplanKind.None)
        {
            return most;
        }

        var mustSave = next.Kind switch
        {
            ReplanKind.CarryOn => 0,
            ReplanKind.NewWorld => Math.Max(0, worldMustSave),
            _ => Math.Max(0, transferMustSave),
        };
        if (mustSave >= long.MaxValue / 4)
        {
            return most;
        }

        // Staying is allowed while the other world would save less than the threshold on all the pieces, with tax.
        var extra = mustSave <= 0 ? 0 : (long)((mustSave - 1) / 1.05 / Math.Max(1, outstanding));
        return Math.Min(most, next.UnitPrice + extra);
    }
}
