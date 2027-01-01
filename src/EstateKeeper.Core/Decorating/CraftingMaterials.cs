namespace EstateKeeper.Core.Decorating;

/// <summary>A recipe: what it makes and what goes in.</summary>
/// <param name="RecipeId">The game recipe id.</param>
/// <param name="ItemId">The item it makes.</param>
/// <param name="Yield">How many one craft makes.</param>
/// <param name="Job">The crafting job's short name, such as "CRP".</param>
/// <param name="Level">The job level it needs.</param>
/// <param name="Ingredients">Item id and amount per craft.</param>
public sealed record CraftRecipe(uint RecipeId, uint ItemId, int Yield, string Job, int Level, IReadOnlyList<(uint ItemId, int Amount)> Ingredients);

/// <summary>A material line: how many are needed, how many the player has, how many to get.</summary>
/// <param name="ItemId">The material's item id.</param>
/// <param name="Need">How many the crafts use.</param>
/// <param name="Have">How many the player has.</param>
public sealed record MaterialNeed(uint ItemId, int Need, int Have)
{
    /// <summary>Gets how many are still to get.</summary>
    public int ToGet => Math.Max(0, Need - Have);
}

/// <summary>What to craft and what it takes.</summary>
/// <param name="Final">The crafted furnishings, with how many crafts each.</param>
/// <param name="Precrafts">Intermediate crafted materials (such as lumber), with how many crafts each.</param>
/// <param name="Raw">Raw materials that aren't crafted, with need and have.</param>
public sealed record CraftPlan(IReadOnlyList<(CraftRecipe Recipe, int Crafts)> Final, IReadOnlyList<(CraftRecipe Recipe, int Crafts)> Precrafts, IReadOnlyList<MaterialNeed> Raw);

/// <summary>Works out the crafts and raw materials for a set of furnishings, using what the player already has.</summary>
public static class CraftingMaterials
{
    /// <summary>Plans the crafts.</summary>
    /// <param name="wanted">Item id and how many still to get.</param>
    /// <param name="recipeFor">Gets an item's recipe, or null when it isn't crafted.</param>
    /// <param name="have">How many of an item the player has in their bags (used for materials, not the wanted items).</param>
    /// <returns>The plan.</returns>
    public static CraftPlan Plan(IEnumerable<(uint ItemId, int Count)> wanted, Func<uint, CraftRecipe?> recipeFor, Func<uint, int> have)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(recipeFor);
        ArgumentNullException.ThrowIfNull(have);

        var final = new Dictionary<uint, (CraftRecipe Recipe, int Crafts)>();
        var needs = new Dictionary<uint, int>();
        foreach (var (id, count) in wanted)
        {
            if (count <= 0 || recipeFor(id) is not { } recipe)
            {
                continue;
            }

            var crafts = (count + recipe.Yield - 1) / Math.Max(1, recipe.Yield);
            final[id] = final.TryGetValue(id, out var f) ? (recipe, f.Crafts + crafts) : (recipe, crafts);
        }

        foreach (var (recipe, crafts) in final.Values)
        {
            foreach (var (item, amount) in recipe.Ingredients)
            {
                needs[item] = needs.GetValueOrDefault(item) + (amount * crafts);
            }
        }

        // Break crafted materials down level by level, using stock on hand first.
        var precrafts = new Dictionary<uint, (CraftRecipe Recipe, int Crafts)>();
        for (var pass = 0; pass < 8; pass++)
        {
            var expanded = false;
            foreach (var (item, need) in needs.ToList())
            {
                if (final.ContainsKey(item) || recipeFor(item) is not { } recipe)
                {
                    continue;
                }

                var made = precrafts.TryGetValue(item, out var p) ? p.Crafts * Math.Max(1, recipe.Yield) : 0;
                var shortfall = need - Math.Max(0, have(item)) - made;
                if (shortfall <= 0)
                {
                    continue;
                }

                var crafts = (shortfall + recipe.Yield - 1) / Math.Max(1, recipe.Yield);
                precrafts[item] = (recipe, (precrafts.TryGetValue(item, out var q) ? q.Crafts : 0) + crafts);
                foreach (var (sub, amount) in recipe.Ingredients)
                {
                    needs[sub] = needs.GetValueOrDefault(sub) + (amount * crafts);
                }

                expanded = true;
            }

            if (!expanded)
            {
                break;
            }
        }

        // Raw materials, plus crafted materials the player already holds some of (so the list says they're covered).
        var raw = needs
            .Where(kv => kv.Value > 0 && (recipeFor(kv.Key) is null || have(kv.Key) > 0))
            .Select(kv => new MaterialNeed(kv.Key, kv.Value, Math.Min(kv.Value, Math.Max(0, have(kv.Key)))))
            .OrderByDescending(m => m.ToGet)
            .ThenBy(m => m.ItemId)
            .ToList();
        return new CraftPlan(final.Values.ToList(), precrafts.Values.ToList(), raw);
    }

    /// <summary>Gets everything that goes into some items, and into that.</summary>
    /// <param name="items">The items.</param>
    /// <param name="recipeFor">Gets an item's recipe, or null when it isn't crafted.</param>
    public static HashSet<uint> AllOf(IEnumerable<uint> items, Func<uint, CraftRecipe?> recipeFor)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(recipeFor);
        HashSet<uint> materials = [];
        var open = new Queue<uint>(items);
        while (open.TryDequeue(out var id))
        {
            foreach (var (material, _) in recipeFor(id)?.Ingredients ?? [])
            {
                if (materials.Add(material))
                {
                    open.Enqueue(material);
                }
            }
        }

        return materials;
    }

    /// <summary>
    /// Estimates what the materials for one piece cost: each material where it's cheapest, or made from its own materials
    /// when that costs less. What the player already has isn't taken off.
    /// </summary>
    /// <param name="itemId">The piece.</param>
    /// <param name="recipeFor">Gets an item's recipe, or null when it isn't crafted.</param>
    /// <param name="priceOf">Gets what one of a material costs to buy, or null when that isn't known.</param>
    /// <returns>The gil, rounded up, or null when it has no recipe or a material has no price.</returns>
    public static long? CostOfOne(uint itemId, Func<uint, CraftRecipe?> recipeFor, Func<uint, long?> priceOf)
    {
        ArgumentNullException.ThrowIfNull(recipeFor);
        ArgumentNullException.ThrowIfNull(priceOf);
        var known = new Dictionary<uint, double?>();
        return Made(itemId, 0) is { } cost ? (long)Math.Ceiling(Math.Round(cost, 3)) : null;

        double? Made(uint id, int depth)
        {
            if (depth > 8 || recipeFor(id) is not { } recipe)
            {
                return null;
            }

            double sum = 0;
            foreach (var (material, amount) in recipe.Ingredients)
            {
                if (Got(material, depth + 1) is not { } each)
                {
                    return null;
                }

                sum += each * amount;
            }

            return sum / Math.Max(1, recipe.Yield);
        }

        double? Got(uint id, int depth)
        {
            if (known.TryGetValue(id, out var each))
            {
                return each;
            }

            // Known before its own recipe is looked at, so one that needs itself ends here.
            var bought = known[id] = priceOf(id);
            return known[id] = Made(id, depth) is { } made && (bought is not { } price || made < price) ? made : bought;
        }
    }

    /// <summary>
    /// Writes the plan as a Teamcraft-style list ("3x Item"), which Artisan's Teamcraft import reads: one block of
    /// final items and one of precrafts.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="nameOf">Gets an item's name.</param>
    /// <returns>The final items text and the precrafts text.</returns>
    public static (string Final, string Precrafts) ToTeamcraftText(CraftPlan plan, Func<uint, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(nameOf);
        static string Lines(IEnumerable<(CraftRecipe Recipe, int Crafts)> list, Func<uint, string> nameOf) =>
            string.Join("\n", list.Select(l => $"{l.Crafts * Math.Max(1, l.Recipe.Yield)}x {nameOf(l.Recipe.ItemId)}"));
        return (Lines(plan.Final, nameOf), Lines(plan.Precrafts, nameOf));
    }
}
