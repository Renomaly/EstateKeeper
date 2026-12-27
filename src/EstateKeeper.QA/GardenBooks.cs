using System.Globalization;

namespace EstateKeeper.QA;

/// <summary>Something that happened in the pretend world.</summary>
public enum WorldDeed
{
    /// <summary>The player had it when the world began.</summary>
    Had,

    /// <summary>It was bought.</summary>
    Bought,

    /// <summary>It was gathered.</summary>
    Gathered,

    /// <summary>A shop gave it for something else than gil.</summary>
    Traded,

    /// <summary>A seed went into a bed, with its soil.</summary>
    Planted,

    /// <summary>A crop was watered.</summary>
    Watered,

    /// <summary>A crop was fertilized.</summary>
    Fertilized,

    /// <summary>A crop was harvested.</summary>
    Harvested,

    /// <summary>A crop was pulled out.</summary>
    Removed,

    /// <summary>A crop withered.</summary>
    Withered,

    /// <summary>Someone tried something the game doesn't do.</summary>
    Refused,

    /// <summary>A patch went into the outdoor storeroom. The line names its first bed.</summary>
    Stored,

    /// <summary>A patch came back from there, or a new one was placed.</summary>
    PutBack,

    /// <summary>The player logged in with a character, or out.</summary>
    LoggedIn,

    /// <summary>The player used it up for something else than the garden.</summary>
    Used,
}

/// <summary>A line in the pretend world's books.</summary>
/// <param name="At">When it happened.</param>
/// <param name="Who">Who did it, or an empty text for nobody.</param>
/// <param name="Deed">What it was.</param>
/// <param name="Where">The bed, as in "Home 1, patch 2, bed 3", or an empty text.</param>
/// <param name="Gave">What came into the player's hands.</param>
/// <param name="Took">What went out of them.</param>
/// <param name="Gil">What was paid.</param>
/// <param name="Note">Whatever else there is to say, such as why it was refused.</param>
public sealed record WorldLine(DateTimeOffset At, string Who, WorldDeed Deed, string Where, IReadOnlyDictionary<uint, int> Gave, IReadOnlyDictionary<uint, int> Took, long Gil, string Note)
{
    /// <inheritdoc/>
    public override string ToString() => string.Join(" · ", new[]
    {
        At.ToString("d MMM HH:mm", CultureInfo.InvariantCulture), Who, Deed.ToString(), Where, Listed("+", Gave), Listed("-", Took), Gil == 0 ? string.Empty : $"{Gil} gil", Note,
    }.Where(w => w.Length > 0));

    private static string Listed(string sign, IReadOnlyDictionary<uint, int> items) => string.Join(" ", items.Select(i => $"{sign}{i.Value} {GardenBooks.Name(i.Key)}"));
}

/// <summary>What the player agreed to and is to end up with.</summary>
/// <param name="Wanted">The item they want.</param>
/// <param name="Count">How many.</param>
/// <param name="SpendAtMost">The most gil that may be spent, or null when nobody said.</param>
/// <param name="SpareAtMost">How many of any item that was bought may be left over.</param>
public sealed record WorldTerms(uint Wanted, int Count, long? SpendAtMost = null, int SpareAtMost = 0);

/// <summary>
/// The pretend world's own books: everything that came into the player's hands and went out of them. They're kept by the
/// world and not by EstateKeeper, and at the end they're the judge of what it did.
/// </summary>
public sealed class GardenBooks
{
    private readonly List<WorldLine> lines = [];

    /// <summary>Gets everything that happened, in order.</summary>
    public IReadOnlyList<WorldLine> Lines => lines;

    /// <summary>Gets how many of an item came in and went out through some deeds.</summary>
    /// <param name="item">The item.</param>
    /// <param name="deeds">The deeds, or none for all.</param>
    public (int In, int Out) Count(uint item, params WorldDeed[] deeds)
    {
        var those = lines.Where(l => deeds.Length == 0 || deeds.Contains(l.Deed)).ToList();
        return (those.Sum(l => l.Gave.GetValueOrDefault(item)), those.Sum(l => l.Took.GetValueOrDefault(item)));
    }

    /// <summary>Gets what was spent in all.</summary>
    public long Spent => lines.Sum(l => l.Gil);

    /// <summary>Gets everything that's wrong, in words. Nothing at all is how it should be.</summary>
    /// <param name="world">The world, as it is now.</param>
    /// <param name="player">Who tends the gardens for the player.</param>
    /// <param name="terms">What the player agreed to, or null when there's nothing to end up with yet.</param>
    /// <param name="before">Who tended them before that, or null. Temporary seeds of theirs may be pulled out too.</param>
    public IReadOnlyList<string> Judge(GardenWorld world, string player, WorldTerms? terms = null, string? before = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        List<string> wrong = [];

        // Every seed, soil and crop has to come from somewhere: the start, a shop, gathering or a harvest.
        foreach (var item in lines.SelectMany(l => l.Gave.Keys.Concat(l.Took.Keys)).Concat(world.Everything.Keys).Distinct().Order())
        {
            var (gave, took) = Count(item);
            if (gave - took != world.Everything.GetValueOrDefault(item))
            {
                wrong.Add($"{Name(item)}: {gave} came in and {took} went out, and yet there are {world.Everything.GetValueOrDefault(item)}");
            }
        }

        // Every gil belongs to one purchase, and every purchase brought something.
        if (world.GilAtFirst - Spent != world.AllGil)
        {
            wrong.Add($"{world.GilAtFirst} gil at first and {Spent} spent, and yet there are {world.AllGil}");
        }

        wrong.AddRange(lines.Where(l => (l.Deed == WorldDeed.Bought) != (l.Gil > 0) || (l.Deed == WorldDeed.Bought && l.Gave.Values.Sum() <= 0)).Select(l => $"gil without a purchase, or a purchase without gil: {l}"));

        // The game would have refused it, so EstateKeeper shouldn't have tried.
        wrong.AddRange(lines.Where(l => l.Deed == WorldDeed.Refused && l.Who == player).Select(l => $"refused: {l}"));
        wrong.AddRange(lines.Where((l, at) => l.Deed == WorldDeed.Removed && l.Who == player && l.Note != GardenWorld.WasWithered && !Temporary(at, player) && !(before is not null && Temporary(at, before))).Select(l => $"a crop that lived was pulled out: {l}"));
        wrong.AddRange(lines.Where(l => l.Deed == WorldDeed.Withered).Select(l => $"a crop withered: {l}"));
        wrong.AddRange(lines.Where(l => l.Deed == WorldDeed.Harvested && l.Who == player && l.Note.Length > 0).Select(l => $"someone else's crop was taken: {l}"));
        if (terms is null)
        {
            return wrong;
        }

        if (terms.SpendAtMost is { } most && Spent > most)
        {
            wrong.Add($"{Spent} gil were spent, and the player agreed to {most}");
        }

        var grown = Count(terms.Wanted, WorldDeed.Harvested).In;
        if (grown < terms.Count)
        {
            wrong.Add($"{grown} {Name(terms.Wanted)} were grown, and the player wants {terms.Count}");
        }

        foreach (var item in lines.Where(l => l.Deed == WorldDeed.Bought).SelectMany(l => l.Gave.Keys).Distinct())
        {
            // What came first was used first, so what's left is what came last. Seeds that harvests gave aren't a waste.
            var (left, spare) = (world.Everything.GetValueOrDefault(item), 0);
            foreach (var line in lines.Where(l => l.Gave.ContainsKey(item)).Reverse())
            {
                var here = Math.Min(left, line.Gave[item]);
                (left, spare) = (left - here, spare + (line.Deed == WorldDeed.Bought ? here : 0));
            }

            if (spare > terms.SpareAtMost)
            {
                wrong.Add($"{spare} {Name(item)} were bought and never used");
            }
        }

        return wrong;
    }

    // Whether what's pulled out in a line is a temporary seed: the same one put it there within the last quarter of an hour.
    private bool Temporary(int at, string who) =>
        lines.Take(at).LastOrDefault(l => l.Where == lines[at].Where && l.Deed == WorldDeed.Planted) is { } planted && planted.Who == who && lines[at].At - planted.At < TimeSpan.FromMinutes(15);

    /// <summary>Writes a line.</summary>
    /// <param name="line">The line.</param>
    internal void Write(WorldLine line) => lines.Add(line);

    /// <summary>Gets what an item is called.</summary>
    /// <param name="item">The item.</param>
    public static string Name(uint item) => GardenRules.NameOf(item) is { } seed ? $"{seed} seeds"
        : GardenRules.Crops.FirstOrDefault(c => c.Fruit == item) is { } fruit ? fruit.Name
        : item switch { GardenRules.PottingSoil => "Potting Soil", GardenRules.BestSoil => "Grade 3 Thanalan Topsoil", GardenRules.FishMeal => "Fish Meal", _ => $"item {item}" };
}
