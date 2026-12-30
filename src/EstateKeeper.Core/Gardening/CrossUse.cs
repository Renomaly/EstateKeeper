using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// A plan the player uses to grow crossbred seeds, or the crops from them. How it gets there is its strategy. What's planted
/// next is worked out again after every harvest (<see cref="CrossCourse"/>), and Tend the garden plants it. Saved.
/// </summary>
public sealed class CrossUse
{
    /// <summary>Gets or sets its id. Its shopping list names it.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the crop that's wanted.</summary>
    public int Target { get; set; }

    /// <summary>Gets or sets how many are wanted.</summary>
    public int Wanted { get; set; }

    /// <summary>Gets or sets a value indicating whether the crops themselves are wanted, and not only their seeds.</summary>
    public bool Crops { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it has no end and keeps growing until the player finishes it
    /// (<see cref="CrossAim.Keeps"/>). What it plants and buys is known for a week ahead then.
    /// </summary>
    public bool Keeps { get; set; }

    /// <summary>Gets or sets a value indicating whether the crops of a plan that keeps growing also go in the flowerpots of its homes.</summary>
    public bool Pots { get; set; }

    /// <summary>Gets or sets how many of what it's for the player has when a plan that keeps growing pauses by itself, or 0 when it never does.</summary>
    public int Enough { get; set; }

    /// <summary>Gets or sets a value indicating whether they have that many now. It goes on once there are fewer.</summary>
    public bool Full { get; set; }

    /// <summary>Gets or sets a value indicating whether the player finishes it: nothing new is planted or bought, and it's completed once everything has been harvested.</summary>
    public bool Ends { get; set; }

    /// <summary>Gets or sets until when it's known what a plan that keeps growing plants, and what that takes.</summary>
    public DateTimeOffset? Until { get; set; }

    /// <summary>Gets or sets how many a week it's likely to give from here on, when it keeps growing.</summary>
    public double Weekly { get; set; }

    /// <summary>Gets or sets the month whose spending counts, when it keeps growing, or null.</summary>
    public CrossMonth? Month { get; set; }

    /// <summary>Gets from when on what was planted and bought counts towards what it spends.</summary>
    [JsonIgnore]
    public DateTimeOffset CountsFrom => Month?.From ?? StartedAt;

    /// <summary>Gets or sets which way the player chose.</summary>
    public CrossWayKind Way { get; set; }

    /// <summary>Gets or sets how the player has it fertilise its crops (<see cref="CrossAsking.Feeds"/>). What it does now is in its strategy.</summary>
    public CrossFeeding Feeds { get; set; }

    /// <summary>The player chooses how it fertilises. Its dates and costs follow from there.</summary>
    /// <param name="feeds">How it fertilises.</param>
    public void Feed(CrossFeeding feeds)
    {
        Refed |= Strategy.Feeds != feeds;
        (Feeds, Strategy.Feeds) = (feeds, feeds);
    }

    /// <summary>Gets or sets a value indicating whether its seeds and soils are gathered where that's possible, and not bought.</summary>
    public bool Gathers { get; set; }

    /// <summary>Gets or sets a value indicating whether another plugin gathers them, one stage at a time, and not the player themselves.</summary>
    public bool GathersForMe { get; set; }

    /// <summary>Gets or sets how much had been planted for it when gathering for its next stage ended early, or null when that didn't happen.</summary>
    public int? GatherOver { get; set; }

    /// <summary>Gets a value indicating whether gathering for its next stage ended early. The stage after that begins anew.</summary>
    [JsonIgnore]
    public bool FellShort => GathersForMe && GatherOver == Planted;

    /// <summary>
    /// Gets a value indicating whether what its next stage lacks is gathered. After gathering ended early the rest is on its
    /// shopping list: "What's still missing when you stop is bought at the next trip, if the plan may buy" (specification
    /// approved by Renomaly, 2026-12-26).
    /// </summary>
    [JsonIgnore]
    public bool GathersNext => Gathers && !FellShort;

    /// <summary>Gathering for its next stage ended early, or begins again.</summary>
    /// <param name="over">Whether it ended.</param>
    public void EndGathering(bool over) => GatherOver = over ? Planted : null;

    private int Planted => Plantings.Count(p => p.PlantedAt is not null);

    /// <summary>Gets or sets a value indicating whether Shopping buys its supplies for the player, trip by trip. Otherwise it only keeps the list.</summary>
    public bool Shops { get; set; }

    /// <summary>Gets or sets what was bought for it on shopping trips.</summary>
    public List<CrossTrip> Trips { get; set; } = [];

    /// <summary>Gets or sets when the player started to use it.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Gets or sets how it gets there.</summary>
    public CrossStrategy Strategy { get; set; } = new();

    /// <summary>Gets or sets what a day less was worth when it was chosen, in gil. Later choices are weighed in the same way.</summary>
    public double DayWorth { get; set; } = CrossWays.VisitWorth;

    /// <summary>Gets or sets how many of its seeds, soils and crops the player had when it started. Those don't count towards what they spend.</summary>
    public Dictionary<uint, int> Had { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the player paused it: its crops are still watered and harvested, and nothing new is planted.</summary>
    public bool Paused { get; set; }

    /// <summary>Gets or sets a value indicating whether its beds stay empty while it's paused. Otherwise the player's other plans use them until it goes on.</summary>
    public bool KeepsBeds { get; set; }

    /// <summary>
    /// Gets or sets the character who started it, or 0 while nobody knows. Its supplies are in that character's bags, so on
    /// the player's other ones it's shown but not worked on (specification approved by Renomaly, 2026-12-26).
    /// </summary>
    public ulong Character { get; set; }

    /// <summary>Gets or sets a value indicating whether the player is there with another character, so that its beds and supplies are left alone.</summary>
    [JsonIgnore]
    public bool Away { get; set; }

    /// <summary>Gets a value indicating whether nothing is planted for it now.</summary>
    [JsonIgnore]
    public bool Rests => Idle || Away;

    /// <summary>Gets a value indicating whether nothing is planted for it, whoever is there: the player paused it, or it paused by itself, or it's being finished.</summary>
    [JsonIgnore]
    public bool Idle => Paused || Full || Ends;

    /// <summary>Gets or sets what it may do by itself, or null until it's known how the plan is likely to go.</summary>
    public CrossLimits? Limits { get; set; }

    /// <summary>The player lets it grow in one more garden.</summary>
    /// <param name="home">The garden's home.</param>
    public void AlsoIn(Guid home)
    {
        Strategy.AlsoIn([home]);
        if (Limits is { } limits && !limits.Homes.Contains(home))
        {
            limits.Homes = [.. limits.Homes, home];
        }

        CrossLimits.Recheck(this);
    }

    /// <summary>Gets or sets a change that waits for the player's OK, or null. Until then its crops are watered and harvested, and nothing new is planted.</summary>
    public CrossAsked? Asks { get; set; }

    /// <summary>Gets whether a crop in a bed is one that it planted, and hasn't been harvested as far as anyone knows, or was on the last visit.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    /// <param name="bed">The bed's number.</param>
    /// <param name="crop">The crop.</param>
    public bool Grew(Guid home, int patch, int bed, int crop) => Plantings.LastOrDefault(p => p.PlantedAt is not null && p.IsIn(home, patch) && p.Beds.Contains(bed))?.Crop == crop;

    /// <summary>Gets or sets a value indicating whether the player set something right in its beds or harvests, so that it's worked out again from there (<see cref="GardenCorrections"/>).</summary>
    public bool Corrected { get; set; }

    /// <summary>Gets or sets a value indicating whether the player has it fertilise otherwise, so that its dates and costs are worked out again. What it plants where stays.</summary>
    public bool Refed { get; set; }

    /// <summary>Gets a value indicating whether the player changed something about it that it has yet to go by.</summary>
    [JsonIgnore]
    public bool Changed => (Corrected || Refed) && DoneAt is null && !Away;

    /// <summary>Gets or sets the ways on from here that the player can choose from, or null when there's nothing to choose.</summary>
    public CrossFork? Fork { get; set; }

    /// <summary>Gets or sets from when on the harvests of a cross count, for those the player chose to repeat although they kept failing.</summary>
    public List<CrossAgain> Again { get; set; } = [];

    /// <summary>Gets or sets what the last harvest changed, or null.</summary>
    public CrossNews? News { get; set; }

    /// <summary>Gets or sets when it was likely to be done at the earliest and at the latest, as it was last worked out.</summary>
    public DateTimeOffset? Early { get; set; }

    /// <summary>Gets or sets the latest of the two.</summary>
    public DateTimeOffset? Late { get; set; }

    /// <summary>Gets or sets what it's likely to cost in all, with what was spent already, as it was last worked out.</summary>
    public long? Costs { get; set; }

    /// <summary>
    /// Gets or sets what the seeds of its own crosses cost when it was last weighed whether to buy some of them instead.
    /// Once they're a good deal cheaper that's weighed again (<see cref="Cheaper"/>).
    /// </summary>
    public Dictionary<int, long> Weighed { get; set; } = [];

    /// <summary>Gets or sets how many of the wanted crops have been harvested, when it's the crops the player wants.</summary>
    public int Grown { get; set; }

    /// <summary>Gets or sets how many of the wanted crops the player got in another way and counts towards it.</summary>
    public int Counted { get; set; }

    /// <summary>Gets or sets how many such crops they don't count towards it, so that they aren't asked again.</summary>
    public int NotCounted { get; set; }

    /// <summary>Gets or sets when the player had what they wanted, or null until then.</summary>
    public DateTimeOffset? DoneAt { get; set; }

    /// <summary>Gets or sets everything it planted, in order, and then what it's likely to plant next.</summary>
    public List<CrossPlanting> Plantings { get; set; } = [];

    /// <summary>Gets how many of the wanted crops there are towards it: those it grew, and others the player counts.</summary>
    [JsonIgnore]
    public int Ready => Grown + Counted;

    /// <summary>Gets whether the seeds of one of its own crosses cost so much less than when they were last weighed that buying them may be better now.</summary>
    /// <param name="then">What they cost then.</param>
    /// <param name="now">What they cost now, or null when nobody sells them.</param>
    public static bool Cheaper(long then, long? now) => now is { } gil && gil * 3 < then * 2;

    /// <summary>Gets what it's for.</summary>
    [JsonIgnore]
    public CrossAim Aim => new(Target, Wanted, Crops) { Keeps = Keeps };
}

/// <summary>One crop of a plan in some beds of a patch, planted on one visit. Saved.</summary>
public sealed class CrossPlanting
{
    /// <summary>Gets or sets its step, from 1. Patches that are planted one beside the other share it, and so do the two crops of a cross.</summary>
    public int Step { get; set; }

    /// <summary>Gets or sets the home the patch is at.</summary>
    public Guid Home { get; set; }

    /// <summary>Gets or sets the patch's number there.</summary>
    public int Patch { get; set; } = 1;

    /// <summary>Gets or sets the crop.</summary>
    public int Crop { get; set; }

    /// <summary>Gets or sets the crop beside it that it's crossed with, or 0 when it's the wanted crop itself.</summary>
    public int Beside { get; set; }

    /// <summary>Gets or sets the crop whose seeds the plan wants from it, or the wanted crop.</summary>
    public int Gives { get; set; }

    /// <summary>Gets or sets the soil item of its beds. Those in <see cref="Alone"/> get the plain one.</summary>
    public uint Soil { get; set; }

    /// <summary>Gets or sets its beds.</summary>
    public List<int> Beds { get; set; } = [];

    /// <summary>Gets or sets those of them with nothing beside them yet to cross with.</summary>
    public List<int> Alone { get; set; } = [];

    /// <summary>Gets or sets those that get a temporary seed first, which is pulled out again once their neighbours stand.</summary>
    public List<int> Temporary { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether it stays in its beds when it's ripe, for the crops that are planted beside it.</summary>
    public bool Stays { get; set; }

    /// <summary>
    /// Gets or sets which planting of its patch it is in its step, from 0. A patch that's planted in halves has two of them:
    /// the second half is harvested once the first one is planted again.
    /// </summary>
    public int Half { get; set; }

    /// <summary>Gets or sets how its patch is planted again. Unless that's all at once, each of the two crops has a harvest of its own.</summary>
    public CrossPace Pace { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it grew there before the plan, which only crosses beside it. Its seeds and soil
    /// were none of the plan's, and neither is what it gives.
    /// </summary>
    public bool Adopted { get; set; }

    /// <summary>Gets or sets a value indicating whether its seeds come from the plan's own crosses, and aren't bought or gathered.</summary>
    public bool Crossed { get; set; }

    /// <summary>Gets or sets when it's to be planted. Until then the patch waits for something: other crops in it, or the seeds of another harvest.</summary>
    public DateTimeOffset From { get; set; }

    /// <summary>Gets or sets when it's likely to be harvested.</summary>
    public DateTimeOffset To { get; set; }

    /// <summary>Gets or sets how many of what the plan wants it's likely to give.</summary>
    public double Likely { get; set; }

    /// <summary>Gets or sets how many Fish Meals each of its beds is likely to get until then.</summary>
    public int Meals { get; set; }

    /// <summary>Gets or sets how many each of its beds has got.</summary>
    public Dictionary<int, int> Fed { get; set; } = [];

    /// <summary>Gets or sets when the first bed of that visit was planted, or null while none has been.</summary>
    public DateTimeOffset? PlantedAt { get; set; }

    /// <summary>Gets or sets when the first of its crops can have been planted, when the player corrected that, or null when it's the same.</summary>
    public DateTimeOffset? Since { get; set; }

    /// <summary>Gets or sets when nothing of it was left in the patch, or null until then.</summary>
    public DateTimeOffset? HarvestedAt { get; set; }

    /// <summary>Gets or sets how many of what the plan wants it gave, or null when nobody saw that.</summary>
    public int? Got { get; set; }

    /// <summary>Gets or sets how many of the wanted crops some of its beds gave while others still grow: one that got its seed later is ripe later.</summary>
    public int SoFar { get; set; }

    /// <summary>Gets or sets how many of its beds could cross, as it was seen at the harvest.</summary>
    public int Tried { get; set; }

    /// <summary>Gets or sets how many of its beds nobody saw harvested, when it's the wanted crop itself. They count with what they usually give.</summary>
    public int Unseen { get; set; }

    /// <summary>Gets how many of the wanted crops count towards the plan: all of them once it's harvested, and until then those of the beds that were ripe before the others.</summary>
    [JsonIgnore]
    public int Counts => !Grows ? 0 : HarvestedAt is null ? SoFar : (Got ?? 0) + (Unseen * (Gardening.Crops.Find(Crop)?.YieldIn(Soil) ?? 1));

    /// <summary>Gets a value indicating whether the wanted crop itself grows there, and nothing is crossed.</summary>
    [JsonIgnore]
    public bool Grows => Beside == 0;

    /// <summary>Gets how many of what the plan wants it gives at most. A bed with nothing beside it is never crossed.</summary>
    [JsonIgnore]
    public int UpTo => Grows ? Beds.Count * (Gardening.Crops.Find(Crop)?.YieldIn(Soil) ?? 1) : Beds.Count - Alone.Count;

    /// <summary>Gets the soil of one of its beds.</summary>
    /// <param name="bed">The bed's number.</param>
    public uint SoilOf(int bed) => Alone.Contains(bed) ? Soils.Potting : Soil;

    /// <summary>Gets the same crop in only some of its beds.</summary>
    /// <param name="beds">Their numbers.</param>
    internal CrossPlanting In(IReadOnlyCollection<int> beds)
    {
        var part = (CrossPlanting)MemberwiseClone();
        (part.Beds, part.Alone, part.Temporary) = ([.. Beds.Where(beds.Contains)], [.. Alone.Where(beds.Contains)], [.. Temporary.Where(beds.Contains)]);
        return part;
    }

    /// <summary>Gets a value indicating whether it's the same patch as that of another one.</summary>
    internal bool IsIn(Guid home, int patch) => Home == home && Patch == patch;
}

/// <summary>All that a plan plants in a patch on one visit: one crop, or the two of a cross.</summary>
/// <param name="Parts">The crops.</param>
public sealed record CrossSowing(IReadOnlyList<CrossPlanting> Parts)
{
    /// <summary>Gets its step, from 1.</summary>
    public int Step => Parts[0].Step;

    /// <summary>Gets the home the patch is at.</summary>
    public Guid Home => Parts[0].Home;

    /// <summary>Gets the patch's number there.</summary>
    public int Patch => Parts[0].Patch;

    /// <summary>Gets the crop the plan wants from it.</summary>
    public int Gives => Parts[0].Gives;

    /// <summary>Gets a value indicating whether the wanted crop itself grows there.</summary>
    public bool Grows => Parts[0].Grows;

    /// <summary>Gets the two crops that are crossed, or the one that grows twice.</summary>
    public (int One, int Other) Pair => (Parts[0].Crop, Parts[0].Beside == 0 ? Parts[0].Crop : Parts[0].Beside);

    /// <summary>Gets when it's to be planted.</summary>
    public DateTimeOffset From => Parts[0].From;

    /// <summary>Gets whether another one is of the same cross, or the same crop, in the same patch. A sowing is of its own.</summary>
    /// <param name="other">The other one.</param>
    public bool IsBeside(CrossSowing other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return (Home, Patch, Gives) == (other.Home, other.Patch, other.Gives) && (Pair == other.Pair || Pair == (other.Pair.Other, other.Pair.One));
    }

    /// <summary>Gets when it was, or null.</summary>
    public DateTimeOffset? PlantedAt => Parts[0].PlantedAt;

    /// <summary>Gets when it's harvested. What stays for the next crosses doesn't count, unless nothing else is planted with it.</summary>
    public DateTimeOffset To => Passing.Max(p => p.To);

    /// <summary>Gets when that was, or null while some of it still stands.</summary>
    public DateTimeOffset? HarvestedAt => Passing.All(p => p.HarvestedAt is not null) ? Passing.Max(p => p.HarvestedAt) : null;

    /// <summary>Gets how many of what the plan wants it's likely to give.</summary>
    public double Likely => Parts.Sum(p => p.Likely);

    /// <summary>Gets how many it gives at most.</summary>
    public int UpTo => Parts.Sum(p => p.UpTo);

    /// <summary>Gets how many it gave, or null when nobody saw that.</summary>
    public int? Got => Passing.All(p => p.Got is null) ? null : Parts.Sum(p => p.Got ?? 0);

    /// <summary>Gets how many beds it plants.</summary>
    public int Beds => Parts.Sum(p => p.Beds.Count);

    /// <summary>Gets the crops that are harvested once they're ripe, without those that stay.</summary>
    internal IReadOnlyList<CrossPlanting> Passing => [.. Parts.Where(p => !p.Stays || Parts.All(o => o.Stays))];

    /// <summary>Gets the crop of a bed, or null for one it doesn't plant.</summary>
    /// <param name="bed">The bed's number, from 1.</param>
    public Crop? CropOf(int bed) => Gardening.Crops.Find(PartOf(bed)?.Crop ?? 0);

    /// <summary>Gets the soil of a bed, or 0 for one it doesn't plant.</summary>
    /// <param name="bed">The bed's number, from 1.</param>
    public uint SoilOf(int bed) => PartOf(bed)?.SoilOf(bed) ?? 0;

    /// <summary>Gets a value indicating whether a bed gets a temporary seed first.</summary>
    /// <param name="bed">The bed's number, from 1.</param>
    public bool Temporary(int bed) => PartOf(bed)?.Temporary.Contains(bed) == true;

    /// <summary>Gets the order in which its beds are planted, so that each has something beside it to cross with.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="standing">The crops of the plan that stand there already.</param>
    /// <param name="beds">The beds that are still to be planted, or null for all of them.</param>
    /// <param name="temporary">Whether temporary seeds are used where it's planned.</param>
    public IReadOnlyList<CrossTurnOfBed> Order(PlanterKind kind, Func<int, int>? standing = null, IReadOnlyCollection<int>? beds = null, bool temporary = true)
    {
        var (one, other) = Pair;
        BedSet Set(Func<CrossPlanting, IEnumerable<int>> which, int crop) => BedSet.Of(Parts.Where(p => p.Crop == crop).SelectMany(which).Where(b => beds?.Contains(b) != false));
        BedSet Stand(int crop) => BedSet.Of(Enumerable.Range(1, Garden.BedsIn(kind)).Where(b => standing?.Invoke(b) == crop));
        IEnumerable<int> First(CrossPlanting part) => part.Alone.Concat(temporary ? [] : part.Temporary);
        IEnumerable<int> Passes(CrossPlanting part) => temporary ? part.Temporary : [];
        return Grows
            ? [.. Parts.SelectMany(p => p.Beds).Where(b => beds?.Contains(b) != false).Order().Select(b => new CrossTurnOfBed(b))]
            : CrossBeds.Order(kind, Set(p => p.Beds, one), Set(p => p.Beds, other), (Stand(one), Stand(other)), Set(First, one) | Set(First, other), Set(Passes, one) | Set(Passes, other));
    }

    /// <summary>
    /// Puts plantings together that are planted at the same time. Once they stand, two crops that are harvested and planted again
    /// each by itself are told apart.
    /// </summary>
    /// <param name="plantings">The plantings, in order.</param>
    internal static IReadOnlyList<CrossSowing> Of(IEnumerable<CrossPlanting> plantings) =>
        [.. plantings.GroupBy(TogetherBy).Select(g => new CrossSowing([.. g]))];

    /// <summary>Gets what's the same for all that's planted together.</summary>
    /// <param name="planting">One of the plantings.</param>
    internal static (int Step, Guid Home, int Patch, int Half, int Crop) TogetherBy(CrossPlanting planting) =>
        (planting.Step, planting.Home, planting.Patch, planting.Half, planting.PlantedAt is null || planting.Pace == CrossPace.Whole ? 0 : planting.Crop);

    private CrossPlanting? PartOf(int bed) => Parts.FirstOrDefault(p => p.Beds.Contains(bed));
}

/// <summary>
/// Puts a plan's plantings together (<see cref="CrossSowing.Of"/>) and remembers it until one of them changes. That's asked for
/// many times each time a plan is looked at, and one that keeps growing has hundreds of them after some months.
/// </summary>
internal sealed class CrossSowings
{
    private readonly List<(CrossPlanting Planting, (int Step, Guid Home, int Patch, int Half, int Crop) By)> of = [];
    private IReadOnlyList<CrossSowing> sowings = [];

    /// <summary>Gets what's planted together.</summary>
    /// <param name="plantings">The plantings, in order.</param>
    public IReadOnlyList<CrossSowing> Of(List<CrossPlanting> plantings)
    {
        if (!Same(plantings))
        {
            of.Clear();
            of.AddRange(plantings.Select(p => (p, CrossSowing.TogetherBy(p))));
            sowings = CrossSowing.Of(plantings);
        }

        return sowings;
    }

    private bool Same(List<CrossPlanting> plantings)
    {
        if (of.Count != plantings.Count)
        {
            return false;
        }

        for (var n = 0; n < of.Count; n++)
        {
            if (of[n].Planting != plantings[n] || of[n].By != CrossSowing.TogetherBy(plantings[n]))
            {
                return false;
            }
        }

        return true;
    }
}
