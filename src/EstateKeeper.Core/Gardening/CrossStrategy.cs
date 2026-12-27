using System.Globalization;
using System.Runtime.CompilerServices;

namespace EstateKeeper.Core.Gardening;

/// <summary>How often a cross gives a crop, from 0 to 1.</summary>
/// <param name="pair">The two crops.</param>
/// <param name="soil">The soil item they're planted in.</param>
/// <param name="gives">The crop.</param>
public delegate double CrossOdds(CrossPair pair, uint soil, int gives);

/// <summary>How a patch is planted again whose two crops are planted by turns. Saved as a number: never renumber them.</summary>
public enum CrossPace
{
    /// <summary>All of it is harvested first, so the bed that's planted first has no partner.</summary>
    Whole = 0,

    /// <summary>Once both crops are ripe: half of the beds, and then the other half. So every bed has a ripe partner.</summary>
    Halves = 1,

    /// <summary>Each crop as soon as it's ripe, beside the other one. So the quicker one never waits for the slower one.</summary>
    Each = 2,
}

/// <summary>How a strategy crosses one crop. Saved.</summary>
public sealed class CrossRule
{
    /// <summary>Gets or sets the first of the two crops. It goes into the bed that's planted first, so it's better the cheaper one.</summary>
    public int One { get; set; }

    /// <summary>Gets or sets the second one.</summary>
    public int Other { get; set; }

    /// <summary>Gets or sets what a cross of them can give.</summary>
    public List<int> Gives { get; set; } = [];

    /// <summary>Gets or sets the soil item to cross them in.</summary>
    public uint Soil { get; set; } = Soils.Best.Item;

    /// <summary>Gets or sets how they share a patch.</summary>
    public CrossLayout Layout { get; set; }

    /// <summary>Gets or sets a value indicating whether a temporary seed gives the first bed a partner, so that every bed can cross.</summary>
    public bool Temporary { get; set; }

    /// <summary>Gets or sets how a patch is planted again when both crops are harvested each time (<see cref="CrossLayout.ByTurns"/>).</summary>
    public CrossPace Pace { get; set; }

    /// <summary>Gets the two crops with what they can give.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public CrossPair Pair => new(One, Other, Gives);

    /// <summary>Gets the crop that stays in its beds, or 0 when both are harvested each time.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Stays => Layout switch { CrossLayout.OneStays => One, CrossLayout.OtherStays => Other, _ => 0 };

    /// <summary>Gets a rule for a pair, with everything else as it is by itself.</summary>
    /// <param name="pair">The pair.</param>
    public static CrossRule Of(CrossPair pair)
    {
        ArgumentNullException.ThrowIfNull(pair);
        return new() { One = pair.One, Other = pair.Other, Gives = [.. pair.Gives] };
    }

    /// <summary>Gets the same rule once more, to change something about it.</summary>
    public CrossRule Copy() => new() { One = One, Other = Other, Gives = Gives, Soil = Soil, Layout = Layout, Temporary = Temporary, Pace = Pace };

    /// <summary>Gets a value indicating whether it crosses the same two crops, whatever their order.</summary>
    /// <param name="one">The one crop.</param>
    /// <param name="other">The other one.</param>
    public bool Crosses(int one, int other) => (one, other) == (One, Other) || (one, other) == (Other, One);
}

/// <summary>
/// How a plan gets to what the player wants: which crops it crosses and how, in which gardens, and what it buys for it.
/// "The underlying planner should be designed to support custom strategies from the beginning" (Renomaly, 2026-12-26), so
/// dates, costs, supplies and work in the garden all follow from this record, whoever made it. Saved.
/// </summary>
public sealed class CrossStrategy
{
    /// <summary>Gets or sets its name, or an empty text for one of the planner's.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the player made it. EstateKeeper never changes such a strategy by itself, and only suggests changes to it.</summary>
    public bool Custom { get; set; }

    /// <summary>Gets or sets how each crop on the way is crossed. The seeds of all others are bought or gathered.</summary>
    public Dictionary<int, CrossRule> Crosses { get; set; } = [];

    /// <summary>Gets or sets how many seeds it buys to start with, of the crops it also crosses.</summary>
    public Dictionary<int, int> Starts { get; set; } = [];

    /// <summary>Gets or sets how many of what's wanted it buys, and doesn't grow.</summary>
    public int BuysLast { get; set; }

    /// <summary>Gets or sets the soil item in which the wanted crops grow.</summary>
    public uint LastSoil { get; set; } = Soils.Potting;

    /// <summary>Gets or sets how its crops are fertilised.</summary>
    public CrossFeeding Feeds { get; set; }

    /// <summary>
    /// Gets or sets how many plants of the wanted crop a plan that keeps growing has on the way at a time: as seeds, as crosses that
    /// are likely to give them, and in the ground. With fewer than that it crosses more of them.
    /// </summary>
    public int Ahead { get; set; }

    /// <summary>Gets or sets how many of its patches grow nothing but the wanted crop when it keeps growing. They're the smallest ones: a cross needs neighbours.</summary>
    public int Fields { get; set; }

    /// <summary>Gets or sets the gardens it uses, or none for every one it may.</summary>
    public List<Guid> Homes { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether it plants beside crops of the player's own that grow in its patches already and
    /// fit one of its crosses. Otherwise it waits for their harvest, which is sometimes better: all beds begin together then.
    /// </summary>
    public bool Adopts { get; set; } = true;

    /// <summary>Gets everything that makes it different from another one, as a text.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key
    {
        get
        {
            // A search asks for it thousands of times, so nothing but the text itself is made here.
            DefaultInterpolatedStringHandler text = new(0, 0, CultureInfo.InvariantCulture, stackalloc char[256]);
            Span<int> crops = stackalloc int[Math.Max(Crosses.Count, Starts.Count)];
            var count = 0;
            foreach (var (crop, _) in Crosses)
            {
                crops[count++] = crop;
            }

            crops[..count].Sort();
            foreach (var crop in crops[..count])
            {
                var rule = Crosses[crop];
                text.AppendLiteral(crop == crops[0] ? string.Empty : " ");
                text.AppendFormatted(crop);
                text.AppendLiteral(":");
                text.AppendFormatted(rule.One);
                text.AppendLiteral("+");
                text.AppendFormatted(rule.Other);
                text.AppendLiteral("/");
                text.AppendFormatted(rule.Soil);
                text.AppendLiteral("/");
                text.AppendFormatted((int)rule.Layout);
                text.AppendLiteral(rule.Temporary ? "t" : string.Empty);
                text.AppendLiteral((rule.Layout == CrossLayout.ByTurns ? rule.Pace : CrossPace.Whole) switch { CrossPace.Halves => "h", CrossPace.Each => "e", _ => string.Empty });
            }

            text.AppendLiteral("|");
            count = 0;
            foreach (var (crop, starts) in Starts)
            {
                if (starts > 0)
                {
                    crops[count++] = crop;
                }
            }

            crops[..count].Sort();
            foreach (var crop in crops[..count])
            {
                text.AppendLiteral(crop == crops[0] ? string.Empty : " ");
                text.AppendFormatted(crop);
                text.AppendLiteral("x");
                text.AppendFormatted(Starts[crop]);
            }

            text.AppendLiteral("|");
            text.AppendFormatted(BuysLast);
            text.AppendLiteral("|");
            text.AppendFormatted(LastSoil);
            text.AppendLiteral("|");
            text.AppendLiteral(Homes.Count == 0 ? string.Empty : string.Join(" ", Homes.Order().Select(h => h.ToString("N"))));
            text.AppendLiteral(Adopts ? string.Empty : "|w");
            if (Feeds != CrossFeeding.None)
            {
                text.AppendLiteral("|f");
                text.AppendFormatted((int)Feeds);
            }

            if (Ahead > 0)
            {
                text.AppendLiteral("|");
                text.AppendFormatted(Ahead);
                text.AppendLiteral("/");
                text.AppendFormatted(Fields);
            }

            return text.ToStringAndClear();
        }
    }

    /// <summary>Gets a strategy that crosses these pairs, with everything else as it is by itself.</summary>
    /// <param name="route">Which two crops are crossed for each crop.</param>
    public static CrossStrategy Of(IEnumerable<KeyValuePair<int, CrossPair>> route)
    {
        ArgumentNullException.ThrowIfNull(route);
        return new() { Crosses = route.ToDictionary(r => r.Key, r => CrossRule.Of(r.Value)) };
    }

    /// <summary>It may use more gardens. One that uses all it may needn't be told.</summary>
    /// <param name="homes">The gardens.</param>
    public void AlsoIn(IEnumerable<Guid> homes) => Homes = Homes.Count == 0 ? Homes : [.. Homes.Union(homes)];

    /// <summary>Gets the same strategy once more, to change something about it.</summary>
    public CrossStrategy Copy() => new()
    {
        Name = Name,
        Custom = Custom,
        Crosses = Crosses.ToDictionary(c => c.Key, c => c.Value.Copy()),
        Starts = new(Starts),
        BuysLast = BuysLast,
        LastSoil = LastSoil,
        Feeds = Feeds,
        Ahead = Ahead,
        Fields = Fields,
        Homes = [.. Homes],
        Adopts = Adopts,
    };
}
