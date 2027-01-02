using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Gardening stayed out of stable until it had been tested (Renomaly, 2026-12-28), and now ships in every build. Only one
/// made with -p:AsStable=true leaves it out. These run with each build: Release as stable makes it, Dev, and QA.
/// </summary>
public class GardeningInStableTests
{
#if AS_STABLE
    private const bool Has = false;
#else
    private const bool Has = true;
#endif

    [Fact]
    public void Every_build_has_gardening_unless_it_is_held_back() => Assert.Equal(Has, Features.Gardening);

    /// <summary>It's released later than the rest, so this stays as it is once stable has Gardening.</summary>
    [Fact]
#if (QA_BUILD || DEV_BUILD) && !AS_STABLE
    public void Only_stable_goes_without_automatic_gardening() => Assert.True(Features.AutomaticGardening);
#else
    public void Only_stable_goes_without_automatic_gardening() => Assert.False(Features.AutomaticGardening);
#endif

    [Fact]
    public void Without_it_there_are_three_places_and_it_opens_on_one_of_them()
    {
        MainPlace[] without = [MainPlace.HouseHunt, MainPlace.Homes, MainPlace.Shopping];
        Assert.Equal(Has ? Places.All : without, Plugin.PlacesShown);
        Assert.Equal(["Where I left off", .. Plugin.PlacesShown.Select(Places.Name)], Plugin.Openings.Select(o => o.Name));
        Assert.Equal(Has, Plugin.Openings.Exists(o => o.At == OpensAt.Gardening));
    }
}
