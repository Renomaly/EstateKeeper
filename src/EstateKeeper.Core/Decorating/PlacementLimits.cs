using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Decorating;

/// <summary>How many furnishings a home can have placed, indoors and in the yard (0 = no yard).</summary>
/// <param name="Indoor">Indoor furnishings.</param>
/// <param name="Outdoor">Yard furnishings.</param>
public sealed record PlacementLimit(int Indoor, int Outdoor);

/// <summary>
/// Warns when a Decorate project places more than its home can hold (Renomaly approved
/// estatekeeper/remakeplace-followups/remakeplace-followups-concept.png, 2026-12-21). Dyes, paintings and fixtures
/// don't take a furnishing slot, so the caller leaves them out of the counts. Limits are the ones patch 7.5 raised
/// (consolegameswiki Mansion page, History: apartments and private chambers 100 to 150; houses 200/300/400 to
/// 300/450/600 indoors and 20/30/40 to 40/60/80 in the yard).
/// </summary>
public static class PlacementLimits
{
    /// <summary>Gets a home's limits: houses by size (300/450/600 indoors, 40/60/80 in the yard), apartments and private chambers 150.</summary>
    /// <param name="kind">The kind of home.</param>
    /// <param name="size">A house's size, when known.</param>
    /// <returns>The limits, or null for a house of unknown size.</returns>
    public static PlacementLimit? For(EstateKind kind, PlotSize? size) => kind switch
    {
        EstateKind.Apartment or EstateKind.PrivateChamber => new PlacementLimit(150, 0),
        _ => size switch
        {
            PlotSize.Small => new PlacementLimit(300, 40),
            PlotSize.Medium => new PlacementLimit(450, 60),
            PlotSize.Large => new PlacementLimit(600, 80),
            _ => null,
        },
    };

    /// <summary>Gets the home's name for the warning, such as "an apartment" or "a Medium house's yard".</summary>
    /// <param name="kind">The kind of home.</param>
    /// <param name="size">A house's size.</param>
    /// <param name="yard">Whether the yard is meant.</param>
    /// <returns>The phrase.</returns>
    public static string HomePhrase(EstateKind kind, PlotSize? size, bool yard) => kind switch
    {
        EstateKind.Apartment => "an apartment",
        EstateKind.PrivateChamber => "a private chamber",
        _ => $"a {size} house{(yard ? "'s yard" : string.Empty)}",
    };

    /// <summary>
    /// Gets the warnings for a design, at most one indoors and one for the yard, such as "This design places 412
    /// indoor furnishings, but an apartment holds 150." Empty when everything fits.
    /// </summary>
    /// <param name="kind">The kind of home.</param>
    /// <param name="size">A house's size, when known.</param>
    /// <param name="indoor">Indoor pieces that take a slot.</param>
    /// <param name="outdoor">Yard pieces that take a slot.</param>
    /// <returns>The warnings.</returns>
    public static IReadOnlyList<string> Warnings(EstateKind kind, PlotSize? size, int indoor, int outdoor)
    {
        if (For(kind, size) is not { } limit)
        {
            return [];
        }

        var warnings = new List<string>();
        if (indoor > limit.Indoor)
        {
            warnings.Add($"This design places {indoor:N0} indoor furnishings, but {HomePhrase(kind, size, false)} holds {limit.Indoor:N0}.");
        }

        if (outdoor > limit.Outdoor)
        {
            warnings.Add(limit.Outdoor == 0
                ? $"This design places {outdoor:N0} yard furnishings, but {HomePhrase(kind, size, false)} has no yard."
                : $"This design places {outdoor:N0} yard furnishings, but {HomePhrase(kind, size, true)} holds {limit.Outdoor:N0}.");
        }

        return warnings;
    }
}
