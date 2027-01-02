using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>A bed where it lies, and how it's doing.</summary>
/// <param name="Planter">Its patch or flowerpot.</param>
/// <param name="Bed">The bed.</param>
/// <param name="Reading">How it's doing.</param>
public sealed record BedSpot(Planter Planter, Bed Bed, BedReading Reading)
{
    /// <summary>Gets a value indicating whether it's a flowerpot.</summary>
    public bool Pot => Planter.Kind == PlanterKind.Flowerpot;
}

/// <summary>One of the numbers over a garden, and its part of the bar above them.</summary>
/// <param name="State">What they stand for. Beds that wilt are among those to water.</param>
/// <param name="Count">How many beds.</param>
/// <param name="Name">What it's called.</param>
/// <param name="Brief">The same in a small window.</param>
/// <param name="Note">A few words under it.</param>
/// <param name="Tone">What it means for the player.</param>
public sealed record GardenCell(BedState State, int Count, string Name, string Brief, string Note, Tone Tone);

/// <summary>One thing to do in a garden, for all beds that need it at the same time.</summary>
/// <param name="Beds">The beds.</param>
/// <param name="Title">What to do, such as "Water beds 3, 4 and 6".</param>
/// <param name="About">The crops in them.</param>
/// <param name="When">When, such as "wilt by 8:10 PM".</param>
public sealed record GardenJob(IReadOnlyList<BedSpot> Beds, string Title, string About, StatusText When)
{
    /// <summary>Gets the crop to plant there, or null when it's something else.</summary>
    public Crop? Plants { get; init; }
}

/// <summary>What there is to do in a garden today, tomorrow or later.</summary>
/// <param name="Name">"Today", "Tonight", "Tomorrow" or "Later".</param>
/// <param name="Jobs">What there is to do, in the order it has to happen.</param>
public sealed record GardenDay(string Name, IReadOnlyList<GardenJob> Jobs);

/// <summary>Beds of a garden that are doing the same, as one row of the page with all gardens.</summary>
/// <param name="Beds">The beds.</param>
/// <param name="Crops">The crops in them.</param>
/// <param name="Where">Which beds they are.</param>
/// <param name="Water">When they need water, or nothing.</param>
/// <param name="Ready">When they're ready, or nothing.</param>
/// <param name="Next">Whichever of the two comes first, for a small window.</param>
public sealed record GardenRow(IReadOnlyList<BedSpot> Beds, string Crops, string Where, StatusText Water, StatusText Ready, StatusText Next);

/// <summary>A line about a bed.</summary>
/// <param name="Name">What it's about.</param>
/// <param name="Text">What there is to say.</param>
/// <param name="How">How sure that is, when others may have done it too.</param>
/// <param name="Why">Why it's no exact time, for whoever points at it, or null.</param>
public sealed record BedFact(string Name, StatusText Text, Certainty? How = null, string? Why = null);

/// <summary>
/// Everything the pages say about a garden at one moment, in the words of the mock-ups Renomaly approved on 24 December
/// 2026. Water is orange only in the last hours before a crop wilts, red once it does, and what is ready is green.
/// </summary>
public sealed class GardenPage
{
    // Beds whose times are this close are done in one go.
    private static readonly TimeSpan Together = TimeSpan.FromMinutes(30);

    private readonly GardenClock clock;
    private readonly Func<Crop, string> nameOf;
    private readonly int patches;
    private readonly int pots;

    /// <summary>Initializes a new instance of the <see cref="GardenPage"/> class.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    /// <param name="nameOf">Gets a crop's name in the game.</param>
    public GardenPage(Garden garden, DateTimeOffset now, TimeZoneInfo zone, Func<Crop, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(nameOf);
        this.nameOf = nameOf;
        clock = new GardenClock(now, zone);
        Garden = garden;
        Spots = [.. garden.Planters.SelectMany(p => p.Beds.Select(b => new BedSpot(p, b, BedReading.Of(b, now))))];
        Counts = GardenCounts.Of(garden, now);
        pots = garden.Planters.Count(p => p.Kind == PlanterKind.Flowerpot);
        patches = garden.Planters.Count - pots;
        Cells = CountCells();
        Days = PlanDays();
        Rows = GroupRows();
    }

    /// <summary>Gets the garden.</summary>
    public Garden Garden { get; }

    /// <summary>Gets the time it's shown at.</summary>
    public GardenClock Clock => clock;

    /// <summary>Gets when the next of its crops is too late to water: a wilting one dies then, another wilts. Null when there's nothing to water.</summary>
    public DateTimeOffset? WaterBy => Spots.Where(s => s.Reading.ToWater).Select(s => s.Reading.State == BedState.Wilting ? s.Reading.DiesAt : s.Reading.WaterBy).Where(at => at > clock.Now).Min();

    /// <summary>Gets every bed and flowerpot, in the garden's order.</summary>
    public IReadOnlyList<BedSpot> Spots { get; }

    /// <summary>Gets how many beds are in each state.</summary>
    public GardenCounts Counts { get; }

    /// <summary>Gets the numbers over the garden, in the bar's order.</summary>
    public IReadOnlyList<GardenCell> Cells { get; }

    /// <summary>Gets what there is to do, by day.</summary>
    public IReadOnlyList<GardenDay> Days { get; }

    /// <summary>Gets the beds in rows, what needs the player first.</summary>
    public IReadOnlyList<GardenRow> Rows { get; }

    /// <summary>Gets the beds with something in them that the player has to click once, so that EstateKeeper knows how it's doing.</summary>
    public IEnumerable<BedSpot> Unclicked => Spots.Where(s => Garden.Unclicked(s.Planter, s.Bed));

    /// <summary>Gets a value indicating whether most of the garden hasn't been seen yet, so the player has to click it first.</summary>
    public bool Learning => Counts.Unknown * 2 > Spots.Count;

    /// <summary>Gets what the garden has, such as "A deluxe patch and two flowerpots".</summary>
    public string Holds => HeaderWords.Capital(GoalWords.Listed([.. Kinds().Select(k => k.Count == 1 ? $"{(k.Kind == PlanterKind.Oblong ? "an" : "a")} {Kind(k.Kind)}" : $"{HeaderWords.Spelled(k.Count)} {Plural(k.Kind)}")]));

    /// <summary>Gets the same after an address, such as "deluxe patch and 2 flowerpots".</summary>
    public string HoldsBeside => GoalWords.Listed([.. Kinds().Select(k => k.Count == 1 ? Kind(k.Kind) : $"{k.Count} {Plural(k.Kind)}")]);

    /// <summary>Gets the same for a small window, such as "8 beds, 2 flowerpots".</summary>
    public string HoldsBriefly => string.Join(", ", new[] { (Kinds().Where(k => k.Kind != PlanterKind.Flowerpot).Sum(k => k.Count * Garden.BedsIn(k.Kind)), "bed"), (pots, "flowerpot") }.Where(p => p.Item1 > 0).Select(p => HeaderWords.Counted(p.Item1, p.Item2)));

    /// <summary>Gets the line on the home's card: the most urgent thing about its garden.</summary>
    public (BedState State, StatusText Text) Line
    {
        get
        {
            var next = Spots.Where(s => s.Reading.State == BedState.Growing).ToList();
            var ready = Spots.Where(s => s.Reading.State == BedState.Ready).ToList();
            if (Counts.ToWater > 0)
            {
                return (Counts.Wilting == Counts.ToWater ? BedState.Wilting : BedState.WaterSoon, new StatusText($"{Counts.ToWater} to water {clock.Today}", Counts.Wilting == Counts.ToWater ? Tone.Lost : Tone.Attention, Short: $"{Counts.ToWater} to water"));
            }

            if (ready.Count > 0)
            {
                var what = ready.TrueForAll(s => s.Pot) ? "flowerpot" : ready.TrueForAll(s => !s.Pot) ? "bed" : "crop";
                return (BedState.Ready, new StatusText($"{HeaderWords.Counted(ready.Count, what)} ready", Tone.Good, Short: $"{ready.Count} ready"));
            }

            if (Counts.Dead > 0)
            {
                var crops = HeaderWords.Counted(Counts.Dead, Spots.Any(s => s.Reading is { State: BedState.Dead, Seen: true }) ? "dead crop" : "crop");
                return (BedState.Dead, new StatusText(Spots.Any(s => s.Reading is { State: BedState.Dead, Seen: true }) ? crops : $"{crops} may be dead", Tone.Lost, Short: crops));
            }

            if (Spots.Count == 0)
            {
                return (BedState.Empty, new StatusText(Garden.Stored.Count > 0 ? "In the storeroom" : "Nothing planted", Tone.Plain));
            }

            if (next.Count == 0 && Spots.Count(s => s.Reading.State == BedState.Stays) is > 0 and var kept)
            {
                return (BedState.Stays, new StatusText($"{HeaderWords.Counted(kept, "ripe crop")} kept for the next cross", Tone.Plain, Short: $"{kept} kept"));
            }

            if (next.Count == 0)
            {
                return Counts.Unknown > 0
                    ? (BedState.Unknown, Unclicked.Any() ? new StatusText("Crops not looked at yet", Tone.Plain, Short: "Not looked at") : new StatusText("Garden not seen yet", Tone.Plain, Short: "Not seen yet"))
                    : (BedState.Empty, new StatusText("Nothing planted", Tone.Plain));
            }

            var water = next.Min(s => s.Reading.WaterBy);
            var ripe = next.Min(s => s.Reading.ReadyAt);
            var words = water is { } by && !(ripe < by) ? $"Water {clock.By(clock.Due(by))}" : ripe is { } at ? $"Ready {ReadyWhen(at)}" : HeaderWords.Counted(next.Count, "crop") + " growing";
            return (BedState.Growing, new StatusText(words, Tone.Plain));
        }
    }

    /// <summary>Gets the same for a list of homes, with the time water is due, such as "4 to water by 8:10 PM".</summary>
    public StatusText Call
    {
        get
        {
            if (Counts.ToWater == 0)
            {
                return Line.Text;
            }

            return WaterBy is { } at ? Line.Text with { Words = $"{Counts.ToWater} to water {clock.By(clock.Due(at))}" } : Line.Text;
        }
    }

    /// <summary>Gets a bed's crop as the game calls it.</summary>
    public string CropOf(BedSpot spot) => spot.Bed.Growing is { } crop ? nameOf(crop) : spot.Reading.State is BedState.Empty ? "Empty" : spot.Reading.State is BedState.Unknown && !Garden.Unclicked(spot.Planter, spot.Bed) ? "Not seen yet" : "Unknown crop";

    /// <summary>Gets a crop's name in the game.</summary>
    public string NameOf(Crop crop) => nameOf(crop);

    /// <summary>Gets a bed's name in its patch, such as "Bed 3" or "Pot 1".</summary>
    public string NameOf(BedSpot spot) => !spot.Pot ? $"Bed {spot.Bed.Number}" : pots == 1 ? "Flowerpot" : $"Pot {spot.Planter.Number}";

    /// <summary>
    /// Gets what stands on a bed's tile, as short as it can be: how long is left when it's to be watered, and otherwise the
    /// day it needs the player next.
    /// </summary>
    /// <param name="spot">The bed.</param>
    public StatusText TileOf(BedSpot spot)
    {
        var bed = spot.Reading;
        switch (bed.State)
        {
            case BedState.Unknown:
                return new(Garden.Unclicked(spot.Planter, spot.Bed) ? "Not looked at" : "Not seen", Tone.Plain, Short: "?");
            case BedState.Empty:
                return new("Empty", Tone.Plain);
            case BedState.Ready:
                return new("Ready", Tone.Good);
            case BedState.Stays:
                return new("Kept", Tone.Plain);
            case BedState.Dead:
                return new(bed.Seen ? "Dead" : "Dead?", Tone.Lost);
            case BedState.Wilting:
                return new(bed.DiesAt > clock.Now ? PlaceNotes.Left(bed.DiesAt.Value - clock.Now) : "Wilting", Tone.Lost);
            case BedState.WaterSoon:
                return new($"{(bed.WiltsAt is null ? "~" : string.Empty)}{PlaceNotes.Left(bed.WaterBy!.Value - clock.Now)}", Tone.Attention);
        }

        DateTimeOffset? water = bed.WaterBy is { } by ? clock.Due(by) : null, ripe = bed.ReadyAt is { } ready ? clock.Ripe(ready) : null;
        if (AnyMinute(bed) && !(water < ripe))
        {
            return new(Soon, Tone.Plain);
        }

        return new((water < ripe || ripe is null ? water : ripe) is { } next ? clock.Shortest(next) : "Growing", Tone.Plain);
    }

    /// <summary>What a tile says of a crop that can be ripe any minute (<see cref="AnyMinute"/>).</summary>
    public const string Soon = "Soon";

    /// <summary>
    /// Gets whether a crop has had its own time, and only waits for the game's next update to show it as ripe. That can be any
    /// minute: <see cref="BedReading.ReadyAt"/> is the latest then, not the time that's left.
    /// </summary>
    /// <param name="bed">How the bed is doing.</param>
    public bool AnyMinute(BedReading bed) =>
        bed is { State: BedState.Growing or BedState.WaterSoon or BedState.Wilting, ReadyByThen: false, ReadyAt: { } at } && at > clock.Now && at - Bed.GameUpdate <= clock.Now;

    /// <summary>Gets whether the time a crop is ready at is told as the latest it can be: "by 1 PM", and not "at 1 PM".</summary>
    /// <param name="bed">How the bed is doing.</param>
    public bool AtLatest(BedReading bed) => bed.ReadyByThen || AnyMinute(bed);

    /// <summary>Gets how long a growing crop still needs until its harvest, as short as it can be, or null when it doesn't grow or that can't be told.</summary>
    /// <param name="spot">The bed.</param>
    public string? HarvestIn(BedSpot spot)
    {
        var bed = spot.Reading;
        if (bed.State is not (BedState.Growing or BedState.WaterSoon or BedState.Wilting) || bed.ReadyAt - clock.Now is not { Ticks: > 0 } left)
        {
            return null;
        }

        if (AnyMinute(bed))
        {
            return Soon;
        }

        // Rounded up like the words in the bed's window (LeftOf): whoever comes back then finds it ripe.
        left = left.TotalHours > 1 ? TimeSpan.FromHours(Math.Ceiling(left.TotalHours)) : left;
        return $"{(bed.ReadyByThen ? "~" : string.Empty)}{(left is { TotalDays: >= 1, Hours: 0 } ? $"{(int)left.TotalDays}d" : PlaceNotes.Left(left))}";
    }

    /// <summary>Gets what stands in the middle of a patch on the page with all gardens, such as "4 to water" and "1 ready, 1 empty".</summary>
    /// <param name="planter">The patch.</param>
    public (StatusText First, string Then) MiddleOf(Planter planter)
    {
        ArgumentNullException.ThrowIfNull(planter);
        var beds = Spots.Where(s => s.Planter == planter).Select(s => s.Reading).ToList();
        var unclicked = Unclicked.Count(s => s.Planter == planter);
        List<StatusText> says = [];
        void Add(int count, string words, Tone tone)
        {
            if (count > 0)
            {
                says.Add(new($"{count} {words}", tone));
            }
        }

        Add(beds.Count(b => b.ToWater), "to water", beds.Exists(b => b.State == BedState.Wilting) ? Tone.Lost : Tone.Attention);
        Add(beds.Count(b => b.State == BedState.Ready), "ready", Tone.Good);
        Add(beds.Count(b => b.State == BedState.Dead), "dead", Tone.Lost);
        if (says.Count == 0)
        {
            Add(beds.Count(b => b.State == BedState.Growing), "growing", Tone.Plain);
        }

        Add(beds.Count(b => b.State == BedState.Stays), "kept", Tone.Plain);
        Add(beds.Count(b => b.State == BedState.Empty), "empty", Tone.Plain);
        Add(unclicked, "to click", Tone.Plain);
        Add(beds.Count(b => b.State == BedState.Unknown) - unclicked, "not seen", Tone.Plain);
        return (says[0], string.Join(", ", says.Skip(1).Take(2).Select(s => s.Words)));
    }

    /// <summary>Gets when the garden was last seen, such as "Last updated 12 minutes ago" or "Last updated yesterday", and the same in fewer words, down to "Yesterday".</summary>
    public (string Words, string Short, string When) Updated
    {
        get
        {
            if (Spots.Count == 0 && Garden.Stored.Count > 0)
            {
                return ("In the storeroom", "In the storeroom", "Stored");
            }

            var at = Spots.Max(s => new[] { Really(s, s.Bed.SeenLast), Really(s, s.Bed.WateredAt), Really(s, s.Bed.PlantedAt), s.Bed.EmptySince }.Max());
            if (at is not { } seen)
            {
                return Unclicked.Any() ? ("Not looked at yet", "Not looked at", "Not looked at") : ("Not seen yet", "Not seen yet", "Not seen");
            }

            var ago = clock.Now - seen;
            var when = ago < TimeSpan.FromMinutes(2) ? "just now"
                : ago < TimeSpan.FromHours(1) ? $"{(int)ago.TotalMinutes} minutes ago"
                : clock.Days(seen) switch { >= 0 => "today", -1 => "yesterday", var days => $"{-days} days ago" };
            return ($"Last updated {when}", $"Updated {when}", HeaderWords.Capital(when));
        }
    }

    /// <summary>Why a crop is to be watered long before it may need it: the game never says when that was done last.</summary>
    public const string SafeTime = "EstateKeeper hasn't seen its last watering, so this is the safe time. Water it once, and the time is exact.";

    /// <summary>Why a crop may be ready sooner.</summary>
    public const string LatestTime = "EstateKeeper hasn't seen it planted, so this is the latest it's ready.";

    /// <summary>Gets what is known about a bed, line by line.</summary>
    public IReadOnlyList<BedFact> FactsOf(BedSpot spot)
    {
        var (bed, reading) = (spot.Bed, spot.Reading);
        List<BedFact> facts = [];
        void Add(string name, string words, Tone tone = Tone.Plain, string? why = null) => facts.Add(new(name, new StatusText(words, tone), Why: why));
        switch (reading.State)
        {
            case BedState.Wilting:
                Add("Water", reading.DiesAt is { } dies && dies > clock.Now ? $"Wilting, dies {clock.When(clock.Due(dies))}" : "Wilting, can die any moment", Tone.Lost);
                break;
            case BedState.WaterSoon or BedState.Growing:
                Add("Water", WaterOf(reading) is { Length: > 0 } water ? water : "Not needed again", reading.ToWater ? Tone.Attention : Tone.Plain, reading is { WiltsAt: null, DiesAt: not null } ? SafeTime : null);
                break;
        }

        if (reading.State is BedState.Dead)
        {
            Add("Crop", reading.Seen ? "Dead, and only fit to be removed" : "May be dead: nobody was seen watering it in time", Tone.Lost);
        }

        if (reading.State is BedState.Stays)
        {
            Add("Plan", "Kept: more seeds are crossed beside it");
        }

        if (reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting or BedState.Ready or BedState.Stays)
        {
            Add("Ready", reading.State is BedState.Ready or BedState.Stays ? "now" : reading.ReadyAt is { } ready ? (AtLatest(reading) ? clock.By(clock.Ripe(ready)) : clock.About(clock.Ripe(ready))) : "not known", reading.State == BedState.Ready ? Tone.Good : Tone.Plain, reading.ReadyByThen && reading.State is not (BedState.Ready or BedState.Stays) && reading.ReadyAt is not null ? LatestTime : null);
            var last = LastWatering.Of(bed);
            facts.Add(new("Last watered", new(Really(spot, last.At) is { } watered ? last.How == Certainty.Seen ? clock.Past(watered) : $"after {clock.Past(watered)}" : "not known", Tone.Plain), last.How));
            Add("Planted", Really(spot, bed.PlantedAt) is { } planted ? clock.Past(planted) : "not seen");
            if (bed.Fertilized > 0)
            {
                var sooner = bed is { PlantedAt: { } since, ReadyAt: { } end, Growing: { } crop } ? (int)Math.Round((since + crop.Grows - end).TotalHours) : 0;
                Add("Fertilised", $"{(bed.Fertilized == 1 ? "once" : bed.Fertilized == 2 ? "twice" : $"{bed.Fertilized} times")}{(sooner > 0 ? $", {HeaderWords.Counted(sooner, "hour")} sooner" : string.Empty)}");
            }
        }

        // A click on the bed told no more than that it still did well. Whoever fertilises it stands there too.
        if (bed.SeenLast is { } seen && !(seen <= bed.WateredAt))
        {
            Add("Last seen", clock.Past(spot.Planter.Really(seen)));
        }

        return facts;
    }

    /// <summary>Gets a bed's own row, with when it needs water and when it's ready.</summary>
    public GardenRow RowOf(BedSpot spot) => Row([spot], WaterText(spot), ReadyText(spot));

    // Days in the storeroom don't count for a crop, but they do for the player.
    private static DateTimeOffset? Really(BedSpot spot, DateTimeOffset? at) => at is { } time ? spot.Planter.Really(time) : null;

    /// <summary>Gets when a bed was last watered, if EstateKeeper saw that.</summary>
    public string LastWatered(BedSpot spot) => LastWatering.Of(spot.Bed) is { How: Certainty.Seen, At: { } at } ? clock.Past(spot.Planter.Really(at)) : "not seen";

    /// <summary>Gets how much of the crop's time is left, such as "2 of 10 days left", or nothing when that isn't known.</summary>
    public string LeftOf(BedSpot spot)
    {
        if (spot is not { Bed.Growing: { } crop, Reading: { Grown: not null, ReadyAt: { } ready } } || ready <= clock.Now)
        {
            return string.Empty;
        }

        if (AnyMinute(spot.Reading))
        {
            return "ready any minute";
        }

        var (left, whole) = (ready - clock.Now, crop.Grows);
        return whole.TotalHours <= 48 || left.TotalHours < 24
            ? $"{HeaderWords.Counted(Math.Max(1, (int)Math.Ceiling(left.TotalHours)), "hour")} left"
            : $"{(int)Math.Ceiling(Math.Min(left.TotalDays, whole.TotalDays))} of {(int)Math.Ceiling(whole.TotalDays)} days left";
    }

    /// <summary>Gets a kind's name with a capital, such as "Deluxe patch".</summary>
    public static string PatchName(PlanterKind kind) => HeaderWords.Capital(Kind(kind));

    /// <summary>
    /// Says which beds something is about, such as "beds 3, 4 and 6", "patch 3 and bed 5 of patch 1" or "both flowerpots".
    /// </summary>
    public string Where(IReadOnlyCollection<BedSpot> beds)
    {
        List<string> parts = [];
        foreach (var patch in beds.Where(b => !b.Pot).GroupBy(b => b.Planter))
        {
            var numbers = patch.Select(b => b.Bed.Number).Order().ToList();
            var all = numbers.Count == patch.Key.Beds.Count;
            var words = all ? $"all {numbers.Count} beds" : numbers.Count == 1 ? $"bed {numbers[0]}" : $"beds {Listed(numbers)}";
            parts.Add(patches == 1 ? words : all ? $"patch {patch.Key.Number}" : $"{words} of patch {patch.Key.Number}");
        }

        var chosen = beds.Where(b => b.Pot).Select(b => b.Planter.Number).Order().ToList();
        if (chosen.Count > 0)
        {
            parts.Add(chosen.Count == pots
                ? pots switch { 1 => "the flowerpot", 2 => "both flowerpots", _ => $"all {pots} flowerpots" }
                : chosen.Count == 1 ? $"flowerpot {chosen[0]}" : $"flowerpots {Listed(chosen)}");
        }

        return GoalWords.Listed(parts);
    }

    /// <summary>Gets the words over all gardens, such as "Due now: 4 to water, 7 to harvest". What comes later today is in the week's forecast.</summary>
    /// <param name="gardens">Each home's garden.</param>
    public static HeaderWords Heading(IReadOnlyCollection<GardenPage> gardens)
    {
        ArgumentNullException.ThrowIfNull(gardens);
        const string Title = "Gardening";
        if (gardens.Count == 0)
        {
            return new(Title, "Patches and flowerpots show up here once EstateKeeper has seen them", "None seen yet");
        }

        var (water, ready) = (gardens.Sum(g => g.Counts.ToWater), gardens.Sum(g => g.Counts.Ready));
        var growing = gardens.Sum(g => g.Counts.Growing);
        return (water, ready) switch
        {
            (> 0, > 0) => new(Title, $"Due now: {water} to water, {ready} to harvest", $"{water} to water, {ready} to harvest"),
            (> 0, _) => new(Title, $"Due now: {water} to water", $"{water} to water now"),
            (_, > 0) => new(Title, $"Due now: {ready} to harvest", $"{ready} to harvest now"),
            _ when growing > 0 => new(Title, $"Nothing due now, {HeaderWords.Counted(growing, "crop")} growing", $"{growing} growing"),
            _ when gardens.Any(g => g.Counts.Unknown > 0) => gardens.Any(g => g.Unclicked.Any()) ? new(Title, "Crops not looked at yet", "Not looked at") : new(Title, "Not seen yet", "Not seen yet"),
            _ => new(Title, "Nothing planted", "Nothing planted"),
        };
    }

    // Patches in the storeroom only count when nothing else is there.
    private IEnumerable<(PlanterKind Kind, int Count)> Kinds() =>
        new[] { PlanterKind.Deluxe, PlanterKind.Oblong, PlanterKind.Round, PlanterKind.Flowerpot }.Select(k => (k, (Garden.Planters.Count > 0 ? Garden.Planters : Garden.Stored).Count(p => p.Kind == k))).Where(k => k.Item2 > 0);

    private static string Kind(PlanterKind kind) => kind switch
    {
        PlanterKind.Round => "round patch",
        PlanterKind.Oblong => "oblong patch",
        PlanterKind.Deluxe => "deluxe patch",
        _ => "flowerpot",
    };

    private static string Plural(PlanterKind kind) => Kind(kind) + (kind == PlanterKind.Flowerpot ? "s" : "es");

    // "3, 4 and 6", or "3 to 8" where more than two follow each other.
    private static string Listed(List<int> numbers)
    {
        List<string> parts = [];
        for (var i = 0; i < numbers.Count; i++)
        {
            var last = i;
            while (last + 1 < numbers.Count && numbers[last + 1] == numbers[last] + 1)
            {
                last++;
            }

            if (last - i >= 2)
            {
                parts.Add($"{numbers[i]} to {numbers[last]}");
                i = last;
            }
            else
            {
                parts.Add($"{numbers[i]}");
            }
        }

        return GoalWords.Listed(parts);
    }

    // After "Wilts", "Dies" or "Ready" on a bed: "at 8:10 PM", "Tue, 9 AM" or "2 Jan".
    private string Tile(DateTimeOffset at) => clock.Days(at) <= 0 ? clock.When(at) : clock.Brief(at);

    private string Crops(IReadOnlyList<BedSpot> beds) => GoalWords.Listed([.. beds.Select(CropOf).Distinct()]);

    // "Wilts by 8:10 PM", "Water by tomorrow, 9 AM", or nothing when it's ready first.
    // Someone else may have watered a crop that should be dead by now, so that's only said once the game showed it.
    private static string DeadOf(BedReading bed) => bed.Seen ? "Dead" : "May be dead";

    private string WaterOf(BedReading bed) =>
        bed.WiltsAt is { } wilts ? $"Wilts {clock.Wilts(wilts)}" : bed.DiesAt is { } dies ? $"Water {clock.By(clock.Due(dies))}" : string.Empty;

    // When the first crop is ready, after "next" or "Ready".
    private string ReadyWhen(DateTimeOffset at) => Spots.Any(s => s.Reading.ReadyAt == at && AnyMinute(s.Reading)) ? clock.By(clock.Ripe(at)) : clock.When(clock.Ripe(at));

    private List<GardenCell> CountCells()
    {
        var ripe = Counts.NextReadyAt is { } ready ? $"next {ReadyWhen(ready)}" : string.Empty;
        var harvest = Spots.Where(s => s.Reading.State == BedState.Ready).ToList();
        var crops = harvest.Select(CropOf).Distinct().ToList();
        List<GardenCell> cells =
        [
            new(
                BedState.WaterSoon,
                Counts.ToWater,
                "To water",
                "To water",
                Counts.ToWater == 0 ? Counts.NextWaterAt is { } water ? $"next {clock.When(clock.Due(water))}" : Counts.NextReadyAt is null ? string.Empty : "none until they're ready"
                    : Counts.Wilting == Counts.ToWater ? "wilting now" : "within 6 hours",
                Counts.ToWater > 0 ? Tone.Attention : Tone.Plain),
            new(
                BedState.Ready,
                harvest.Count,
                "Ready to harvest",
                "Ready",
                harvest.Count == 0 ? ripe : crops.Count == 1 ? crops[0] : $"{crops.Count} kinds",
                harvest.Count > 0 ? Tone.Good : Tone.Plain),
        ];
        if (Counts.Growing > 0)
        {
            var all = patches == 0 ? "every flowerpot" : pots == 0 ? "every bed" : "every bed and pot";
            cells.Add(new(BedState.Growing, Counts.Growing, "Growing", "Growing", Counts.Growing == Spots.Count ? all : harvest.Count > 0 ? ripe : $"of {Spots.Count}", Tone.Plain));
        }

        void Add(BedState state, int count, string name, string brief, Tone tone)
        {
            if (count > 0)
            {
                cells.Add(new(state, count, name, brief, count > 3 ? $"of {Spots.Count}" : Where([.. Spots.Where(s => s.Reading.State == state)]), tone));
            }
        }

        Add(BedState.Stays, Spots.Count(s => s.Reading.State == BedState.Stays), "Kept for crossing", "Kept", Tone.Plain);
        Add(BedState.Dead, Counts.Dead, "Dead", "Dead", Tone.Lost);
        Add(BedState.Empty, Counts.Empty, "Empty", "Empty", Tone.Plain);
        Add(BedState.Unknown, Counts.Unknown, Unclicked.Any() ? "Not looked at" : "Not seen yet", Unclicked.Any() ? "To click" : "Not seen", Tone.Plain);
        return cells;
    }

    private List<GardenDay> PlanDays()
    {
        // What to do, when it's due, and what comes first among what is due today.
        List<(int Day, int Rank, DateTimeOffset At, string Verb, BedSpot Spot)> jobs = [];
        foreach (var spot in Spots)
        {
            var bed = spot.Reading;
            switch (bed.State)
            {
                case BedState.Wilting:
                    jobs.Add((0, 0, bed.DiesAt ?? clock.Now, "Water", spot));
                    break;
                case BedState.WaterSoon:
                    jobs.Add((0, 1, bed.WaterBy!.Value, "Water", spot));
                    break;
                case BedState.Ready:
                    jobs.Add((0, 2, DateTimeOffset.MinValue, "Harvest", spot));
                    break;
                case BedState.Dead:
                    jobs.Add((0, 3, DateTimeOffset.MinValue, "Clear", spot));
                    break;
                case BedState.Growing when bed.WaterBy is { } by:
                    jobs.Add((Part(by), 4, by, "Water", spot));
                    break;
            }

            if (bed.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting && bed.ReadyAt is { } ready)
            {
                jobs.Add((Part(clock.Ripe(ready)), 4, clock.Ripe(ready), "Harvest", spot));
            }
        }

        string[] names = [HeaderWords.Capital(clock.Today), "Tomorrow", "Later"];
        return [.. jobs
            .GroupBy(j => j.Day)
            .OrderBy(d => d.Key)
            .Select(d => new GardenDay(names[d.Key], Bundle(d.OrderBy(j => (j.Rank, j.At)))))];

        int Part(DateTimeOffset at) => Math.Clamp(clock.Days(at), 0, 2);
    }

    /// <summary>Puts beds that need the same at about the same time together.</summary>
    private List<GardenJob> Bundle(IEnumerable<(int Day, int Rank, DateTimeOffset At, string Verb, BedSpot Spot)> jobs)
    {
        List<(int Day, int Rank, DateTimeOffset At, string Verb, bool Limit, List<BedSpot> Beds)> bundles = [];
        foreach (var (day, rank, at, verb, spot) in jobs)
        {
            // Later is told by its day. Beds whose times are certain and those that aren't stay apart.
            var limit = verb == "Harvest" ? AtLatest(spot.Reading) : spot.Reading.WiltsAt is null;
            var known = bundles.FindIndex(b => b.Rank == rank && b.Verb == verb && b.Limit == limit && (day == 2 ? clock.Days(b.At) == clock.Days(at) : at - b.At <= Together));
            if (known >= 0)
            {
                bundles[known].Beds.Add(spot);
            }
            else
            {
                bundles.Add((day, rank, at, verb, limit, [spot]));
            }
        }

        return [.. bundles.Select(b => new GardenJob(b.Beds, $"{b.Verb} {Where(b.Beds)}", Crops(b.Beds) + (b.Rank switch { 0 => ", wilting", 3 => ", dead", _ => string.Empty }), Due(b)))];

        StatusText Due((int Day, int Rank, DateTimeOffset At, string Verb, bool Limit, List<BedSpot> Beds) job)
        {
            var one = job.Beds.Count == 1;
            var (due, ripe) = (clock.Due(job.At), job.At);
            return job.Rank switch
            {
                0 => new(job.At > clock.Now ? $"{(one ? "dies" : "die")} {(clock.Days(due) == 1 ? $"at {clock.Time(due)}" : clock.When(due))}" : "wilting", Tone.Lost),
                1 => new(job.Limit ? clock.By(due) : $"{(one ? "wilts" : "wilt")} {clock.Wilts(job.At)}", Tone.Attention),
                2 => new("ready now", Tone.Good),
                3 => new("dead", Tone.Lost),
                _ when job.Verb == "Harvest" => new($"{(job.Limit ? "by " : string.Empty)}{(job.Day == 2 ? clock.Date(ripe) : clock.Time(ripe))}", Tone.Plain),
                _ when job.Limit => new($"by {(job.Day == 2 ? clock.Date(due) : clock.Time(due))}", Tone.Plain),
                _ => new($"{(one ? "wilts" : "wilt")} {(job.Day == 2 ? clock.Date(due) : $"{(job.Day == 0 ? "by" : "at")} {clock.Time(due)}")}", Tone.Plain),
            };
        }
    }

    private List<GardenRow> GroupRows()
    {
        return [.. Spots
            .Where(s => s.Reading.State is not (BedState.Empty or BedState.Unknown))
            .GroupBy(s => (Water: WaterText(s), Ready: ReadyText(s)))
            .OrderBy(g => g.Min(s => Rank(s.Reading)))
            .ThenBy(g => g.Min(s => s.Reading.ToWater ? s.Reading.DiesAt ?? s.Reading.WaterBy : s.Reading.State == BedState.Growing ? s.Reading.WaterBy ?? s.Reading.ReadyAt : null))
            .Select(g => Row([.. g], g.Key.Water, g.Key.Ready))];

        static int Rank(BedReading bed) => bed.State switch { BedState.Wilting => 0, BedState.WaterSoon => 1, BedState.Ready => 2, BedState.Dead => 3, _ => 4 };
    }

    private GardenRow Row(IReadOnlyList<BedSpot> beds, StatusText water, StatusText ready) => new(
        beds,
        string.Join(", ", beds.Select(CropOf).Distinct()),
        HeaderWords.Capital(Where(beds)).Replace("The f", "F", StringComparison.Ordinal),
        water,
        ready,
        water.Tone != Tone.Plain ? water : ready.Words.Length > 0 ? ready : water);

    private StatusText WaterText(BedSpot spot) => spot.Reading switch
    {
        { State: BedState.Dead } bed => new(DeadOf(bed), Tone.Lost),
        { State: BedState.Wilting, DiesAt: { } dies } when dies > clock.Now => new($"Dies {clock.When(clock.Due(dies))}", Tone.Lost),
        { State: BedState.Wilting } => new("Wilting", Tone.Lost),
        { State: BedState.WaterSoon or BedState.Growing } bed => new(WaterOf(bed), bed.ToWater ? Tone.Attention : Tone.Plain),
        _ => new(string.Empty, Tone.Plain),
    };

    private StatusText ReadyText(BedSpot spot) => spot.Reading switch
    {
        { State: BedState.Ready } => new("Ready", Tone.Good),
        { State: BedState.Stays } => new("Kept for crossing", Tone.Plain),
        { State: BedState.Dead } or { ReadyAt: null } => new(string.Empty, Tone.Plain),
        { ReadyAt: { } at } when clock.Ripe(at) is var ripe =>
            new(HeaderWords.Capital(AtLatest(spot.Reading) ? clock.By(ripe) : clock.Days(ripe) <= 0 ? $"{clock.Today}, {clock.Time(ripe)}" : clock.When(ripe)), Tone.Plain),
        _ => new(string.Empty, Tone.Plain),
    };
}
