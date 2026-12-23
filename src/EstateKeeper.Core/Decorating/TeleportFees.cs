namespace EstateKeeper.Core.Decorating;

/// <summary>One place a run goes to.</summary>
/// <param name="Zone">The zone it ends in.</param>
/// <param name="Aetheryte">The aetheryte it teleports to on the way.</param>
/// <param name="FreeFrom">Whether it needs no teleport from a zone, such as another part of the same city.</param>
public sealed record RunLeg(uint Zone, uint Aetheryte, Func<uint, bool> FreeFrom);

/// <summary>
/// What a run's teleports cost, for its review: they come on top of the spending limit, and a run of 9 gil of purchases
/// cost 79 with them (DalamudQA, 2026-12-23). An estimate, as the game only tells the fees from where the player is now.
/// </summary>
/// <param name="Trips">How many teleports the run takes.</param>
/// <param name="Gil">What they cost, or null when a fee isn't known.</param>
public readonly record struct TeleportFees(int Trips, long? Gil)
{
    /// <summary>Adds up the teleports between a run's stops.</summary>
    /// <param name="here">The zone the player is in.</param>
    /// <param name="legs">Where the run goes, in order.</param>
    /// <param name="fee">The game's fee to an aetheryte, or null when it doesn't say.</param>
    /// <returns>The teleports and their cost.</returns>
    public static TeleportFees Of(uint here, IEnumerable<RunLeg> legs, Func<uint, long?> fee)
    {
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentNullException.ThrowIfNull(fee);
        var trips = 0;
        long? gil = 0;
        foreach (var leg in legs)
        {
            if (leg.Zone != here && !leg.FreeFrom(here))
            {
                trips++;
                gil += fee(leg.Aetheryte);
            }

            here = leg.Zone;
        }

        return new TeleportFees(trips, gil);
    }
}
