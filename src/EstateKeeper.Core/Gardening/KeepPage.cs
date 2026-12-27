using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a garden is for in a plan that keeps growing.</summary>
/// <param name="Home">The home.</param>
/// <param name="Beds">How many beds it uses there.</param>
/// <param name="Crop">What it mostly gives.</param>
/// <param name="Says">What it does, the longest way to say it in front.</param>
public sealed record KeepJob(Estate Home, int Beds, Crop Crop, IReadOnlyList<string> Says);

/// <summary>What stands in a patch of a plan that keeps growing right now, or what comes next there.</summary>
/// <param name="Name">The patch, or the flowerpots.</param>
/// <param name="Crop">The crop it gives, or null when there's nothing.</param>
/// <param name="Says">What it is, such as "4 Thavnairian Onions".</param>
/// <param name="When">When it's ready, or when it's planted.</param>
public sealed record KeepPatch(string Name, Crop? Crop, string Says, StatusText When);

/// <summary>What a week gave, and what's in the ground for it.</summary>
/// <param name="Name">The day it begins on, such as "25" or "1 Nov".</param>
/// <param name="Harvested">How many were harvested.</param>
/// <param name="Growing">How many grow and are ready then.</param>
/// <param name="Later">Whether it's still to come.</param>
public sealed record KeepWeek(string Name, int Harvested, int Growing, bool Later);

/// <summary>What the pages of a plan that keeps growing say (Renomaly approved the mock-ups, 2026-12-26).</summary>
public static class KeepPage
{
    /// <summary>What such a plan does, in two words.</summary>
    public const string Goes = "Keeps growing";

    /// <summary>What it means that it pauses by itself.</summary>
    public const string Pauses = "It goes on once you have fewer. What grows is still watered and harvested.";

    /// <summary>How many weeks its harvests are shown for.</summary>
    public const int Weeks = 12;

    // Less than this part of a garden's time isn't worth a word.
    private const double Some = 0.15;

    // The numbers that are offered to pause at. Nobody wants 23.
    private static readonly int[] Round = [5, 10, 15, 20, 25, 30, 40, 50, 75, 100, 150, 200, 300, 400, 500, 750, 999];

    /// <summary>Gets how many come in, such as "2 to 3 a week" or "about 3 a month".</summary>
    /// <param name="weekly">How many a week.</param>
    public static string Pace(double weekly)
    {
        var (count, per) = weekly >= 1 ? (weekly, "a week") : weekly * CrossFlow.Month >= 1 ? (weekly * CrossFlow.Month, "a month") : (Math.Max(1, weekly * 52), "a year");
        var (low, high) = (Math.Floor(count), Math.Ceiling(count));
        return count >= 10 ? $"{CrossPage.Nearly((long)Math.Round(count))} {per}" : count - low < Some ? $"{low} {per}" : high - count < Some ? $"{high} {per}" : $"{low} to {high} {per}";
    }

    /// <summary>Gets how many the player has when the plan pauses by itself, unless they say something else: what two months give.</summary>
    /// <param name="weekly">How many come in a week.</param>
    public static int Enough(double weekly) => Round.MinBy(n => Math.Abs(n - (weekly * 2 * CrossFlow.Month)));

    /// <summary>Gets what a way is called.</summary>
    /// <param name="kind">The way.</param>
    public static string NameOf(CrossWayKind kind) => kind switch { CrossWayKind.Cheapest => "Cheapest", CrossWayKind.Fastest => "Most a week", _ => CrossPage.NameOf(kind) };

    /// <summary>Gets what a way is, such as "Recommended", and what it's best at.</summary>
    /// <param name="choice">All of them.</param>
    /// <param name="way">The way.</param>
    public static (string Title, IReadOnlyList<string> About) Stands(CrossChoice choice, CrossWay way)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        return choice.Best is null ? ("None recommended", ["Shown: what it takes at the least", "Shown: the least it takes"])
            : CrossChoice.Same(way, choice.Best) ? ("Recommended", ["Balances harvest, cost and visits", "Balances cost and visits"])
            : (NameOf(way.Kind), way.Kind switch
            {
                CrossWayKind.Cheapest => ["Each one costs the least"],
                CrossWayKind.Fastest => ["Grows the most, for more gil each", "Grows the most"],
                _ => ["Balances harvest, cost and visits", "Balances cost and visits"],
            });
    }

    /// <summary>Gets a plan's figures: when the first harvest is, how many come after that, and what each one costs.</summary>
    /// <param name="way">The way.</param>
    /// <param name="clock">The time now.</param>
    public static IReadOnlyList<GrowFigure> Figures(CrossWay way, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(way);
        var (dates, flow) = FlowOf(way);
        var each = (long)Math.Round(flow.Each);
        return
        [
            new("First harvest", CrossPage.Range(dates, clock), Tone.Estimate),
            new("After that, about", Pace(flow.Weekly), Tone.Estimate),
            each == 0 ? new("Cost of each", "Nothing") : new("Cost of each, about", CrossPage.Nearly(each), Gil: true),
        ];
    }

    /// <summary>Gets what each garden is for, in the order they're first planted. Flowerpots only grow what's wanted (<see cref="Pots"/>).</summary>
    /// <param name="way">The way.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static IReadOnlyList<KeepJob> Jobs(CrossWay way, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(names);
        List<KeepJob> jobs = [];
        foreach (var here in FlowOf(way).Dates.Growths.Where(g => g.Patch is { Home: not null, Kind: not PlanterKind.Flowerpot }).GroupBy(g => g.Patch.Home!))
        {
            var beds = here.Sum(Takes);
            var parts = here.GroupBy(g => (g.Gives, g.Grows)).Select(g => (g.Key.Gives, g.Key.Grows, Share: g.Sum(Takes) / beds)).OrderByDescending(p => p.Share).ToList();
            var shown = parts.Where(p => p.Share >= Some).DefaultIfEmpty(parts[0]).ToList();
            var crosses = shown.Where(p => !p.Grows).Select(p => Crops.Find(p.Gives)!).ToList();
            var also = shown.Exists(p => p.Grows) ? $", and grows {names.Many(Crops.Find(shown.Find(p => p.Grows).Gives)!)}" : string.Empty;
            jobs.Add(new(
                here.Key,
                here.Select(g => g.Patch).DistinctBy(p => p.Number).Sum(p => p.Beds),
                Crops.Find(shown[0].Gives)!,
                crosses.Count == 0 ? [$"Grows the {names.Many(Crops.Find(shown[0].Gives)!)}", names.Many(Crops.Find(shown[0].Gives)!)]
                    : [$"Crosses for {Listed(crosses, names)}{also}", $"Crosses for {Brief(crosses)}{also}", $"Crosses for {Brief(crosses)}", names.Seeds(crosses[0])]));
        }

        return jobs;

        static double Takes(CrossGrowth growth) => growth.Beds.Count * (growth.To - growth.From).TotalHours;

        string Brief(List<Crop> crops) => $"{names.Seeds(crops[0])}{(crops.Count == 1 ? string.Empty : $" and {crops.Count - 1} more")}";
    }

    /// <summary>Gets what flowerpots do for such a plan, the longest way to say it in front.</summary>
    /// <param name="aim">What the player wants.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static IReadOnlyList<string> Pots(CrossAim aim, CropNames names) => [$"Grow {CrossPage.Thing(aim, names)} too", "Grow them too"];

    /// <summary>Gets why a way is recommended, how another one compares with it, or why none is and what would help.</summary>
    /// <param name="choice">The ways.</param>
    /// <param name="way">The way.</param>
    /// <param name="price">What one of what's wanted costs on the market board, or null when there are none.</param>
    public static string Why(CrossChoice choice, CrossWay way, long? price)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        var flow = FlowOf(way).Flow;
        if (choice.Best is not { } best)
        {
            var limited = choice.Limit is { } limit && limit < choice.Purse;
            var gathers = way.CanGather.Any(n => n.Offer.Costs > 0);
            var help = !limited && !gathers ? string.Empty : $" It helps to {(limited ? $"raise the limit{(gathers ? " or gather supplies yourself" : string.Empty)}" : "gather supplies yourself")}.";
            return $"It takes about {CrossPage.Nearly((long)flow.Monthly)} gil a month, and {(limited ? "your limit is" : "you have")} {CrossPage.Near(limited ? choice.Limit!.Value : choice.Purse)}.{help}";
        }

        if (!CrossChoice.Same(way, best))
        {
            var than = FlowOf(best).Flow;
            var (one, other) = (Pace(flow.Weekly), Pace(than.Weekly));
            var gil = (long)Math.Round(flow.Each - than.Each);
            var costs = Math.Abs(gil) < 100 ? "each costs about the same" : $"each costs about {CrossPage.Nearly(Math.Abs(gil))} gil {(gil < 0 ? "less" : "more")}";
            var brief = one.EndsWith(" a week", StringComparison.Ordinal) ? other.Replace(" a week", string.Empty, StringComparison.Ordinal) : other;
            return one == other ? $"About as many as with the recommended plan, and {costs}." : $"{HeaderWords.Capital(one)} instead of {brief}, and {costs}.";
        }

        var each = (long)Math.Round(flow.Each);
        return price is not { } board ? "There are none on the market board right now."
            : board > each ? $"One costs about {CrossPage.Nearly(board)} gil on the market board, so each one you grow saves about {CrossPage.Nearly(board - each)}."
            : $"One costs only about {CrossPage.Nearly(board)} gil on the market board. Buying them would be cheaper.";
    }

    /// <summary>Gets what's to be compared with the plan that's shown, such as "Cheaper, or more a week".</summary>
    /// <param name="choice">The ways.</param>
    /// <param name="way">The one that's shown.</param>
    public static IReadOnlyList<string> Others(CrossChoice choice, CrossWay way)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(way);
        List<string> others = [.. choice.Shown.Where(s => !CrossChoice.Same(s.Way, way)).Select(s => CrossChoice.Same(s.Way, choice.Best) ? "recommended" : s.Way.Kind switch { CrossWayKind.Cheapest => "cheaper", CrossWayKind.Fastest => "more a week", _ => "balanced" })];
        return others.Count == 0 ? [] : [HeaderWords.Capital(string.Join(", or ", others))];
    }

    /// <summary>Gets what's told apart between the ways under how many they give: the first harvest, what each one costs, and what a month costs.</summary>
    /// <param name="way">The way.</param>
    /// <param name="clock">The time now.</param>
    public static IReadOnlyList<(string Label, string Words)> Compares(CrossWay way, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(way);
        var (dates, flow) = FlowOf(way);
        return [("First harvest", CrossPage.Range(dates, clock)), ("Cost of each", Gil(flow.Each)), ("Cost a month", Gil(flow.Monthly))];

        static string Gil(double gil) => (long)Math.Round(gil) is > 0 and var some ? $"{CrossPage.Nearly(some)} {Housing.Gil.Coin}" : "none";
    }

    /// <summary>Gets the line at the foot of a way, such as "Two gardens, a visit a day".</summary>
    /// <param name="way">The way.</param>
    public static string About(CrossWay way)
    {
        ArgumentNullException.ThrowIfNull(way);
        var (dates, flow) = FlowOf(way);
        var homes = Math.Max(1, dates.Growths.Select(g => g.Patch.Home?.Id).Distinct().Count());
        var every = flow.Visits / 7 / homes;
        return $"{(homes == 1 ? "One garden" : $"{HeaderWords.Capital(HeaderWords.Spelled(homes))} gardens")}, {every switch { >= 0.75 => "a visit a day", >= 0.4 => "a visit every other day", _ => $"a visit every {HeaderWords.Spelled((int)Math.Round(1 / Math.Max(every, 0.01)))} days" }}";
    }

    /// <summary>Gets what the plan is likely to spend, held against the player's limit for a month.</summary>
    /// <param name="flow">How it goes.</param>
    /// <param name="limit">The most it may spend in a month.</param>
    public static StatusText Spends(CrossFlow flow, long limit)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (limit < flow.Monthly)
        {
            return new($"Likely about {CrossPage.Nearly((long)flow.Monthly)}. That's over the limit, so the plan will soon need your OK.", Tone.Attention);
        }

        // All beds are planted for the first time then.
        var more = flow.First > flow.Monthly * 1.15;
        var likely = more ? $"Likely about {CrossPage.Nearly((long)flow.First)} in the first month, then about {CrossPage.Nearly((long)flow.Monthly)}." : $"Likely about {CrossPage.Nearly((long)flow.Monthly)}.";
        return more && limit < flow.First ? new($"{likely} The first month is over the limit, so the plan will need your OK.", Tone.Attention) : new($"{likely} The plan asks you before it goes over.", Tone.Plain);
    }

    /// <summary>Gets how the supplies come in, with what the first week takes once that's known.</summary>
    /// <param name="week">What the first week takes, or null while it isn't known.</param>
    /// <param name="offers">What everything costs for the plan.</param>
    public static string Supplies(PlanStage? week, Func<uint, SeedOffer> offers)
    {
        const string List = "One shopping list for each week, never more than that ahead.";
        var first = GrowPage.FirstTrip(week, offers);
        return first.Length == 0 ? List : $"{List} {first}";
    }

    /// <summary>Gets what fertilising does for a plan: how many more it gives and what that costs.</summary>
    /// <param name="way">The way.</param>
    /// <param name="other">What it would be without Fish Meal, or with it when it has none (<see cref="CrossWays.Other"/>).</param>
    /// <param name="meal">What the game calls Fish Meal.</param>
    public static string Feeding(CrossWay way, CrossWay other, string meal)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(other);
        var (flow, than) = (FlowOf(way).Flow, FlowOf(other).Flow);
        var gil = (long)Math.Round(than.Each - flow.Each);
        var costs = Math.Abs(gil) < 100 ? string.Empty : $", and each costs about {CrossPage.Nearly(Math.Abs(gil))} gil {(gil > 0 ? "more" : "less")}";
        var gives = Math.Abs(than.Weekly - flow.Weekly) / flow.Weekly < 0.03 ? "gives about as many" : $"gives about {Math.Abs(100 * (than.Weekly - flow.Weekly) / flow.Weekly):0}% {(than.Weekly > flow.Weekly ? "more" : "fewer")}";
        return way.Meals == 0 ? $"With one {meal} for each crop at every visit, the plan {gives}{costs}."
            : $"About {CrossPage.Nearly((long)Math.Ceiling(way.Meals / 52.0))} {meal} a week, one {(way.Strategy.Feeds == CrossFeeding.Start ? "an hour in the first ten hours" : "for each crop at every visit")}. Without it the plan {gives}{costs}.";
    }

    /// <summary>Gets what one that's running is called where there's room for a word or two: how it goes.</summary>
    /// <param name="use">The plan.</param>
    public static StatusText HowItGoes(CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use.DoneAt is not null ? new("Finished", Tone.Good)
            : use.Away ? new(CrossPage.Theirs, Tone.Plain)
            : use.Asks is not null ? new("Needs your OK", Tone.Attention)
            : use.Paused ? new("Paused", Tone.Plain)
            : use.Ends ? new("Finishing", Tone.Plain)
            : use.Full ? new($"Paused at {use.Enough}", Tone.Plain)
            : use.Late is null ? new("Working it out", Tone.Plain)
            : new(Goes, Tone.Good);
    }

    /// <summary>Gets how it goes among other plans, such as "Keeps growing · Uses the beds that are left".</summary>
    /// <param name="use">The plan.</param>
    /// <param name="progress">How far it is.</param>
    /// <param name="after">Whether plans for a set number go before it.</param>
    /// <param name="clock">The time now.</param>
    public static string Now(CrossUse use, CrossProgress progress, bool after, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(clock);
        var goes = HowItGoes(use).Words;
        return use.DoneAt is { } at ? $"{goes} {clock.ShortDate(at)}"
            : use.Away ? $"{Goes} · {CrossPage.Theirs}"
            : use.Asks is not null ? $"{Goes} · {goes}"
            : use.Rests || use.Late is null || use.Paused ? goes
            : after ? $"{goes} · Uses the beds that are left"
            : $"{goes} · Next harvest {NextHarvest(use, progress, clock).Words}";
    }

    /// <summary>Gets why nothing new is planted for it and what ends that, or nothing when that's not so, or the player paused it.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string RestsBecause(CrossUse use, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use.DoneAt is not null || use.Paused ? string.Empty
            : use.Ends ? "Nothing new is planted. The plan ends once everything is harvested."
            : use.Full ? $"You have {use.Enough} {CrossPage.Thing(use.Aim, names)} or more. The plan goes on once you have fewer."
            : string.Empty;
    }

    /// <summary>Gets when the next of what's wanted is harvested: the day it's ripe, or when that's likely while none of it grows.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="progress">How far it is.</param>
    /// <param name="clock">The time now.</param>
    public static StatusText NextHarvest(CrossUse use, CrossProgress progress, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(clock);
        var ready = progress.Growing.Where(s => s.Gives == use.Target && s.Grows == use.Crops).Select(progress.ReadyAt).Where(r => r is not null).DefaultIfEmpty(null).Min();
        return ready is { } at ? at <= clock.Now ? new("Now", Tone.Good) : new(clock.Date(clock.Ripe(at)), Tone.Estimate)
            : use.Rests || use is not { Early: { } early, Late: { } late } ? new("None planned", Tone.Plain)
            : new(CrossPage.Range(early + progress.Behind, late + progress.Behind, clock), Tone.Estimate);
    }

    /// <summary>Gets how many of what's wanted grow, and are ripe or still to ripen.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="progress">How far it is.</param>
    public static int Growing(CrossUse use, CrossProgress progress)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(progress);
        return (int)Math.Round(progress.Growing.Sum(s => Gives(use, progress, s)));
    }

    /// <summary>Gets what the plan's gardens do now, patch by patch, and the flowerpots together.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="progress">How far it is.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="clock">The time now.</param>
    public static IReadOnlyList<KeepPatch> Patches(CrossUse use, CrossProgress progress, CropNames names, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(clock);
        var (growing, later) = (progress.Growing, progress.Later);
        List<CrossPatch> all = [.. use.Limits?.Homes.Select(progress.HomeOf).OfType<Estate>().SelectMany(h => (h.Garden?.Planters ?? []).Where(p => p.Kind != PlanterKind.Flowerpot).OrderBy(p => p.Number).Select(p => new CrossPatch(h, p.Kind, p.Number))) ?? []];
        List<KeepPatch> rows = [];
        foreach (var patch in all)
        {
            // The one that's ready first says when the player is needed there.
            rows.Add(Row(CrossPage.Place(patch, all), growing.FirstOrDefault(s => s.Home == patch.Home!.Id && s.Patch == patch.Number), later.FirstOrDefault(s => s.Home == patch.Home!.Id && s.Patch == patch.Number), 1));
        }

        if (use.Pots && use.Plantings.Exists(p => p.Patch < 0))
        {
            var (stand, next) = (growing.Where(s => s.Patch < 0).ToList(), later.Where(s => s.Patch < 0).ToList());
            rows.Add(Row("Flowerpots", stand.FirstOrDefault(), next.FirstOrDefault(), stand.Count > 0 ? stand.Count : next.Count));
        }

        return rows;

        KeepPatch Row(string name, CrossSowing? stands, CrossSowing? next, int times)
        {
            if ((stands ?? next) is not { } shown || Crops.Find(shown.Gives) is not { } crop)
            {
                return new(name, null, use.Rests ? "Free" : "Nothing planned this week", new(string.Empty, Tone.Plain));
            }

            var count = shown.Grows ? times * (stands is null ? shown.UpTo : stands.Parts.Sum(p => progress.Standing(p).Count * crop.YieldIn(p.Soil))) : shown.UpTo;
            var says = shown.Grows ? $"{count} {(count == 1 ? names.One : names.Many)(crop)}" : $"{names.Seeds(crop)}, {Crosses(count)}";
            if (stands is null)
            {
                var from = shown.From + progress.Behind;
                return new(name, crop, $"Next: {says}", from <= clock.Now ? new("now", Tone.Pending) : new(clock.Date(from), Tone.Pending));
            }

            return new(name, crop, says, progress.ReadyAt(stands) is not { } at ? new("not seen", Tone.Plain) : at <= clock.Now ? new("now", Tone.Good) : new(clock.Date(clock.Ripe(at)), Tone.Plain));
        }
    }

    /// <summary>Gets what the last weeks gave, and what's in the ground for the next ones, <see cref="Weeks"/> in all. A week begins on Sunday.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="progress">How far it is.</param>
    /// <param name="clock">The time now.</param>
    public static IReadOnlyList<KeepWeek> ByWeek(CrossUse use, CrossProgress progress, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(clock);
        var harvested = use.Plantings.Where(p => p.HarvestedAt is not null && p.Gives == use.Target && p.Grows == use.Crops)
            .GroupBy(p => clock.Week(p.HarvestedAt!.Value)).ToDictionary(g => g.Key, g => g.Sum(p => use.Crops ? p.Counts : p.Got ?? 0));
        var growing = progress.Growing.Where(s => Gives(use, progress, s) > 0).GroupBy(s => Math.Max(0, clock.Week(progress.ReadyAt(s) ?? s.To))).ToDictionary(g => g.Key, g => (int)Math.Round(g.Sum(s => Gives(use, progress, s))));
        var last = use.DoneAt is { } done ? clock.Week(done) : Math.Max(1, growing.Keys.DefaultIfEmpty(0).Max());
        var first = Math.Max(last - Weeks + 1, clock.Week(use.StartedAt));
        return [.. Enumerable.Range(first, Weeks).Select(n => new KeepWeek(clock.WeekFrom(n, named: n == first), harvested.GetValueOrDefault(n), growing.GetValueOrDefault(n), n > Math.Min(last, 0)))];
    }

    // How many of what's wanted something that grows is good for.
    private static double Gives(CrossUse use, CrossProgress progress, CrossSowing sowing) =>
        sowing.Gives != use.Target || sowing.Grows != use.Crops ? 0
        : sowing.Grows ? sowing.Parts.Sum(p => progress.Standing(p).Count * (Crops.Find(p.Crop)?.YieldIn(p.Soil) ?? 1))
        : sowing.Parts.Sum(p => p.Likely);

    private static (CrossDates Dates, CrossFlow Flow) FlowOf(CrossWay way) => way.Dates is { Flow: { } flow } dates ? (dates, flow) : throw new ArgumentException("It ends", nameof(way));

    private static string Crosses(int count) => count == 1 ? "1 cross" : $"{count} crosses";

    // "Royal Kukuru and Sylkis Bud Seeds": the word for seeds is said once, where the game's language puts it at the end.
    private static string Listed(List<Crop> crops, CropNames names)
    {
        List<string> seeds = [.. crops.Select(names.Seeds)];
        var last = seeds[0].LastIndexOf(' ');
        var word = last < 0 ? string.Empty : seeds[0][last..];
        return GoalWords.Listed([.. seeds.Select((s, n) => n < seeds.Count - 1 && word.Length > 0 && seeds.TrueForAll(o => o.EndsWith(word, StringComparison.Ordinal)) ? s[..^word.Length] : s)]);
    }
}
