using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The page with all gardens: which home comes first.</summary>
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

    // In the player's own order: nothing planted, all planted and well, two ready, four ready, to water soon, one that dies
    // tomorrow, and one that dies sooner.
    private static List<HomeGarden> Homes() =>
    [
        Home("Bare", PlanterKind.Round),
        Home("Well", PlanterKind.Flowerpot, (ThavnairianOnion, 30, 2)),
        Home("Two ready", PlanterKind.Round, (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20)),
        Home("Four ready", PlanterKind.Round, (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20), (KrakkaRoot, 80, 20)),
        Home("Dry", PlanterKind.Round, (ThavnairianOnion, 197, 23)),
        Home("Wilting", PlanterKind.Round, (KrakkaRoot, 80, 20), (ThavnairianOnion, 100, 30), (ThavnairianOnion, 100, 30)),
        Home("Dying", PlanterKind.Round, (ThavnairianOnion, 100, 46), (ThavnairianOnion, 100, 23.8)),
    ];

    // "Crops at risk of dying. Crops requiring watering. Crops ready to harvest. Gardens requiring planting. Healthy gardens." (Renomaly, 2026-12-26)
    [Fact]
    public void TheGardenThatNeedsThePlayerComesFirst() =>
        Assert.Equal(["Dying", "Wilting", "Dry", "Four ready", "Two ready", "Bare", "Well"], GardenList.Sorted(Homes()).Select(h => h.Home.Nickname));

    [Fact]
    public void BedsReservedForAPlanArentFreeToPlant()
    {
        HomeGarden[] all = [Home("Reserved", PlanterKind.Round, (ThavnairianOnion, 30, 2)), Home("Free", PlanterKind.Round, (ThavnairianOnion, 30, 2), (ThavnairianOnion, 30, 2))];
        Assert.Equal(["Reserved", "Free"], GardenList.Sorted(all).Select(h => h.Home.Nickname));
        Assert.Equal(["Free", "Reserved"], GardenList.Sorted(all, g => g.Home.Nickname == "Free" ? 2 : 0).Select(h => h.Home.Nickname));
    }
}
