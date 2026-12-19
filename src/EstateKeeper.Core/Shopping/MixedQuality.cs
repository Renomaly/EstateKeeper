using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Shopping;

/// <summary>
/// Mixed quality in one run (Decorate and Shopping restructure, phase 3; Renomaly chose "buy each quality separately",
/// 2026-12-19). "NQ only" and "HQ only" lines of one item stay separate through planning and the run: the planner and
/// run key an item's HQ need by <see cref="Of(uint, bool)"/> (id + <see cref="HeldQuality.HqOffset"/>, as the game and
/// EstateKeeper's inventory number HQ items), so each has its own route line, fallback worlds and share of the
/// purchases. "Any" lines (and Decorate lines, which have no quality) take whichever is cheaper.
/// </summary>
public static class MixedQuality
{
    /// <summary>Gets the key a need is planned and counted under: the item id, or id + HqOffset for its HQ need.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="hq">Whether it is the item's HQ need.</param>
    /// <returns>The key.</returns>
    public static uint Of(uint itemId, bool hq) => hq ? itemId + HeldQuality.HqOffset : itemId;

    /// <summary>Gets the key for a need of one quality: an HQ only need's HQ key, else the item id.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="quality">The need's quality.</param>
    /// <returns>The key.</returns>
    public static uint Of(uint itemId, ItemQuality quality) => Of(itemId, quality == ItemQuality.HqOnly);

    /// <summary>Gets the item a key is for.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The item id.</returns>
    public static uint ItemOf(uint key) => key >= HeldQuality.HqOffset ? key - HeldQuality.HqOffset : key;

    /// <summary>Gets whether a key is an item's HQ need.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True for an HQ key.</returns>
    public static bool IsHq(uint key) => key >= HeldQuality.HqOffset;

    /// <summary>Gets whether a line asks for one quality only.</summary>
    /// <param name="quality">The line's quality; null for a Decorate line.</param>
    /// <returns>True for NQ only or HQ only.</returns>
    public static bool Strict(ItemQuality? quality) => quality is ItemQuality.NqOnly or ItemQuality.HqOnly;

    /// <summary>
    /// Gets whether one line's owned pieces are counted before another's, so a piece is never counted twice and a
    /// flexible line doesn't take a piece a stricter one needs: lines that ask for one quality come first (each from
    /// its own quality, in picked order); "Any" and Decorate lines then share what is left, in picked order.
    /// </summary>
    /// <param name="mine">The line being counted.</param>
    /// <param name="myOrder">Its place in picked order.</param>
    /// <param name="theirs">The other line.</param>
    /// <param name="theirOrder">The other line's place.</param>
    /// <returns>True when the other line's counted pieces are held back from this one.</returns>
    public static bool CountsBefore(ItemQuality? mine, int myOrder, ItemQuality? theirs, int theirOrder)
    {
        if (Strict(mine))
        {
            return theirs == mine && theirOrder < myOrder;
        }

        return Strict(theirs) || theirOrder < myOrder;
    }

    /// <summary>Gets how many pieces a set of lines count as owned, following <see cref="CountsBefore"/>.</summary>
    /// <param name="lines">Each line's quality and pieces wanted, in picked order.</param>
    /// <param name="nq">Normal quality pieces held.</param>
    /// <param name="hq">High quality pieces held.</param>
    /// <returns>Pieces counted per line, in the same order.</returns>
    public static IReadOnlyList<int> Owned(IReadOnlyList<(ItemQuality? Quality, int Wanted)> lines, int nq, int hq)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var counted = new int[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            var (quality, wanted) = lines[i];
            var held = quality switch
            {
                ItemQuality.NqOnly => nq,
                ItemQuality.HqOnly => hq,
                _ => nq + hq,
            };
            var before = 0;
            for (var j = 0; j < lines.Count; j++)
            {
                if (j != i && CountsBefore(quality, i, lines[j].Quality, j))
                {
                    before += Counted(j);
                }
            }

            counted[i] = Math.Clamp(held - before, 0, Math.Max(0, wanted));
        }

        return counted;

        // Strict lines never depend on flexible ones, so counting strict lines first is enough.
        int Counted(int j)
        {
            if (Strict(lines[j].Quality))
            {
                var (quality, wanted) = lines[j];
                var held = quality == ItemQuality.NqOnly ? nq : hq;
                var before = 0;
                for (var k = 0; k < j; k++)
                {
                    if (lines[k].Quality == quality)
                    {
                        before += Counted(k);
                    }
                }

                return Math.Clamp(held - before, 0, Math.Max(0, wanted));
            }

            return counted[j];
        }
    }

    /// <summary>
    /// Splits what an item's lines still need between its NQ and HQ listings. "NQ only" pieces come from NQ listings
    /// and "HQ only" from HQ listings; each "Any" piece then goes where the next piece is cheaper. With no listings
    /// left on either side, the rest of "Any" stays with NQ, so a missing HQ listing never holds it up.
    /// </summary>
    /// <param name="nq">Pieces wanted as NQ only.</param>
    /// <param name="hq">Pieces wanted as HQ only.</param>
    /// <param name="any">Pieces any quality will do for (Decorate lines included).</param>
    /// <param name="listings">The item's usable listings, both qualities.</param>
    /// <returns>Pieces to buy as NQ and as HQ, "Any" included.</returns>
    public static (int Nq, int Hq) Split(int nq, int hq, int any, IEnumerable<MarketListing> listings)
    {
        ArgumentNullException.ThrowIfNull(listings);
        nq = Math.Max(0, nq);
        hq = Math.Max(0, hq);
        any = Math.Max(0, any);

        // One price per piece, cheapest first, on each side.
        var all = listings.Where(l => l.Quantity > 0).ToList();
        var nqPieces = all.Where(l => !l.Hq).OrderBy(l => l.Unit).SelectMany(l => Enumerable.Repeat(l.Unit, l.Quantity)).Skip(nq).GetEnumerator();
        var hqPieces = all.Where(l => l.Hq).OrderBy(l => l.Unit).SelectMany(l => Enumerable.Repeat(l.Unit, l.Quantity)).Skip(hq).GetEnumerator();
        var nqNext = nqPieces.MoveNext() ? nqPieces.Current : (long?)null;
        var hqNext = hqPieces.MoveNext() ? hqPieces.Current : (long?)null;
        int toNq = 0, toHq = 0;
        for (var i = 0; i < any; i++)
        {
            if (hqNext is { } h && (nqNext is not { } n || h < n))
            {
                toHq++;
                hqNext = hqPieces.MoveNext() ? hqPieces.Current : null;
            }
            else
            {
                toNq++;
                nqNext = nqNext is null ? null : nqPieces.MoveNext() ? nqPieces.Current : null;
            }
        }

        return (nq + toNq, hq + toHq);
    }

    /// <summary>
    /// Gets what each line wants under each key, for sharing purchases out: per key, "NQ only" or "HQ only" lines first
    /// (picked order), then "Any" lines, whose pieces go to the NQ key up to <paramref name="anyToNq"/> and the rest to the HQ key.
    /// </summary>
    /// <param name="lines">The item's lines: source, quality, pieces still to buy, in picked order.</param>
    /// <param name="itemId">The item.</param>
    /// <param name="anyToNq">How many "Any" pieces the split sent to NQ.</param>
    /// <returns>The shares, in the order purchases fill them.</returns>
    public static IReadOnlyList<RunShare> Shares(IReadOnlyList<(Guid? ProjectId, ItemQuality? Quality, int Quantity)> lines, uint itemId, int anyToNq)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var strict = lines.Where(l => Strict(l.Quality) && l.Quantity > 0)
            .Select(l => new RunShare(l.ProjectId, Of(itemId, l.Quality == ItemQuality.HqOnly), l.Quantity));
        var flexible = new List<RunShare>();
        var nqLeft = Math.Max(0, anyToNq);
        foreach (var line in lines.Where(l => !Strict(l.Quality) && l.Quantity > 0))
        {
            var toNq = Math.Min(nqLeft, line.Quantity);
            nqLeft -= toNq;
            if (toNq > 0)
            {
                flexible.Add(new RunShare(line.ProjectId, itemId, toNq));
            }

            if (line.Quantity - toNq > 0)
            {
                flexible.Add(new RunShare(line.ProjectId, Of(itemId, true), line.Quantity - toNq));
            }
        }

        return [.. strict, .. flexible];
    }
}
