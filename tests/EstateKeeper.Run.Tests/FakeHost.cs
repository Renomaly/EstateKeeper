using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Storage;
using EstateKeeper.Shopping;

namespace EstateKeeper.Run.Tests;

/// <summary>The plugin's services for the run, in memory.</summary>
internal sealed class FakeHost : IShoppingHost
{
    public EstateData Data { get; } = new();

    public Configuration Configuration { get; } = new() { ShoppingUseRetainers = false };

    public int Saves { get; private set; }

    public bool Save()
    {
        Saves++;
        return true;
    }

    public ShoppingPreferences PreferencesFor(DecorProject? project) => new();

    public void InvalidatePlan()
    {
    }

    public List<string> Congested { get; } = [];

    public void NoteCongested(string world) => Congested.Add(world);

    public void WantLivePrices(IEnumerable<uint> itemIds)
    {
    }

    public string DataCenterOf(string world) => "Primal";

    public string ItemName(uint itemId) => $"Item {itemId}";

    public Vector3? NearestSpot(ItemSources.Vendor vendor, Vector3 from) => null;

    public (uint Row, string Name, Vector2 Position)? NearestHousingShard(uint territory, Vector3 target) => null;

    public IReadOnlyCollection<string> MenuLabels(uint shopId) => [];

    public IReadOnlyList<(uint ItemId, string Name)> ShopLines(uint shopId) => [];

    public void ShowShoppingWindow()
    {
    }
}
