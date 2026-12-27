using System.Numerics;

namespace EstateKeeper.Core.Gardening;

/// <summary>How the two crops of a cross share a patch. Saved as a number: never renumber them.</summary>
public enum CrossLayout
{
    /// <summary>By turns, four and four in a deluxe patch. Both are harvested, and then the patch is planted again.</summary>
    ByTurns = 0,

    /// <summary>Three beds of a deluxe patch grow the first crop, and those stay. The five beside them are planted again and again.</summary>
    OneStays = 1,

    /// <summary>The same with the second crop in the three beds that stay.</summary>
    OtherStays = 2,
}

/// <summary>Some of a patch's beds.</summary>
/// <param name="Bits">One bit for each bed, the first bed's being the lowest.</param>
public readonly record struct BedSet(int Bits)
{
    /// <summary>Gets how many beds they are.</summary>
    public int Count => BitOperations.PopCount((uint)Bits);

    /// <summary>Gets a value indicating whether it's none at all.</summary>
    public bool None => Bits == 0;

    /// <summary>Gets their numbers, from the lowest on.</summary>
    public IEnumerable<int> Numbers
    {
        get
        {
            for (var left = Bits; left != 0; left &= left - 1)
            {
                yield return BitOperations.TrailingZeroCount(left) + 1;
            }
        }
    }

    /// <summary>Gets the beds of both.</summary>
    public static BedSet operator |(BedSet one, BedSet other) => new(one.Bits | other.Bits);

    /// <summary>Gets the beds that are in both.</summary>
    public static BedSet operator &(BedSet one, BedSet other) => new(one.Bits & other.Bits);

    /// <summary>Gets the beds of the one without those of the other.</summary>
    public static BedSet operator -(BedSet one, BedSet other) => new(one.Bits & ~other.Bits);

    /// <summary>Gets a set of beds by their numbers.</summary>
    public static BedSet Of(IEnumerable<int> beds)
    {
        ArgumentNullException.ThrowIfNull(beds);
        return new(beds.Aggregate(0, (bits, bed) => bits | (1 << (bed - 1))));
    }

    /// <summary>Gets all beds of a kind of patch.</summary>
    public static BedSet All(PlanterKind kind) => new((1 << Garden.BedsIn(kind)) - 1);

    /// <summary>Gets the lowest one alone.</summary>
    public BedSet Lowest() => new(Bits & -Bits);

    /// <summary>Gets a value indicating whether a bed is among them.</summary>
    public bool Has(int bed) => ((Bits >> (bed - 1)) & 1) == 1;
}

/// <summary>What goes into a patch's free beds for one cross.</summary>
/// <param name="One">The beds that get the first crop.</param>
/// <param name="Other">The beds that get the second one.</param>
/// <param name="Alone">Those of them with nothing beside them to cross with when they're planted.</param>
/// <param name="Temporary">Those that get a seed first which only gives their neighbours a partner. It's pulled out and planted again once they stand.</param>
public readonly record struct CrossFill(BedSet One, BedSet Other, BedSet Alone, BedSet Temporary)
{
    /// <summary>Gets how many beds are planted.</summary>
    public int Beds => One.Count + Other.Count;

    /// <summary>Gets how many of them can cross.</summary>
    public int Crosses => Beds - Alone.Count;

    /// <summary>Gets how many seeds of the first crop that takes.</summary>
    public int TakesOne => One.Count + (Temporary & One).Count;

    /// <summary>Gets how many seeds of the second one it takes.</summary>
    public int TakesOther => Other.Count + (Temporary & Other).Count;
}

/// <summary>One bed's turn when a patch is planted.</summary>
/// <param name="Bed">The bed's number.</param>
/// <param name="Temporary">Whether it's a seed that's pulled out again.</param>
/// <param name="Again">Whether such a seed is pulled out of it first.</param>
public readonly record struct CrossTurnOfBed(int Bed, bool Temporary = false, bool Again = false);

/// <summary>
/// Where the two crops of a cross go in a patch, and in which order. The game decides a cross the moment a seed is planted,
/// from what stands beside it, so a bed that's planted first has nothing to cross with. The layouts are those of FFXIV
/// Gardening's diagrams (www.ffxivgardening.com/cross-diagrams).
/// </summary>
public static class CrossBeds
{
    // For every set of a patch's beds: those that touch one of them.
    private static readonly int[][] Near = [.. new[] { PlanterKind.Round, PlanterKind.Oblong, PlanterKind.Deluxe }.Select(Touching)];

    /// <summary>Gets the beds that touch one of some others.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="beds">The others.</param>
    public static BedSet Beside(PlanterKind kind, BedSet beds) => new(Near[At(kind)][beds.Bits]);

    /// <summary>Gets which beds of a patch are for which of the two crops.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="layout">The layout.</param>
    /// <param name="turned">Whether the second crop gets the first bed when they're planted by turns.</param>
    public static (BedSet One, BedSet Other) Of(PlanterKind kind, CrossLayout layout, bool turned = false)
    {
        var all = BedSet.All(kind);

        // Every other bed touches one of the few that stay, so in a round patch it takes two of them.
        var few = new BedSet(kind switch { PlanterKind.Deluxe => 0b0101_0010, PlanterKind.Oblong => 0b01_0010, _ => 0b1010 });
        var odd = new BedSet(0b0101_0101) & all;
        return layout switch
        {
            CrossLayout.OneStays => (few, all - few),
            CrossLayout.OtherStays => (all - few, few),
            _ => turned ? (all - odd, odd) : (odd, all - odd),
        };
    }

    /// <summary>Gets whether two crops stand in their own beds, so a cross can go on beside them.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="layout">The layout.</param>
    /// <param name="one">The beds of the first crop.</param>
    /// <param name="other">The beds of the second one.</param>
    public static bool Fits(PlanterKind kind, CrossLayout layout, BedSet one, BedSet other) =>
        Fits(kind, layout, false, one, other) || (layout == CrossLayout.ByTurns && Fits(kind, layout, true, one, other));

    private static bool Fits(PlanterKind kind, CrossLayout layout, bool turned, BedSet one, BedSet other)
    {
        var (ofOne, ofOther) = Of(kind, layout, turned);
        return (one - ofOne).None && (other - ofOther).None;
    }

    /// <summary>Picks the beds that give the most crosses with the seeds there are.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="layout">The layout.</param>
    /// <param name="one">The beds in which the first crop stands already.</param>
    /// <param name="other">The beds in which the second one stands.</param>
    /// <param name="free">The free beds.</param>
    /// <param name="seeds">How many seeds there are of each.</param>
    /// <param name="most">How many crosses are wanted at most.</param>
    /// <param name="temporary">Whether temporary seeds may be used.</param>
    public static CrossFill Fill(PlanterKind kind, CrossLayout layout, BedSet one, BedSet other, BedSet free, (int One, int Other) seeds, int most, bool temporary)
    {
        // The crop there's more of goes first, into a bed that may not cross. What stands already keeps its beds.
        var turned = (one | other).None ? seeds.Other > seeds.One : !Fits(kind, layout, false, one, other);
        var (ofOne, ofOther) = Of(kind, layout, turned);

        // This is asked for each time a plan is played, hundreds of thousands of times, so it counts with the bits themselves.
        var near = Near[At(kind)];
        var (left, left2, mine, mine2) = (seeds.One, seeds.Other, free.Bits & ofOne.Bits, free.Bits & ofOther.Bits);
        var (stands, stands2) = (one.Bits, other.Bits);
        int alone = 0, passing = 0, crosses = 0;
        while (crosses < most)
        {
            var bed = (left > 0 ? mine & near[stands2] : 0) | (left2 > 0 ? mine2 & near[stands] : 0);
            if (bed != 0)
            {
                bed &= -bed;
                crosses++;
            }
            else
            {
                // Nothing stands beside a free bed that it could cross with, so one of them begins.
                if (left == 0 || left2 == 0)
                {
                    break;
                }

                var (first, second) = turned ? (mine2, mine) : (mine, mine2);
                bed = first & near[second];
                bed = bed == 0 ? second & near[first] : bed;
                if (bed == 0)
                {
                    break;
                }

                bed &= -bed;
                if (temporary && most - crosses > 1 && ((bed & mine) == 0 ? left2 : left) > 1)
                {
                    passing |= bed;
                    (left, left2) = (bed & mine) == 0 ? (left, left2 - 1) : (left - 1, left2);
                    crosses++;
                }
                else
                {
                    alone |= bed;
                }
            }

            if ((bed & mine) == 0)
            {
                (stands2, mine2, left2) = (stands2 | bed, mine2 & ~bed, left2 - 1);
            }
            else
            {
                (stands, mine, left) = (stands | bed, mine & ~bed, left - 1);
            }
        }

        return new(new(stands & ~one.Bits), new(stands2 & ~other.Bits), new(alone), new(passing));
    }

    /// <summary>Gets the order in which the beds are planted, so that each of them has something beside it to cross with.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="one">The beds that get the first crop.</param>
    /// <param name="other">The beds that get the second one.</param>
    /// <param name="standing">The beds in which either of them stands already.</param>
    /// <param name="alone">The beds that begin, with nothing beside them to cross with.</param>
    /// <param name="temporary">The beds that get a temporary seed first.</param>
    public static IReadOnlyList<CrossTurnOfBed> Order(PlanterKind kind, BedSet one, BedSet other, (BedSet One, BedSet Other) standing, BedSet alone, BedSet temporary)
    {
        List<CrossTurnOfBed> order = [];
        List<int> again = [];
        var (left, stands) = (one | other, standing);
        while (!left.None)
        {
            var can = left & ((one & Beside(kind, stands.Other)) | (other & Beside(kind, stands.One)));
            var passes = can.None && !(left & temporary).None;
            var bed = (!can.None ? can : passes ? left & temporary : !(left & alone).None ? left & alone : left).Lowest();
            left -= bed;
            stands = (stands.One | (bed & one), stands.Other | (bed & other));
            var number = bed.Numbers.First();
            order.Add(new(number, Temporary: passes));
            if (passes)
            {
                again.Add(number);
            }
        }

        order.AddRange(again.Select(b => new CrossTurnOfBed(b, Again: true)));
        return order;
    }

    private static int At(PlanterKind kind) => kind switch { PlanterKind.Round => 0, PlanterKind.Oblong => 1, _ => 2 };

    private static int[] Touching(PlanterKind kind) =>
        [.. Enumerable.Range(0, 1 << Garden.BedsIn(kind)).Select(bits => new BedSet(bits).Numbers.Aggregate(0, (near, bed) => near | BedSet.Of(Garden.Beside(kind, bed)).Bits))];
}
