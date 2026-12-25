using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The page with all gardens: which home comes first, and which beds it shows.</summary>
public class GardenListTests
{
    private const int KrakkaRoot = 49, ThavnairianOnion = 50;

    private static readonly DateTimeOffset Now = new(2026, 12, 28, 19, 20, 0, TimeSpan.FromHours(11));

    private static HomeGarden Home(string name, PlanterKind kind, params (int Crop, double Planted, double Watered)[] beds)
    {
        var garden = new Garden();
        var planter = garden.Planter(kind, 1);
        for (var i = 0; i < beds.Length; i++)
        {
            planter.Beds[i].Plant(Crops.Find(beds[i].Crop)!, 7766, Now.AddHours(-beds[i].Planted));
            planter.Beds[i].Water(Now.AddHours(-beds[i].Watered));
        }

        for (var i = beds.Length; i < planter.Beds.Count; i++)
        {
            planter.Beds[i].Clear(Now);
        }

        var home = new Estate { Nickname = name, World = "Gilgamesh", District = ResidentialDistrict.Mist, Ward = 3, Plot = 9 };
        return new HomeGarden(home, new GardenPage(garden, Now, TimeZoneInfo.Utc, c => $"Crop {c.Id}"));
    }

    // In the player's own order: nothing planted, growing, two ready, four ready, to water soon, and one that wilts.
    private static List<HomeGarden> Homes() =>
    [
        Home("Bare", PlanterKind.Round),
        Home("Growing", PlanterKind.Round, (ThavnairianOnion, 30, 2)),
        Home("Two ready", PlanterKind.Round, (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20)),
        Home("Four ready", PlanterKind.Round, (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20)),
        Home("Dry", PlanterKind.Round, (ThavnairianOnion, 197, 23)),
        Home("Wilting", PlanterKind.Round, (KrakkaRoot, 80, 20), (ThavnairianOnion, 100, 30)),
    ];

    private static IEnumerable<string?> Names(GardenOrder order) => GardenList.Sorted(Homes(), order).Select(h => h.Home.Nickname);

    [Fact]
    public void TheGardenThatNeedsThePlayerComesFirst() =>
        Assert.Equal(["Wilting", "Dry", "Four ready", "Two ready", "Growing", "Bare"], Names(GardenOrder.Urgent));

    [Fact]
    public void OrTheOneWithSomethingToHarvest() =>
        Assert.Equal(["Wilting", "Four ready", "Two ready", "Dry", "Growing", "Bare"], Names(GardenOrder.Ready));

    [Fact]
    public void OrThePlayersOwnOrder() =>
        Assert.Equal(["Bare", "Growing", "Two ready", "Four ready", "Dry", "Wilting"], Names(GardenOrder.Homes));

    [Theory]
    [InlineData(GardenFilter.Everything, "Bed 2|Bed 1")]
    [InlineData(GardenFilter.ToWater, "Bed 2")]
    [InlineData(GardenFilter.Ready, "Bed 1")]
    public void AFilterShowsOnlyTheBedsItIsFor(GardenFilter filter, string rows)
    {
        var wilting = Homes()[^1].Page;
        Assert.Equal(rows.Split('|'), GardenList.Shown(wilting, filter).Select(r => r.Where));
    }

    [Fact]
    public void ABareGardenHasNoRows() => Assert.Empty(GardenList.Shown(Homes()[0].Page, GardenFilter.Everything));
}
