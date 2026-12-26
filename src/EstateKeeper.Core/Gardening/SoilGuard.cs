namespace EstateKeeper.Core.Gardening;

/// <summary>
/// Keeps valuable soil from being used up unasked: free beds only get soil worth more than the player's limit once they let it
/// be used in that garden. A growing plan has limits of its own (<see cref="CrossLimits"/>), and for a cross the player chose the
/// soil themselves, with its price beside it.
/// </summary>
/// <param name="Limit">What one soil may be worth, in gil.</param>
/// <param name="Price">Gets what one of a soil item costs, or null when nobody knows.</param>
public sealed record SoilGuard(int Limit, Func<uint, long?> Price)
{
    /// <summary>Gets the soils the player is still to be asked about, how many beds would get each, and what one is worth.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="steps">What there is to do in it.</param>
    /// <param name="planned">The patches a plan has there.</param>
    public IReadOnlyList<(uint Soil, int Beds, long Worth)> Asks(Garden garden, IEnumerable<TendStep> steps, IReadOnlySet<int> planned)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(planned);
        return
        [
            .. steps
                .Where(s => s.Job == TendJob.Plant && !Chosen(s, planned) && garden.SoilsAllowed?.Contains(s.Soil) != true)
                .GroupBy(s => s.Soil)
                .Select(g => (g.Key, g.Count(), Price(g.Key) ?? 0))
                .Where(s => s.Item3 > Limit),
        ];
    }

    /// <summary>Gets what may be done without asking.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="steps">What there is to do in it.</param>
    /// <param name="planned">The patches a plan has there.</param>
    public IReadOnlyList<TendStep> Allowed(Garden garden, IReadOnlyList<TendStep> steps, IReadOnlySet<int> planned)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(planned);
        var asks = Asks(garden, steps, planned).Select(a => a.Soil).ToHashSet();
        return asks.Count == 0 ? steps : [.. steps.Where(s => s.Job != TendJob.Plant || !asks.Contains(s.Soil) || Chosen(s, planned))];
    }

    // It's a plan's, or for a cross of the player's.
    private static bool Chosen(TendStep step, IReadOnlySet<int> planned) =>
        !step.Pot && (planned.Contains(step.Planter.Number) || (step.Bed.ThenGives > 0 && step.Bed.ThenSoil == step.Soil));
}
