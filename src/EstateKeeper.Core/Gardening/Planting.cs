namespace EstateKeeper.Core.Gardening;

/// <summary>What the free beds of a garden get, and how much of it the player carries.</summary>
/// <param name="Crop">The crop the player chose for them.</param>
/// <param name="Soil">The soil item it's planted in.</param>
/// <param name="Seeds">How many of its seeds are in the player's bags.</param>
/// <param name="Soils">How many of the soil are in the player's bags.</param>
public sealed record Planting(Crop Crop, uint Soil, int Seeds, int Soils)
{
    /// <summary>Gets how many beds that's enough for.</summary>
    public int Beds => Math.Max(0, Math.Min(Seeds, Soils));

    /// <summary>Gets what a garden's free beds get, or null when the player chose nothing for them.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    public static Planting? Of(Garden garden, Func<uint, int> held)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(held);
        return Crops.Find(garden.FreeBedsGet) is { PotOnly: false } crop
            ? new(crop, garden.FreeBedsSoil, held(crop.Seed), held(garden.FreeBedsSoil))
            : null;
    }

    /// <summary>Gets the crops a player can choose for their beds: those with seeds in their bags, and the one they chose before.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    public static IReadOnlyList<(Crop Crop, int Seeds)> Choices(Garden garden, Func<uint, int> held)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(held);
        return [.. Crops.All.Where(c => !c.PotOnly).Select(c => (Crop: c, Seeds: held(c.Seed))).Where(c => c.Seeds > 0 || c.Crop.Id == garden.FreeBedsGet)];
    }

    /// <summary>Gets the soils a player can choose, in the same way. Potting Soil is always among them.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    public static IReadOnlyList<(uint Soil, int Count)> SoilChoices(Garden garden, Func<uint, int> held)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(held);
        return [.. Gardening.Soils.All.Select(s => (Soil: s, Count: held(s))).Where(s => s.Count > 0 || s.Soil == garden.FreeBedsSoil || s.Soil == Gardening.Soils.Potting)];
    }

    /// <summary>Gets what's missing for beds that are free, such as "no seeds in your bags", or nothing.</summary>
    /// <param name="page">The garden.</param>
    /// <param name="soilName">What the game calls the soil.</param>
    public string Missing(GardenPage page, string soilName)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.Spots.All(s => s.Pot || s.Reading.State != BedState.Empty) ? string.Empty
            : Seeds == 0 ? "no seeds in your bags"
            : Soils == 0 ? $"no {soilName} in your bags"
            : string.Empty;
    }
}
