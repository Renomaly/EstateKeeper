using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

/// <summary>"How much is a riviera bed?" gave 223 gil to craft it, and 153 a little later (DalamudQA, 2026-12-31).</summary>
public class PriceWaitTests
{
    private const uint Bed = 1, Lumber = 2, Nails = 3, Log = 4;

    private static readonly Dictionary<uint, CraftRecipe> Recipes = new()
    {
        [Bed] = new(Bed, Bed, 1, "CRP", 50, [(Lumber, 5), (Nails, 1)]),
        [Lumber] = new(Lumber, Lumber, 1, "CRP", 48, [(Log, 3)]),
    };

    // What merchants ask, and what the market board does once it was looked up.
    private static readonly Dictionary<uint, long> Merchant = new() { [Lumber] = 40, [Nails] = 23 };
    private static readonly Dictionary<uint, long> Board = new() { [Bed] = 900, [Lumber] = 26, [Nails] = 30, [Log] = 50 };

    /// <summary>He's asked in every frame, as in the game: the bed's price comes first, and then those of its materials.</summary>
    [Fact]
    public void The_first_cost_to_craft_is_the_right_one()
    {
        HashSet<uint> lookedUp = [];
        List<long?> costs = [];
        List<PriceWait> waits = [];
        foreach (var request in new uint[][] { [], [Bed], [.. CraftingMaterials.AllOf([Bed], Recipes.GetValueOrDefault)] })
        {
            lookedUp.UnionWith(request);
            costs.Add(Cost(lookedUp));
            waits.Add(Wait(lookedUp, givesUp: false));
        }

        // Too high as long as the lumber counts for what a merchant asks.
        Assert.Equal([223, 223, 153], costs);
        Assert.Equal(153, costs[waits.FindIndex(w => w != PriceWait.Wait)]);
        Assert.Equal([PriceWait.Wait, PriceWait.Wait, PriceWait.Answer], waits);
    }

    /// <summary>When the materials' prices don't come, he still says what the bed costs, and nothing about crafting it.</summary>
    [Fact]
    public void Without_the_materials_he_leaves_the_cost_to_craft_out()
    {
        Assert.Equal(PriceWait.AnswerWithoutCrafting, Wait([Bed], givesUp: true));
        Assert.Equal(PriceWait.AnswerWithoutCrafting, Wait([Bed, Lumber, Nails], givesUp: true));
        Assert.Equal(PriceWait.Wait, Wait([], givesUp: true));
    }

    /// <summary>What has no recipe has nothing to wait for.</summary>
    [Fact]
    public void Something_that_isnt_crafted_is_answered_at_once() =>
        Assert.Equal(PriceWait.Answer, PriceWaits.For([Log], _ => true, id => Materials(id, [Log]), givesUp: false));

    private static PriceWait Wait(HashSet<uint> lookedUp, bool givesUp) => PriceWaits.For([Bed], lookedUp.Contains, id => Materials(id, lookedUp), givesUp);

    private static bool Materials(uint item, HashSet<uint> lookedUp) => CraftingMaterials.AllOf([item], Recipes.GetValueOrDefault).All(lookedUp.Contains);

    private static long? Cost(HashSet<uint> lookedUp) => CraftingMaterials.CostOfOne(Bed, Recipes.GetValueOrDefault, id =>
    {
        long? board = lookedUp.Contains(id) ? Board[id] : null;
        return Merchant.TryGetValue(id, out var merchant) && !(board < merchant) ? merchant : board;
    });
}
