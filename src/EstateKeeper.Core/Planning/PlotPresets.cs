using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Planning;

/// <summary>Where a filter preset comes from.</summary>
public enum PresetKind
{
    /// <summary>Ships with EstateKeeper.</summary>
    BuiltIn,

    /// <summary>Made from one of the player's active housing goals.</summary>
    Goal,

    /// <summary>Saved by the player.</summary>
    Saved,
}

/// <summary>A named set of Browse plots filters and sort.</summary>
public sealed class PlotPreset
{
    /// <summary>Gets or sets the name the player sees.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the filters and sort it applies.</summary>
    public PlotFilter Filter { get; set; } = new();

    /// <summary>Gets or sets where it comes from. Only saved presets are stored.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PresetKind Kind { get; set; } = PresetKind.Saved;

    /// <summary>Gets or sets a one-line description for its tooltip.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Description { get; set; } = string.Empty;
}

/// <summary>The presets offered on Browse plots: built-in ones, one per active house goal, then the player's own.</summary>
public static class PlotPresets
{
    /// <summary>Gets the presets that ship with EstateKeeper.</summary>
    public static IReadOnlyList<PlotPreset> BuiltIn { get; } =
    [
        new()
        {
            Name = "Affordable small houses",
            Kind = PresetKind.BuiltIn,
            Description = "Small plots individuals can buy, best odds first among the ones your gil covers.",
            Filter = new PlotFilter { Sizes = [PlotSize.Small], Buyer = BuyerFilter.Personal, Sort = PlotSort.BestOddsInBudget },
        },
        new()
        {
            Name = "Large FC houses",
            Kind = PresetKind.BuiltIn,
            Description = "Large plots free companies can buy, best odds first.",
            Filter = new PlotFilter { Sizes = [PlotSize.Large], Buyer = BuyerFilter.FreeCompany, Sort = PlotSort.BestOdds },
        },
        new()
        {
            Name = "Best winning odds",
            Kind = PresetKind.BuiltIn,
            Description = "Every plot accepting entries, best odds first.",
            Filter = new PlotFilter { Sort = PlotSort.BestOdds },
        },
    ];

    /// <summary>Gets a preset for each active house goal, named after it.</summary>
    public static IReadOnlyList<PlotPreset> FromGoals(IEnumerable<Budget> goals)
    {
        ArgumentNullException.ThrowIfNull(goals);
        return goals
            .Where(g => g.IsHouse && g.IsActive)
            .Select(g =>
            {
                var filter = HousingGoals.FilterFor(g);
                filter.Sort = PlotSort.BestOdds;
                return new PlotPreset
                {
                    Name = g.Name.Length > 0 ? g.Name : "Housing goal",
                    Kind = PresetKind.Goal,
                    Description = $"From your housing goal: {g.Size} · {HousingGoals.Describe(g)} · up to {Gil.Short(g.GoalGil)}.",
                    Filter = filter,
                };
            })
            .ToList();
    }

    /// <summary>Gets every preset in menu order: built-in, from goals, then saved.</summary>
    public static IReadOnlyList<PlotPreset> All(IEnumerable<Budget> goals, IEnumerable<PlotPreset> saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        return [.. BuiltIn, .. FromGoals(goals), .. saved.Select(s => { s.Kind = PresetKind.Saved; return s; })];
    }

    /// <summary>Gets the preset the filter currently matches exactly, if any.</summary>
    public static PlotPreset? Matching(PlotFilter filter, IEnumerable<PlotPreset> presets)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(presets);
        return presets.FirstOrDefault(p => p.Filter.SameAs(filter));
    }

    /// <summary>Saves the filter under a name, replacing a saved preset of the same name. Returns false for a blank name.</summary>
    public static bool Save(List<PlotPreset> saved, string name, PlotFilter filter)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(filter);
        name = (name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return false;
        }

        saved.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        saved.Add(new PlotPreset { Name = name, Filter = filter.Clone() });
        return true;
    }
}
