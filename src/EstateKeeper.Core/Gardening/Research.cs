namespace EstateKeeper.Core.Gardening;

/// <summary>How the player comes by a crop's seeds.</summary>
public enum SeedSource
{
    /// <summary>Botanists or miners gather them.</summary>
    Gathered,

    /// <summary>A merchant sells them for gil.</summary>
    Merchant,

    /// <summary>Two crops side by side give them.</summary>
    Crossed,

    /// <summary>A shop gives them for seals.</summary>
    Traded,

    /// <summary>EstateKeeper knows no way but other players.</summary>
    Unknown,
}

/// <summary>Where seeds come from.</summary>
public static class SeedSources
{
    /// <summary>Gets the easiest way to come by a crop's seeds. Many can be crossed as well.</summary>
    /// <param name="offer">How the player comes by them.</param>
    /// <param name="merchant">Whether a merchant sells them for gil.</param>
    /// <param name="crossed">Whether two other crops give them.</param>
    public static SeedSource Of(SeedOffer offer, bool merchant, bool crossed)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return offer.CanGather ? SeedSource.Gathered
            : merchant ? SeedSource.Merchant
            : crossed ? SeedSource.Crossed
            : offer.Trade is not null ? SeedSource.Traded
            : SeedSource.Unknown;
    }
}

/// <summary>How sure it is what a pair gives, and how often.</summary>
public enum PairProof
{
    /// <summary>The pair is known to give it. How often follows from the game's own rule, and nobody has measured it.</summary>
    Assumed,

    /// <summary>Players have measured how often it happens.</summary>
    Measured,

    /// <summary>The player's own harvests say how often it happens.</summary>
    Own,
}

/// <summary>What two crops side by side give in a soil.</summary>
/// <param name="Pair">The two crops.</param>
/// <param name="Gives">Every seed that can come of it with its chance, the likeliest first.</param>
/// <param name="Proof">How sure that is.</param>
/// <param name="Tried">How many of the player's own harvests had them side by side in a soil that crosses.</param>
/// <param name="Got">How many of those gave each seed.</param>
public sealed record PairAnswer(CrossPair Pair, IReadOnlyList<(int Crop, double Chance)> Gives, PairProof Proof, int Tried, IReadOnlyDictionary<int, int> Got)
{
    /// <summary>Gets the chance that a harvest gives no new seed.</summary>
    public double Nothing => Math.Max(0, 1 - Gives.Sum(g => g.Chance));

    /// <summary>Gets how long both of them take.</summary>
    public TimeSpan Grows => TimeSpan.FromHours(Math.Max(Crops.Find(Pair.One)!.GrowHours, Crops.Find(Pair.Other)!.GrowHours));

    /// <summary>Gets how often the one that wilts first needs water, or null when neither does.</summary>
    public TimeSpan? Wilts => new[] { Crops.Find(Pair.One)!.Wilts, Crops.Find(Pair.Other)!.Wilts }.Min();

    /// <summary>Gets the chance for one seed.</summary>
    public double ChanceOf(int crop) => Gives.FirstOrDefault(g => g.Crop == crop).Chance;

    /// <summary>Works out what a pair gives in a soil.</summary>
    /// <param name="pair">The two crops.</param>
    /// <param name="soil">The soil item they stand in.</param>
    /// <param name="own">The player's own harvests, or null when there are none.</param>
    public static PairAnswer Of(CrossPair pair, uint soil, HarvestLog? own)
    {
        ArgumentNullException.ThrowIfNull(pair);
        var tallies = own?.Crosses.Where(c => c.One == Math.Min(pair.One, pair.Other) && c.Other == Math.Max(pair.One, pair.Other)).ToList() ?? [];
        var gives = pair.Gives.Select(g => (Crop: g, Chance: CrossOutlook.Even(pair, soil, g))).OrderByDescending(g => g.Chance).ThenBy(g => g.Crop).ToList();
        var tried = tallies.Sum(t => t.Tried);

        // The soil's chance is measured, with crops of one kind and with shards. That two kinds halve it is the game's rule.
        var measured = pair.Gives.All(g => pair.Share(g) >= 1 || Crops.Find(g)!.Kind == CropKind.Shard);
        return new(pair, gives, tried > 0 ? PairProof.Own : measured ? PairProof.Measured : PairProof.Assumed, tried, tallies.SelectMany(t => t.Gave).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)));
    }

    /// <summary>Finds every pair with these crops in it and this seed among what it gives. What isn't asked for is null.</summary>
    public static IReadOnlyList<CrossPair> Find(CrossTable table, int? one, int? other, int? gives)
    {
        ArgumentNullException.ThrowIfNull(table);
        IEnumerable<CrossPair> found = (one, other, gives) switch
        {
            ({ } a, { } b, _) => table.Of(a, b) is { } pair ? [pair] : [],
            ({ } a, null, _) => table.With(a),
            (null, { } b, _) => table.With(b),
            (null, null, { } g) => table.For(g),
            _ => table.Crossed.SelectMany(table.For).Distinct(),
        };
        return [.. found.Where(p => gives is not { } g || p.Gives.Contains(g))];
    }
}
