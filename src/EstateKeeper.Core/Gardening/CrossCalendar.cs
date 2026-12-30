using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a stretch of time in the plans' calendar is.</summary>
public enum CrossSpanKind
{
    /// <summary>It was planted and harvested.</summary>
    Harvested,

    /// <summary>It's in the ground.</summary>
    Grows,

    /// <summary>It's likely to be planted.</summary>
    Next,

    /// <summary>The plan needs the patch that long only when its harvests are poor.</summary>
    IfNeeded,
}

/// <summary>A stretch of time in which a plan has a patch.</summary>
/// <param name="Use">The plan.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Plantings">What's planted in that time, one after the other. Empty for time that's only used if needed.</param>
/// <param name="From">When it begins.</param>
/// <param name="To">When it ends.</param>
public sealed record CrossSpan(CrossUse Use, CrossSpanKind Kind, IReadOnlyList<CrossSowing> Plantings, DateTimeOffset From, DateTimeOffset To)
{
    private readonly DateTimeOffset? until, first;

    /// <summary>Gets a value indicating whether the wanted crop itself grows then, and nothing is crossed.</summary>
    public bool Crops => Plantings.Count > 0 && Plantings[^1].Grows;

    /// <summary>Gets a value indicating whether all of it is in the ground, and nothing of it is still to be planted.</summary>
    public bool Grows => Kind == CrossSpanKind.Grows && Plantings.All(p => p.PlantedAt is not null);

    /// <summary>Gets when the next stretch begins in the calendar. Where some beds of a patch are planted while crops still stand in the others, that's before this one ends.</summary>
    public DateTimeOffset Until
    {
        get => until ?? To;
        init => until = value;
    }

    /// <summary>Gets when the first of its crops is ready. Where the two crops of a cross take different times, that's before it ends.</summary>
    public DateTimeOffset First
    {
        get => first ?? To;
        init => first = value;
    }

    /// <summary>Gets whether what another one plants stands in other beds of the patch, so that neither waits for the other.</summary>
    /// <param name="other">The other one.</param>
    internal bool Beside(CrossSpan other) => Use == other.Use && !Beds.Intersect(other.Beds).Any();

    private IEnumerable<int> Beds => Plantings.SelectMany(p => p.Parts).SelectMany(p => p.Beds);
}

/// <summary>A patch and what the plans do there.</summary>
/// <param name="Home">The home.</param>
/// <param name="Patch">The patch.</param>
/// <param name="Spans">What the plans do there, in order.</param>
public sealed record CrossLane(Estate Home, Planter Patch, IReadOnlyList<CrossSpan> Spans);

/// <summary>A day that's written over the calendar.</summary>
/// <param name="At">When it starts.</param>
/// <param name="Words">What it says, such as "Sat 13" or "Sat 6 Feb" when another month begins.</param>
public sealed record CrossTick(DateTimeOffset At, string Words);

/// <summary>
/// Who has which patch when (Renomaly approved the mock-ups, 2026-12-25): what was harvested, what grows, and what's likely
/// to be planted. A step that's late moves everything after it in its patch.
/// </summary>
/// <param name="Lanes">The patches the plans use, in the order of the homes.</param>
/// <param name="From">When the calendar begins.</param>
/// <param name="To">When it ends.</param>
public sealed record CrossCalendar(IReadOnlyList<CrossLane> Lanes, DateTimeOffset From, DateTimeOffset To)
{
    // No plan needs so little time for itself that anyone should make room for it.
    private static readonly TimeSpan Little = TimeSpan.FromDays(1);

    /// <summary>Gets the calendar of some plans.</summary>
    /// <param name="plans">The plans and how far they are, in their order.</param>
    /// <param name="homes">The player's homes, and those shared with them.</param>
    /// <param name="now">The time now.</param>
    /// <param name="past">Whether what was harvested is shown too, for as long as half of what's ahead, and all of it for plans that are completed.</param>
    /// <param name="luck">Whether to show the time a plan only needs when its harvests are poor.</param>
    public static CrossCalendar Of(IReadOnlyList<(CrossUse Use, CrossProgress Progress)> plans, IReadOnlyCollection<Estate> homes, DateTimeOffset now, bool past, bool luck = true)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(homes);
        Dictionary<(Guid Home, int Patch), List<CrossSpan>> found = [];
        List<CrossSpan> LaneOf(CrossSowing planting)
        {
            var key = (planting.Home, planting.Patch);
            return found.TryGetValue(key, out var lane) ? lane : found[key] = [];
        }

        // What was, what grows, and only then what comes: a patch isn't free before that.
        foreach (var (use, progress) in plans.Where(_ => past))
        {
            foreach (var planting in progress.Sowings.Where(p => p is { PlantedAt: not null, HarvestedAt: not null }))
            {
                LaneOf(planting).Add(new(use, CrossSpanKind.Harvested, [planting], planting.PlantedAt!.Value, planting.HarvestedAt!.Value));
            }
        }

        foreach (var (use, progress) in plans)
        {
            foreach (var planting in progress.Growing.Where(p => p.HarvestedAt is null))
            {
                var ready = progress.ReadyAt(planting) ?? planting.To;
                LaneOf(planting).Add(new(use, CrossSpanKind.Grows, [planting], planting.PlantedAt!.Value, ready > now ? ready : now));
            }
        }

        foreach (var (use, progress) in plans.Where(p => p.Use is { Paused: false, DoneAt: null }))
        {
            foreach (var planting in progress.Later)
            {
                // What stands in other beds doesn't have to wait for its harvest.
                var lane = LaneOf(planting);
                CrossSpan next = new(use, CrossSpanKind.Next, [planting], planting.From, planting.To);
                var free = lane.Where(s => !next.Beside(s)).Select(s => s.To).Append(now).Max();
                var from = planting.From > free ? planting.From : free;
                lane.Add(next with { From = from, To = from + (planting.To - planting.From) });
            }
        }

        foreach (var lane in found.Values)
        {
            List<CrossSpan> order = [.. lane.OrderBy(s => s.From).ThenBy(s => s.To)];
            lane.Clear();
            lane.AddRange(order.Select((s, n) => n + 1 < order.Count && order[n + 1].From < s.To ? s with { Until = order[n + 1].From } : s));
        }

        foreach (var (use, progress) in plans.Where(p => luck && p.Use is { Paused: false, Keeps: false, DoneAt: null, Late: not null }))
        {
            // The patch that's done last goes on when there isn't enough yet.
            if (found.Values.Where(l => l.Exists(s => s.Use == use)).MaxBy(l => l.Where(s => s.Use == use).Max(s => s.To)) is not { } lane)
            {
                continue;
            }

            var at = lane.FindLastIndex(s => s.Use == use);
            var late = use.Late!.Value + progress.Behind;
            var to = at + 1 < lane.Count && lane[at + 1].From < late ? lane[at + 1].From : late;
            var done = lane.Where(s => s.Use == use).Max(s => s.To);
            if (to - done >= Little)
            {
                lane.Insert(at + 1, new(use, CrossSpanKind.IfNeeded, [], done, to));
            }
        }

        var end = found.Values.SelectMany(l => l).Select(s => s.To).DefaultIfEmpty(now).Max();
        var first = found.Values.SelectMany(l => l).Select(s => s.From).DefaultIfEmpty(now).Min();
        var ahead = end - now > TimeSpan.FromDays(7) ? end - now : TimeSpan.FromDays(7);
        if (past && plans.All(p => p.Use.DoneAt is not null))
        {
            (ahead, now) = (end - first > TimeSpan.FromDays(7) ? end - first : TimeSpan.FromDays(7), first);
        }

        var from0 = !past || first > now ? now : now - first > ahead / 2 ? now - (ahead / 2) : first;
        List<CrossLane> lanes = [];
        foreach (var home in homes)
        {
            foreach (var patch in home.Garden is { } garden ? garden.Planters.Concat(garden.Stored).Where(p => p.Kind != PlanterKind.Flowerpot).OrderBy(p => p.Number) : Enumerable.Empty<Planter>())
            {
                if (found.TryGetValue((home.Id, patch.Number), out var spans) && spans.Where(s => s.To > from0 || s.Kind != CrossSpanKind.Harvested).ToList() is { Count: > 0 } shown)
                {
                    lanes.Add(new(home, patch, [.. shown.Select(s => s.From < from0 ? s with { From = from0 } : s)]));
                }
            }
        }

        return new(lanes, from0, now + ahead);
    }

    /// <summary>Gets a lane with neighbours put together that belong to the same plan and are of one kind.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="least">How long a stretch has to be to stand by itself.</param>
    /// <param name="whole">Whether all steps of a plan that follow each other are put together, with the one that grows.</param>
    public static IReadOnlyList<CrossSpan> Together(CrossLane lane, TimeSpan least, bool whole = false)
    {
        ArgumentNullException.ThrowIfNull(lane);
        List<CrossSpan> spans = [];
        foreach (var span in lane.Spans)
        {
            if (spans is [.., var last] && last.Use == span.Use && last.Crops == span.Crops && Fits(last, span) && span.From - last.Until < Little && (whole || last.Until - last.From < least || span.Until - span.From < least))
            {
                spans[^1] = last with { Kind = last.Kind == CrossSpanKind.Grows ? CrossSpanKind.Grows : span.Kind, Plantings = [.. last.Plantings, .. span.Plantings], To = last.To > span.To ? last.To : span.To, First = last.First < span.First ? last.First : span.First, Until = span.Until };
            }
            else
            {
                spans.Add(span);
            }
        }

        return spans;

        bool Fits(CrossSpan one, CrossSpan other) =>
            one.Kind != CrossSpanKind.IfNeeded && other.Kind != CrossSpanKind.IfNeeded
            && (one.Kind == other.Kind || (whole && one.Kind == CrossSpanKind.Grows && other.Kind == CrossSpanKind.Next));
    }

    /// <summary>Gets the days to write over it, a whole number of weeks apart where that fits.</summary>
    /// <param name="clock">The time now.</param>
    /// <param name="most">How many there's room for.</param>
    public IReadOnlyList<CrossTick> Ticks(GardenClock clock, int most)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var (first, last) = (clock.Days(From), clock.Days(To));
        var apart = new[] { 1, 2, 7, 14, 28 }.FirstOrDefault(d => (last - first) / d < Math.Max(1, most), 56);
        List<CrossTick> ticks = [];
        var month = 0;
        for (var day = -(-first / apart * apart); day <= last; day += apart)
        {
            var at = clock.Start(day);
            if (day != 0 && at >= To)
            {
                break;
            }

            // The day it begins on may have begun before it.
            if (day != 0 && at < From)
            {
                continue;
            }

            var words = clock.DayOver(day, month);
            month = day == 0 ? 0 : clock.Month(day);
            ticks.Add(new(day == 0 ? clock.Now : at, day == 0 ? "Today" : words));
        }

        return ticks;
    }

    /// <summary>Gets what a stretch says, the shorter ways last.</summary>
    /// <param name="span">The stretch.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="clock">The time now.</param>
    public static string[] WordsOf(CrossSpan span, CropNames names, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(span);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(clock);
        if (span.Kind == CrossSpanKind.IfNeeded)
        {
            return ["One more round, if needed", "If needed"];
        }

        var (first, last) = (span.Plantings[0], span.Plantings[^1]);
        var steps = first.Step == last.Step ? $"Step {first.Step}" : $"Steps {first.Step} to {last.Step}";
        var brief = first.Step == last.Step ? $"{first.Step}" : $"{first.Step} to {last.Step}";
        if (span.Kind == CrossSpanKind.Harvested)
        {
            // Crops that grew before the plan, and the first half of a patch, are only there for what's planted beside them.
            return span.Plantings.All(p => p.UpTo == 0) ? ["Partner crop", "Partner"]
                : span.Plantings.All(p => p.Got is not null && p.Gives == last.Gives)
                ? [$"{span.Plantings.Sum(p => p.Got)} of {span.Plantings.Sum(p => p.UpTo)}"]
                : span.Use.Keeps ? Crosses(span.Plantings.Sum(p => p.UpTo)) : [steps, brief];
        }

        if (span.Grows)
        {
            var (ripe, all) = (clock.Ripe(span.First), clock.Ripe(span.To));
            string[] says = [$"Ready {clock.Shortest(ripe)}", clock.Shortest(ripe)];
            return span.First <= clock.Now ? ["Ready"] : ripe == all ? says : [$"First ready {clock.Shortest(ripe)}", .. says];
        }

        if (last.Grows)
        {
            var count = span.Plantings.Sum(p => p.UpTo);
            return [$"Grow {count} {(Gardening.Crops.Find(last.Gives) is { } crop ? (count == 1 ? names.One : names.Many)(crop) : "crops")}", $"Grow {count}"];
        }

        // Nobody counts the steps of a plan without an end.
        return span.Use.Keeps ? Crosses(span.Plantings.Sum(p => p.UpTo)) : [steps, brief];

        static string[] Crosses(int count) => [count == 1 ? "1 cross" : $"{count} crosses", $"{count}"];
    }
}
