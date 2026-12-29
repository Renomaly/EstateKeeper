using System.Text.Json;
using System.Text.Json.Nodes;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests;

/// <summary>What a stable build, which has no Gardening yet, does with the saved gardens and plans of a testing build.</summary>
public sealed class PlanListsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
    private readonly string directory = Directory.CreateTempSubdirectory("ek-plan-lists-").FullName;

    private string MainPath => Path.Combine(directory, "estate-data.json");

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private JsonFileStore<EstateData> Store(string version) =>
        new(MainPath, keepUnknown: true, safetyCopy: Path.Combine(directory, "estate-data.safety-copy.json"), savedBy: version);

    private static string Json(object? value) => JsonSerializer.Serialize(value);

    private static (EstateData Data, DecorProject Own, DecorProject OfPlan, CrossUse Plan) Tester()
    {
        var home = new Estate { World = "Adamantoise", Garden = new Garden() };
        var patch = home.Garden.Planter(PlanterKind.Deluxe, 1);
        patch.Plant(1, Crops.Find(7)!, Soils.Potting, Now.AddDays(-2));
        patch.Beds[0].Water(Now.AddDays(-1));
        var plan = new CrossUse { Target = 38, Wanted = 10, Shops = true, StartedAt = Now.AddDays(-2), Limits = new CrossLimits { Gil = 400_000 } };
        DecorProject own = new() { Name = "Groceries", Kind = ListKind.Shopping }, ofPlan = new() { Name = "10 Thavnairian Onions", Kind = ListKind.Shopping, PlanId = plan.Id };
        var data = new EstateData
        {
            Estates = [home],
            Crossbreeding = [plan],
            Harvests = new HarvestLog(),
            GardenRecords = new OwnRecords(),
            Rounds = [new Round { Home = home.Id, StartedAt = Now.AddDays(-1), BrokeAt = Now.AddHours(-20) }],
            DecorProjects = [own, ofPlan],
            Wishlist = [new WishlistItem { ItemId = 5, ProjectId = own.Id }, new WishlistItem { ItemId = 7738, ProjectId = ofPlan.Id, Quantity = 4 }, new WishlistItem { ItemId = 8 }],
            DecorReservations = [new DecorReservation { ProjectId = ofPlan.Id, ItemId = 7738, Count = 2 }, new DecorReservation { ProjectId = own.Id, ItemId = 5, Count = 1 }],
            ShoppingHistory = [Run(3, ofPlan.Id), Run(2, own.Id), Run(1, ofPlan.Id, own.Id)],
        };
        data.Harvests.Add(home.Id, patch, patch.Beds[0], 5, 1, Now.AddDays(-1));
        return (data, own, ofPlan, plan);
    }

    // A run that ended some hours after the others began, for one list or several.
    private static ShoppingRunRecord Run(int hours, params Guid[] lists) => new()
    {
        ProjectId = lists[0],
        Ended = Now.AddDays(-1).AddHours(hours),
        Projects = [.. lists.Select(l => new RunRecordProject { ProjectId = l })],
    };

    [Fact]
    public void StableShowsNoListThatAPlanWrites()
    {
        var (data, own, _, plan) = Tester();
        Assert.True(PlanLists.Settle(data, gardening: false));
        Assert.Equal([own], data.DecorProjects);
        Assert.Equal([5u, 8u], data.Wishlist.Select(w => w.ItemId));
        Assert.Equal([own.Id], data.DecorReservations.Select(r => r.ProjectId));

        // A run that was for a list of the player's own as well stays.
        Assert.Equal([own.Id, own.Id], data.ShoppingHistory.Select(r => ShoppingHistory.SourcesOf(r)[^1]!.Value));

        // The gardens and the plan aren't touched, and looking again finds nothing more to do.
        Assert.Equal([plan], data.Crossbreeding);
        Assert.False(PlanLists.Settle(data, gardening: false));
    }

    [Fact]
    public void GardensPlansAndListsComeBackAsTheyWereAfterAStableBuildSavedThem()
    {
        var (data, own, ofPlan, _) = Tester();
        string[] before = [Json(data.Estates), Json(data.Crossbreeding), Json(data.Harvests), Json(data.GardenRecords), Json(data.Rounds), Json(ofPlan)];
        var (items, runs) = (Json(data.Wishlist.Where(w => w.ProjectId == ofPlan.Id)), Json(data.ShoppingHistory));
        Store("0.1.0.900").Save(data);

        // Stable opens the file and saves it twice, the second time in a later session, with a list the player has made there.
        foreach (var version in new[] { "0.1.0.901", "0.1.0.902" })
        {
            var stable = Store(version);
            var there = stable.Load().Value;
            PlanLists.Settle(there, gardening: false);
            Assert.DoesNotContain(there.DecorProjects, p => p.PlanId is not null);
            there.DecorProjects.Add(new() { Name = version, Kind = ListKind.Shopping });
            stable.Save(there);
        }

        var back = Store("0.1.0.903").Load().Value;
        Assert.True(PlanLists.Settle(back, gardening: true));
        Assert.Null(back.PlanListsAside);
        string[] after = [Json(back.Estates), Json(back.Crossbreeding), Json(back.Harvests), Json(back.GardenRecords), Json(back.Rounds), Json(back.DecorProjects.Single(p => p.PlanId is not null))];
        Assert.Equal(before, after);
        Assert.Equal(items, Json(back.Wishlist.Where(w => w.ProjectId == ofPlan.Id)));
        Assert.Equal(runs, Json(back.ShoppingHistory));
        Assert.Equal([own.Name, "0.1.0.901", "0.1.0.902", ofPlan.Name], back.DecorProjects.Select(p => p.Name));
        Assert.Equal(ofPlan.Id, NextSupplies.ListOf(back, back.Crossbreeding!.Single())!.Id);
    }

    [Fact]
    public void NothingChangesForAPlayerWithoutPlans()
    {
        var data = new EstateData { DecorProjects = [new() { Kind = ListKind.Shopping }] };
        var before = Json(data);
        Assert.False(PlanLists.Settle(data, gardening: false));
        Assert.False(PlanLists.Settle(data, gardening: true));
        Assert.Equal(before, Json(data));
        Store("0.1.0.900").Save(data);
        Assert.DoesNotContain("planListsAside", File.ReadAllText(MainPath), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void APlanThatGotANewListFromAnOlderTestingBuildKeepsOnlyThatOne(int stableAgain)
    {
        // Stable puts the list aside, then a testing build from before that opens the file and finds a plan without a list.
        var (data, own, ofPlan, plan) = Tester();
        PlanLists.Settle(data, gardening: false);
        var newer = Another();

        // Stable may put that one aside too, before a testing build that knows of both opens the file (DalamudQA on PR 191),
        // and the older testing build may write yet another one after that.
        for (var i = 1; i <= stableAgain; i++)
        {
            PlanLists.Settle(data, gardening: false);
            newer = i < stableAgain ? Another() : newer;
        }

        Assert.True(PlanLists.Settle(data, gardening: true));
        Assert.Equal([own, newer], data.DecorProjects);
        Assert.Equal(3, Assert.Single(data.Wishlist, w => w.ItemId == 7738).Quantity);
        Assert.Equal(1, Assert.Single(data.DecorReservations, r => r.ItemId == 7738).Count);

        // What was bought for the plan before still belongs to it.
        Assert.Equal([[newer.Id], [own.Id], [newer.Id, own.Id]], data.ShoppingHistory.Select(r => ShoppingHistory.SourcesOf(r).Select(s => s!.Value)));

        DecorProject Another()
        {
            DecorProject list = new() { Name = ofPlan.Name, Kind = ListKind.Shopping, PlanId = plan.Id };
            data.DecorProjects.Add(list);
            data.Wishlist.Add(new WishlistItem { ItemId = 7738, ProjectId = list.Id, Quantity = 3 });
            data.DecorReservations.Add(new DecorReservation { ProjectId = list.Id, ItemId = 7738, Count = 1 });
            return list;
        }
    }

    [Fact]
    public void ListsPutAsideComeBackFromTheSafetyCopyAfterABuildThatDropsThem()
    {
        var (data, _, ofPlan, _) = Tester();
        PlanLists.Settle(data, gardening: false);
        Store("0.1.0.901").Save(data);

        // 0.1.0.349 and earlier drop what they don't know, the stamp as well. Later builds keep it.
        var saved = JsonNode.Parse(File.ReadAllText(MainPath))!.AsObject();
        foreach (var name in saved.Select(p => p.Key).Where(k => !SavedModel.Release12.Knows(typeof(EstateData), k)).ToList())
        {
            saved.Remove(name);
        }

        Assert.False(saved.ContainsKey("planListsAside"));
        File.WriteAllText(MainPath, saved.ToJsonString());
        var back = Store("0.1.0.903").Load().Value;
        PlanLists.Settle(back, gardening: true);
        Assert.Contains(back.DecorProjects, p => p.Id == ofPlan.Id);
        Assert.Equal(4, Assert.Single(back.Wishlist, w => w.ProjectId == ofPlan.Id).Quantity);
    }

    [Fact]
    public void AListThatIsThereAlreadyDoesNotComeTwice()
    {
        var (data, _, ofPlan, _) = Tester();
        PlanLists.Settle(data, gardening: false);
        data.DecorProjects.Add(ofPlan);
        data.Wishlist.Add(new WishlistItem { ItemId = 7738, ProjectId = ofPlan.Id, Quantity = 9 });
        PlanLists.Settle(data, gardening: true);
        Assert.Single(data.DecorProjects, p => p.Id == ofPlan.Id);
        Assert.Equal(9, Assert.Single(data.Wishlist, w => w.ProjectId == ofPlan.Id).Quantity);
    }
}
