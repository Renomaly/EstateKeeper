using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a bed asks for on a day, when every visit before that was made.</summary>
/// <param name="Crop">The crop that stands in it when the player comes, or the one that's planted. Null when it's empty or the crop isn't known.</param>
/// <param name="Jobs">What there is to do, in order. None when it only grows.</param>
/// <param name="Empty">Whether nothing grows in it, before the visit or after it.</param>
public sealed record BedDay(Crop? Crop, IReadOnlyList<TendJob> Jobs, bool Empty = false)
{
    /// <summary>Gets a value indicating whether a job is among them.</summary>
    public bool Has(TendJob job) => Jobs.Contains(job);
}

/// <summary>One garden on one day.</summary>
/// <param name="Home">The home.</param>
/// <param name="Beds">What each bed asks for then.</param>
/// <param name="At">When: the time by which the first crop has to be watered, else when the first one is ripe.</param>
/// <param name="By">Whether that's a time by which it has to be done.</param>
/// <param name="Plants">The crops that go into its beds then, with their soil.</param>
/// <param name="Step">The step of a plan that starts there then, or 0. Nobody counts the steps of a plan that keeps growing.</param>
public sealed record GardenVisit(Estate Home, IReadOnlyDictionary<Bed, BedDay> Beds, DateTimeOffset At, bool By, IReadOnlyList<(Crop Crop, uint Soil)> Plants, int Step = 0)
{
    /// <summary>Gets a value indicating whether a plan plants there then.</summary>
    public bool Planned { get; init; }

    /// <summary>Gets how many crops there are to water.</summary>
    public int Water => Beds.Values.Count(b => b.Has(TendJob.Water));

    /// <summary>Gets how many there are to harvest.</summary>
    public int Harvest => Beds.Values.Count(b => b.Has(TendJob.Harvest));

    /// <summary>Gets a value indicating whether there's anything to do.</summary>
    public bool Any => Water + Harvest + Plants.Count > 0;

    /// <summary>Gets what to do there, such as "Water 6, harvest 2, plant step 3".</summary>
    public string Jobs => HeaderWords.Capital(string.Join(", ", new[]
    {
        Water > 0 ? $"water {Water}" : null,
        Harvest > 0 ? $"harvest {Harvest}" : null,
        Planned ? Step > 0 ? $"plant step {Step}" : "plant" : Plants.Count > 0 ? $"plant {Plants.Count}" : null,
    }.OfType<string>()));
}

/// <summary>One day of the week, over all gardens.</summary>
/// <param name="Day">How many days from today it is.</param>
/// <param name="Name">What it's called on its tile, such as "Tonight", "Tue 29" or "Fri 1 Jan".</param>
/// <param name="Title">Its name in full, such as "Friday 1 January".</param>
/// <param name="Visits">Each garden then, those with something to do first and by when that is.</param>
public sealed record GardenDate(int Day, string Name, string Title, IReadOnlyList<GardenVisit> Visits)
{
    /// <summary>Gets how many crops there are to water.</summary>
    public int Water => Visits.Sum(v => v.Water);

    /// <summary>Gets how many there are to harvest.</summary>
    public int Harvest => Visits.Sum(v => v.Harvest);

    /// <summary>Gets the step of a plan that starts then, or 0.</summary>
    public int Step => Visits.Select(v => v.Step).FirstOrDefault(s => s > 0);

    /// <summary>Gets a value indicating whether a plan plants something then.</summary>
    public bool Planned => Visits.Any(v => v.Planned);
}

/// <summary>A step of a plan that's planted in a patch on a day.</summary>
/// <param name="Home">The home.</param>
/// <param name="Patch">The patch's number.</param>
/// <param name="From">When.</param>
/// <param name="Step">Which step it is, or 0 when it plants nothing there for now.</param>
/// <param name="CropOf">Gets the crop of a bed, or null for a bed it leaves empty.</param>
/// <param name="SoilOf">Gets the soil of a bed.</param>
public sealed record PlannedPatch(Guid Home, int Patch, DateTimeOffset From, int Step, Func<int, Crop?> CropOf, Func<int, uint> SoilOf)
{
    /// <summary>Gets the beds with a crop that stays until then although it's ripe, because the plan crosses more beside it.</summary>
    public IReadOnlySet<int> Stays { get; init; } = new HashSet<int>();

    /// <summary>Gets a value indicating whether its own beds are harvested only on that visit too: the two halves of a patch are planted again one after the other.</summary>
    public bool Half { get; init; }

    /// <summary>Gets a value indicating whether the plan has no end, so that nobody counts its steps.</summary>
    public bool Endless { get; init; }

    /// <summary>Gets whether a ripe crop is still left standing on a day.</summary>
    /// <param name="bed">The bed's number.</param>
    /// <param name="due">Whether it's planted on that day.</param>
    public bool Keeps(int bed, bool due) => Stays.Contains(bed) || (Half && !due && CropOf(bed) is not null);
}

/// <summary>
/// What the next seven days ask for, when each visit is made on time: a patch is watered whole, as Tend the garden does it,
/// ripe crops are harvested, and free beds get what the player chose for them.
/// </summary>
public static class GardenWeek
{
    /// <summary>How many days it looks ahead, today with them.</summary>
    public const int Days = 7;

    /// <summary>Works the days out.</summary>
    /// <param name="gardens">The homes with a garden.</param>
    /// <param name="clock">The time now.</param>
    /// <param name="choices">What the player lets Tend the garden do, which decides whether free beds are planted.</param>
    /// <param name="plans">What plans plant, or null.</param>
    public static IReadOnlyList<GardenDate> Of(IReadOnlyCollection<HomeGarden> gardens, GardenClock clock, TendChoices choices, IReadOnlyCollection<PlannedPatch>? plans = null)
    {
        ArgumentNullException.ThrowIfNull(gardens);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(choices);
        var homes = gardens.Select(g => new Ahead(g, clock, choices, [.. (plans ?? []).Where(p => p.Home == g.Home.Id)]).Visits()).ToList();
        return
        [
            .. from day in Enumerable.Range(0, Days)
               select new GardenDate(day, clock.Day(day), clock.FullDay(day), [.. homes.Select(h => h[day]).OrderBy(v => v.Any ? 0 : 1).ThenBy(v => v.At)]),
        ];
    }

    /// <summary>Gets the next visits after a round, the soonest first: what Upcoming tasks lists.</summary>
    /// <param name="week">The days.</param>
    /// <param name="round">The gardens of today's round, and those the player left out of it. Others may still need something later today.</param>
    /// <param name="count">How many.</param>
    public static IReadOnlyList<GardenVisit> After(IReadOnlyList<GardenDate> week, IReadOnlyList<GardenStop> round, int count)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(round);
        return [.. week.SelectMany(d => d.Visits.Where(v => v.Any && (d.Day > 0 || round.All(s => s.Home != v.Home)))).OrderBy(v => v.At).Take(count)];
    }

    // One garden from day to day.
    private sealed class Ahead
    {
        private readonly HomeGarden garden;
        private readonly GardenClock clock;
        private readonly TendChoices choices;
        private readonly Dictionary<int, Queue<PlannedPatch>> plans;
        private readonly List<Growth> beds;

        public Ahead(HomeGarden garden, GardenClock clock, TendChoices choices, IReadOnlyList<PlannedPatch> plans)
        {
            (this.garden, this.clock, this.choices) = (garden, clock, choices);
            this.plans = plans.GroupBy(p => p.Patch).ToDictionary(p => p.Key, p => new Queue<PlannedPatch>(p));
            beds = [.. garden.Page.Spots.Select(s => new Growth(s, clock.Now))];
        }

        public GardenVisit[] Visits()
        {
            var visits = new GardenVisit[Days];
            for (var day = 0; day < Days; day++)
            {
                visits[day] = Visit(day);
            }

            return visits;
        }

        private GardenVisit Visit(int day)
        {
            Dictionary<Bed, List<TendJob>> jobs = beds.ToDictionary(b => b.Spot.Bed, _ => new List<TendJob>());
            Dictionary<Bed, (Crop? Crop, bool Empty)> before = beds.ToDictionary(b => b.Spot.Bed, b => (b.Crop, b.Empty));
            List<(Crop, uint)> plants = [];
            var (step, planned) = (0, false);
            DateTimeOffset? water = null, ripe = null;

            // What has to be watered on this day, by the first time in each patch. The whole patch is done with it.
            foreach (var patch in beds.GroupBy(b => b.Spot.Planter))
            {
                var due = patch.Where(b => b.Thirsty && b.WaterBy is { } by && clock.Days(by) <= day).Min(b => b.WaterBy);
                if (due is not { } first)
                {
                    continue;
                }

                var at = first < clock.Now ? clock.Now : first;

                // Whoever comes on this day comes by the time that the garden's own page tells, when that's on this day too.
                var told = patch.Where(b => b.Thirsty && b.WaterBy is { } by && clock.Days(by) <= day).Min(b => b.Told) is { } t && t > first && clock.Days(t) <= day ? t : first;
                water = water < told ? water : told;
                foreach (var bed in patch.Where(b => b.Grows && ((b.WaterBy - at <= TendPlan.WatersAlong && !(at - b.WateredAt < TendPlan.JustWatered)) || (b.Thirsty && clock.Days(b.WaterBy!.Value) <= day))))
                {
                    jobs[bed.Spot.Bed].Add(TendJob.Water);
                    bed.Water(at);
                }
            }

            // A plan's step takes its patch. What stayed for it is harvested after that, on the same visit.
            for (var again = true; again;)
            {
                again = false;
                foreach (var bed in beds.Where(b => b.ReadyAt is { } at && (at <= clock.Now || clock.Days(clock.Ripe(at)) <= day) && !Kept(b)))
                {
                    jobs[bed.Spot.Bed].Remove(TendJob.Water);
                    jobs[bed.Spot.Bed].Add(TendJob.Harvest);
                    var at = bed.ReadyAt <= clock.Now ? clock.Now : clock.Ripe(bed.ReadyAt!.Value);
                    ripe = ripe < at ? ripe : at;
                    bed.Harvest(at);
                }

                foreach (var patch in plans.Values.Where(p => p.TryPeek(out var next) && Due(next)))
                {
                    var plan = patch.Peek();
                    var free = beds.Where(b => b.Spot.Planter.Place == plan.Patch && b.Empty && plan.CropOf(b.Spot.Bed.Number) is not null).ToList();
                    if (free.Count > 0)
                    {
                        (step, planned) = (plan.Endless ? step : plan.Step, true);
                        free.ForEach(b => Plant(b, plan.CropOf(b.Spot.Bed.Number)!, plan.SoilOf(b.Spot.Bed.Number), plan.From));
                        patch.Dequeue();
                        again = true;
                    }
                }
            }

            // Other free beds get what the player chose.
            foreach (var bed in beds.Where(b => b.Empty && b.EmptyFrom is { } from && clock.Days(from) <= day && !b.Spot.Pot && !plans.ContainsKey(b.Spot.Planter.Place)))
            {
                var own = bed.Spot.Bed;
                var (crop, soil, _) = garden.Page.Garden.NextIn(own);
                if (crop is not null && !(own.ThenOnce && bed.Again) && TendRules.Allow(TendJob.Plant, garden.Page.Garden, own, inPlan: false, choices))
                {
                    Plant(bed, crop, soil, bed.EmptyFrom!.Value);
                }
            }

            var midnight = clock.Start(day);
            return new(
                garden.Home,
                beds.ToDictionary(b => b.Spot.Bed, b => new BedDay(before[b.Spot.Bed].Crop ?? b.Crop, jobs[b.Spot.Bed], before[b.Spot.Bed].Empty && b.Empty)),
                water ?? ripe ?? (midnight > clock.Now ? midnight : clock.Now),
                water is not null,
                plants,
                step) { Planned = planned };

            bool Due(PlannedPatch plan) => plan.Step > 0 && clock.Days(plan.From) <= day;

            bool Kept(Growth bed) => plans.TryGetValue(bed.Spot.Planter.Place, out var patch) && patch.TryPeek(out var next) && next.Keeps(bed.Spot.Bed.Number, Due(next));

            void Plant(Growth bed, Crop crop, uint soil, DateTimeOffset at)
            {
                jobs[bed.Spot.Bed].Add(TendJob.Plant);
                plants.Add((crop, soil));
                bed.Plant(crop, at > clock.Now ? at : clock.Now);
            }
        }
    }

    // A bed as it goes on from now.
    private sealed class Growth
    {
        public Growth(BedSpot spot, DateTimeOffset now)
        {
            Spot = spot;
            var reading = spot.Reading;
            Crop = spot.Bed.Growing;

            // What stays although it's ripe needs nothing any more.
            Grows = reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting;
            ReadyAt = reading.State == BedState.Ready ? now : Grows ? reading.ReadyAt : null;
            WaterBy = !Grows ? null : reading.State == BedState.Wilting ? now : BedReading.DryAt(spot.Bed);
            Told = reading.WaterBy;
            EmptyFrom = reading.State == BedState.Empty ? now : null;
            WateredAt = spot.Bed.WateredAt;
        }

        public BedSpot Spot { get; }

        public Crop? Crop { get; private set; }

        public bool Grows { get; private set; }

        public DateTimeOffset? ReadyAt { get; private set; }

        public DateTimeOffset? WaterBy { get; private set; }

        public DateTimeOffset? EmptyFrom { get; private set; }

        public DateTimeOffset? WateredAt { get; }

        // Whether it has been planted on one of the days ahead already.
        public bool Again { get; private set; }

        public bool Empty => EmptyFrom is not null;

        // What's ripe before it wilts needs no more water.
        public bool Thirsty => Grows && WaterBy is { } by && !(ReadyAt <= by + Bed.GameUpdate);

        // When the game is sure to show it wilting.
        public DateTimeOffset? Told { get; private set; }

        public void Water(DateTimeOffset at)
        {
            WaterBy = at + (Crop?.Wilts ?? (Crop is null ? TimeSpan.FromHours(24) : TimeSpan.FromDays(365)));
            Told = WaterBy + Bed.GameUpdate;
        }

        public void Harvest(DateTimeOffset at) => (Crop, Grows, ReadyAt, WaterBy, Told, EmptyFrom) = (null, false, null, null, null, at);

        public void Plant(Crop crop, DateTimeOffset at) => (Crop, Grows, ReadyAt, WaterBy, Told, EmptyFrom, Again) = (crop, true, at + crop.Grows, at + crop.Wilts, at + crop.Wilts + Bed.GameUpdate, null, true);
    }
}
