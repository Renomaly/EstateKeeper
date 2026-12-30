using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Gardening stays out of stable until all of it has been tested (Renomaly, 2026-12-28). These run with each build: Release
/// as stable makes it, Dev, and QA.
/// </summary>
public class GardeningInStableTests
{
#if (QA_BUILD || DEV_BUILD) && !AS_STABLE
    private const bool Has = true;
#else
    private const bool Has = false;
#endif

    [Fact]
    public void Only_stable_goes_without_gardening() => Assert.Equal(Has, Features.Gardening);

    [Fact]
    public void Stable_has_three_places_and_opens_on_one_of_them()
    {
        MainPlace[] stable = [MainPlace.HouseHunt, MainPlace.Homes, MainPlace.Shopping];
        Assert.Equal(Has ? Places.All : stable, Plugin.PlacesShown);
        Assert.Equal(["Where I left off", .. Plugin.PlacesShown.Select(Places.Name)], Plugin.Openings.Select(o => o.Name));
        Assert.Equal(Has, Plugin.Openings.Exists(o => o.At == OpensAt.Gardening));
    }
}
