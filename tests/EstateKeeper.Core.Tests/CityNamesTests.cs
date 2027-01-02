using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class CityNamesTests
{
    [Theory]
    [InlineData("Limsa Lominsa Lower Decks", "Limsa Lominsa")]
    [InlineData("Limsa Lominsa Upper Decks", "Limsa Lominsa")]
    [InlineData("Ul'dah - Steps of Nald", "Ul'dah")]
    [InlineData("New Gridania", null)]
    [InlineData("Solution Nine", null)]
    [InlineData("Limsa Lominsa", null)]
    [InlineData("", null)]
    public void A_city_in_several_zones_has_a_short_name(string zone, string? city) => Assert.Equal(city, CityNames.Short(zone));
}
