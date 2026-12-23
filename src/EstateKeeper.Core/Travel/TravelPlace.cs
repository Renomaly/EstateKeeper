using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Travel;

/// <summary>Somewhere a Travel button goes: a plot, or only its ward for an apartment.</summary>
/// <param name="World">The world it's on.</param>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1 to 30.</param>
/// <param name="Plot">The plot, 1 to 60, or null to stop in the ward.</param>
public sealed record TravelPlace(string World, ResidentialDistrict District, int Ward, int? Plot)
{
    /// <summary>Gets the address in the form Lifestream understands.</summary>
    public string Address => Plot is { } plot
        ? TravelAddress.For(World, District, Ward, plot)
        : TravelAddress.Ward(World, District, Ward);

    /// <summary>Gets the place for a chat line, such as "The Goblet, Ward 9, Plot 12, Gilgamesh".</summary>
    public string Label => Plot is { } plot
        ? $"{HousingInfo.Name(District)}, Ward {Ward}, Plot {plot}, {World}"
        : $"{HousingInfo.Name(District)}, Ward {Ward}, {World}";
}
