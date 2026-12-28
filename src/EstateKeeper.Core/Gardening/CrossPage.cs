using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>What the game calls its crops.</summary>
/// <param name="One">One of a crop, such as "Thavnairian Onion".</param>
/// <param name="Many">More of them, such as "Thavnairian Onions".</param>
/// <param name="Seeds">Its seeds, such as "Thavnairian Onion Seeds".</param>
public sealed record CropNames(Func<Crop, string> One, Func<Crop, string> Many, Func<Crop, string> Seeds)
{
    /// <summary>Gets one of a crop as it's counted, such as "bouquet of Red Tulips" for what's called "Red Tulips".</summary>
    public Func<Crop, string> Single { get; init; } = One;

    /// <summary>Gets the kind of crop, however it's counted: "Thavnairian Onions", and "Umbrella Fig" for what comes in sprigs.</summary>
    /// <param name="crop">The crop.</param>
    public string Kind(Crop crop)
    {
        var many = Many(crop);
        return many.IndexOf(" of ", StringComparison.Ordinal) is var of and >= 0 ? many[(of + 4)..] : many;
    }

    /// <summary>Gets a value indicating whether the kind of crop is spoken of as many: "onions take", but "lavender takes".</summary>
    /// <param name="crop">The crop.</param>
    public bool Several(Crop crop)
    {
        ArgumentNullException.ThrowIfNull(crop);
        return crop.PotOnly || !Many(crop).Contains(" of ", StringComparison.Ordinal) || Kind(crop).EndsWith('s');
    }

    /// <summary>Writes the word for more of an item as its name is written: "krakka roots" beside "Krakka Root" is "Krakka Roots".</summary>
    /// <param name="many">What the game writes for more of them.</param>
    /// <param name="one">What it calls the item.</param>
    public static string Titled(string many, string one)
    {
        ArgumentNullException.ThrowIfNull(many);
        ArgumentNullException.ThrowIfNull(one);
        if (many.Length == 0)
        {
            return one;
        }

        var names = one.Split(' ');
        return string.Join(' ', many.Split(' ').Select(w => Array.Exists(names, n => n.Length > 0 && w.Length > 0 && char.IsUpper(n[0]) && string.Compare(n, 0, w, 0, 3, StringComparison.OrdinalIgnoreCase) == 0) ? char.ToUpperInvariant(w[0]) + w[1..] : w));
    }
}

/// <summary>What Gardening's plans say (Renomaly approved the mock-ups, 2026-12-25).</summary>
public static class CrossPage
{
    /// <summary>What is said of a plan that belongs to another of the player's characters.</summary>
    public const string Theirs = "Another character's plan";

    // Days that make no difference to anyone.
    private const double Same = 1.5;

    /// <summary>Gets what's wanted, such as "Ten Thavnairian Onions" or "Seven Thavnairian Onion seeds".</summary>
    /// <param name="aim">What the player wants.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string TitleOf(CrossAim aim, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(aim);
        return aim.Keeps ? HeaderWords.Capital(Thing(aim, names)) : $"{HeaderWords.Capital(HeaderWords.Spelled(aim.Wanted))} {Thing(aim, names)}";
    }

    /// <summary>Gets what a plan in use is for.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="number">Whether to write how many as a number, which is shorter.</param>
    public static string TitleOf(CrossUse use, CropNames names, bool number = false)
    {
        ArgumentNullException.ThrowIfNull(use);
        return number && !use.Keeps ? $"{use.Wanted} {Thing(use.Aim, names)}" : TitleOf(use.Aim, names);
    }

    /// <summary>Gets what's wanted without how many, such as "Thavnairian Onions".</summary>
    /// <param name="aim">What the player wants.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string Thing(CrossAim aim, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(names);
        return Crops.Find(aim.Target) is not { } crop ? "crops"
            : aim.Crops ? (aim.Wanted == 1 ? names.One : names.Many)(crop)
            : $"{names.One(crop)} {(aim.Wanted == 1 ? "seed" : "seeds")}";
    }

    /// <summary>Gets what a way leads to, such as "from seeds you can get to nine Thavnairian Onions, and one you buy".</summary>
    /// <param name="way">The way.</param>
    /// <param name="aim">What the player wants.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string LeadsTo(CrossWay way, CrossAim aim, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(aim);
        var buys = way.Strategy.BuysLast;
        var grows = aim with { Wanted = aim.Wanted - buys };
        return aim.Keeps ? $"from seeds you can get to {Thing(aim, names)}" : $"from seeds you can get to {HeaderWords.Spelled(grows.Wanted)} {Thing(grows, names)}{(buys == 0 ? string.Empty : $", and {HeaderWords.Spelled(buys)} you buy")}";
    }

    /// <summary>Gets the words for crops that are bought once the last cross is harvested, or nothing when there are none or it's their turn.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="at">How far it is.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string BuysLater(CrossUse use, CrossProgress at, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(at);
        var buys = use.Strategy.BuysLast;
        return buys == 0 || !use.Crops || !at.Crossing ? string.Empty
            : $"Buy {HeaderWords.Spelled(buys)} {Thing(use.Aim with { Wanted = buys }, names)} after the last cross.";
    }

    /// <summary>Gets the words over all plans, such as "Two plans under way, one paused".</summary>
    /// <param name="uses">The plans.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static HeaderWords Heading(IReadOnlyCollection<CrossUse> uses, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(uses);
        const string Title = "Gardening";
        var paused = uses.Count(u => u.Paused && u.DoneAt is null);
        var going = uses.Count(u => !u.Paused && u.DoneAt is null);
        var done = uses.Count - paused - going;
        if (uses.Count == 0)
        {
            return new(Title, "Nothing planned yet", "No plans yet");
        }

        if (uses.Count == 1)
        {
            var only = uses.First();
            var title = TitleOf(only, names);
            return new(Title, $"One plan{(paused > 0 ? ", paused" : done > 0 ? ", done" : string.Empty)}: {(only.Keeps ? $"{title}{(paused + done == 0 ? " keep growing" : string.Empty)}" : $"{char.ToLowerInvariant(title[0])}{title[1..]}")}", paused > 0 ? "1 plan, paused" : done > 0 ? "1 plan, done" : "1 plan");
        }

        List<(int Count, string What)> parts = [];
        parts.AddRange(new[] { (going, "under way"), (paused, "paused"), (done, "done") }.Where(p => p.Item1 > 0));
        var line = string.Join(", ", parts.Select((p, n) => $"{HeaderWords.Spelled(p.Count)}{(n == 0 ? p.Count == 1 ? " plan" : " plans" : string.Empty)} {p.What}"));
        return new(Title, HeaderWords.Capital(line), string.Join(", ", parts.Select((p, n) => n == 0 && p.What == "under way" ? $"{p.Count} {(p.Count == 1 ? "plan" : "plans")}" : $"{p.Count} {p.What}")));
    }

    /// <summary>Gets which step a plan in use is at, such as "step 4 of 6".</summary>
    /// <param name="progress">The plan.</param>
    public static string StepOf(CrossProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return StepOf(progress, progress.Step);
    }

    private static string StepOf(CrossProgress progress, int step) => step > progress.Steps ? "the last step" : $"step {step} of {progress.Steps}";

    /// <summary>Gets how far a plan in use is, such as "Step 2 of 6 · Ready 30 Dec" (Renomaly's words, 2026-12-26).</summary>
    /// <param name="use">The plan.</param>
    /// <param name="at">How far it is.</param>
    /// <param name="clock">The time now.</param>
    public static string Now(CrossUse use, CrossProgress at, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(clock);
        if (use.Keeps)
        {
            return KeepPage.Now(use, at, after: false, clock);
        }

        if (at.Done)
        {
            return $"Completed {clock.ShortDate(use.DoneAt!.Value)}";
        }

        if (use.Away)
        {
            return $"{HeaderWords.Capital(StepOf(at))} · {Theirs}";
        }

        if (use.Paused)
        {
            return $"Paused at {StepOf(at)}";
        }

        if (use.Late is null)
        {
            return "Working it out";
        }

        var step = HeaderWords.Capital(StepOf(at));
        return $"{step} · " + (use.Asks is not null || use.Fork is { Stops: true } ? "Needs your OK"

            // What can be planted now comes before what grows.
            : at.Next is { } next ? at.HomeOf(next.Home) is { } home ? $"Plant in {HomeText.Name(home)}" : "Ready to plant"
            : at.Growing is [var first, ..] ? at.ReadyAt(first) is { } ready && ready > clock.Now ? $"Ready {clock.ShortDate(clock.Ripe(ready))}" : "Ready to harvest"
            : at.Later is [var later, ..] ? $"Starts {clock.ShortDate(later.From)}"
            : "No bed for it");
    }

    /// <summary>Gets the same for a patch, or for all of a garden: which step stands there, and when that's ready. The plan's other patches may be ahead of it.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="at">How far it is.</param>
    /// <param name="clock">The time now.</param>
    /// <param name="home">The garden.</param>
    /// <param name="patch">The patch, or null for all of them there.</param>
    public static string NowAt(CrossUse use, CrossProgress at, GardenClock clock, Guid home, int? patch = null)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(clock);
        bool There(CrossSowing sowing) => sowing.Home == home && (patch is null || sowing.Patch == patch);
        if (use is { Keeps: true } or { Paused: true } or { Away: true } or { Late: null } or { Asks: not null } or { Fork.Stops: true } || at.Done || (at.Next is { } next && There(next)))
        {
            return Now(use, at, clock);
        }

        return at.Growing.FirstOrDefault(There) is { } grows ? $"{HeaderWords.Capital(StepOf(at, grows.Step))} · {(at.ReadyAt(grows) is { } ready && ready > clock.Now ? $"Ready {clock.ShortDate(clock.Ripe(ready))}" : "Ready to harvest")}"
            : at.Later.FirstOrDefault(There) is { } later ? $"{HeaderWords.Capital(StepOf(at, later.Step))} · Starts {clock.ShortDate(later.From)}"
            : Now(use, at, clock);
    }

    /// <summary>Gets when a plan is likely done, such as "13 to 24 Feb", or "Tue 12 Jan" when it's sure.</summary>
    /// <param name="dates">How it's likely to go.</param>
    /// <param name="clock">The time now.</param>
    public static string Range(CrossDates dates, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(dates);
        return Range(dates.Early, dates.Late, clock);
    }

    /// <summary>Gets the same from the two days.</summary>
    /// <param name="early">The first one.</param>
    /// <param name="late">The last one.</param>
    /// <param name="clock">The time now.</param>
    public static string Range(DateTimeOffset early, DateTimeOffset late, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.Between(early, late);
    }

    /// <summary>Gets how much of what's wanted is there, and how much of it still grows.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="progress">How far it is.</param>
    /// <param name="seeds">How many of the wanted seeds are in the bags.</param>
    public static IReadOnlyList<(string What, int Count, int Of)> Counts(CrossUse use, CrossProgress progress, int seeds)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(progress);
        if (!use.Crops)
        {
            return [("Seeds", Math.Min(seeds, use.Wanted), use.Wanted)];
        }

        // A seed in the ground was one that's done.
        var growing = progress.Growing.Where(p => p.Grows).Sum(p => progress.Standing(p).Count);
        var grown = Math.Min(use.Ready, use.Wanted);
        return
        [
            ("Seeds", Math.Min(seeds + growing + grown, use.Wanted), use.Wanted),
            ("Growing", Math.Min(growing, use.Wanted - grown), use.Wanted),
            ("Harvested", grown, use.Wanted),
        ];
    }

    /// <summary>Gets what a way is called.</summary>
    /// <param name="kind">The way.</param>
    public static string NameOf(CrossWayKind kind) => kind switch
    {
        CrossWayKind.Cheapest => "Cheapest",
        CrossWayKind.Fastest => "Fastest to grow",
        CrossWayKind.Buy => "Buy instead",
        CrossWayKind.Own => "Your strategy",
        _ => "Balanced",
    };

    /// <summary>Gets the line at the foot of a way, such as "Two gardens, a visit a day" or "Seven weeks later, 47,000 less".</summary>
    /// <param name="way">The way.</param>
    /// <param name="aim">What the player wants.</param>
    /// <param name="choice">All of them.</param>
    public static string About(CrossWay way, CrossAim aim, CrossChoice choice)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(choice);
        if (way.Kind == CrossWayKind.Buy)
        {
            return way.Works ? $"Market board, {Gil(way.Spend / Math.Max(1, way.Needs.Sum(n => n.Need)))} each" : "None on the market board";
        }

        if (way.Unpriced > 0)
        {
            return $"{HeaderWords.Capital(Kinds(way.Unpriced))} not for sale";
        }

        if (way.Kind is CrossWayKind.Cheapest or CrossWayKind.Fastest)
        {
            var other = choice[CrossWayKind.Balanced];
            if (other.Strategy.Key == way.Strategy.Key)
            {
                return $"The same as {NameOf(CrossWayKind.Balanced)}";
            }

            if (way.Strategy.Crosses.Count > 0)
            {
                var (days, gil) = (way.Dates!.Middle - other.Dates!.Middle, way.Spend - other.Spend);
                List<string> says = [];
                says.AddRange(Math.Abs(days.TotalDays) < Same ? [] : [$"{Weeks(days.Duration())} {(days > TimeSpan.Zero ? "later" : "sooner")}"]);
                says.AddRange(gil == 0 ? [] : [$"{Nearly(Math.Abs(gil))} {(gil < 0 ? "less" : "more")}"]);
                if (says.Count > 0)
                {
                    return HeaderWords.Capital(string.Join(", ", says));
                }
            }
        }

        return way.Strategy.Crosses.Count == 0 ? FromSeeds(way, aim) : $"{HeaderWords.Capital(Gardens(way))}, {Often(way)}";
    }

    // Where the seeds of a crop come from that nothing is crossed for.
    private static string FromSeeds(CrossWay way, CrossAim aim)
    {
        var seeds = way.Needs.FirstOrDefault(n => n.Crop?.Id == aim.Target);
        return seeds is null || seeds.ToGet == 0 ? "From your own seeds" : seeds.Offer.Trades ? "From traded seeds" : seeds.Offer.Costs == 0 ? "From gathered seeds" : "From bought seeds";
    }

    /// <summary>Gets what a plan says when a cross does poorly or another way would be better: what to call it, one line, and all there is to know.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static (string Title, string Line, string Text) Fork(CrossUse use, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(names);
        if (use.Fork is not { } fork || Crops.Find(fork.Gives) is not { } crop)
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        // The seeds a plan is for are counted like any others.
        var seeds = names.Seeds(crop);
        var gave = fork.Tried == 0 ? string.Empty : $"{fork.Got} of {fork.Tried} crosses gave one.";
        var usual = Math.Round(fork.Tried * CrossOutlook.Even(new(fork.One, fork.Other, use.Strategy.Crosses.GetValueOrDefault(fork.Gives)?.Gives ?? [fork.Gives]), fork.Soil, fork.Gives));
        var normally = usual > fork.Got ? $" Normally about {usual:0} would have." : string.Empty;
        if (!fork.Stops)
        {
            var what = fork.Best switch { CrossOnward.Pair => "Another pair", CrossOnward.Route => "Another route", _ => fork.Ways.Exists(Without) ? "Going on without this cross" : "Buying the rest" };
            var goes = use.Asks is null ? "The plan goes on as before until you choose." : "The plan also needs your OK, and plants nothing new until then.";
            return ("A better way from here", $"{gave} {what} would be better now.".Trim(), $"{gave}{normally} {goes}".Trim());
        }

        var stopped = "Planting and buying for this cross have stopped. Your other crops are still cared for.";
        return (fork.Got == 0 ? $"No {seeds} yet" : $"Too few {seeds}", $"{gave} Choose how this plan goes on.", $"{gave}{normally} {stopped}");
    }

    /// <summary>
    /// Gets whether a plan first asks for what it needs an OK for, such as a higher spending limit. A better way that's only a
    /// suggestion waits for that: until the player allows it the plan plants nothing, and with only the suggestion on its page
    /// it once waited for weeks without saying so (DalamudQA on PR 172).
    /// </summary>
    /// <param name="use">The plan.</param>
    public static bool AsksFirst(CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use.Asks is not null && use.Fork is not { Stops: true };
    }

    /// <summary>Gets what a way on is called.</summary>
    /// <param name="kind">The way.</param>
    public static string NameOf(CrossOnward kind) => kind switch
    {
        CrossOnward.Pair => "Cross another pair",
        CrossOnward.Route => "Take another route",
        CrossOnward.Buy => "Buy the missing seeds",
        _ => "Repeat the same cross",
    };

    /// <summary>Gets what a way on is called for a plan. Without any cross left it's the crops themselves that are bought. Where there are likely enough seeds, nothing is (DalamudQA on PR 168: "0 Nymeia Lily Seeds").</summary>
    /// <param name="use">The plan.</param>
    /// <param name="way">The way.</param>
    public static string NameOf(CrossUse use, CrossOption way)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(way);
        return Without(way) ? "Go on without this cross" : way.Kind == CrossOnward.Buy && way.Strategy.Crosses.Count == 0 && way.Strategy.BuysLast > 0 && use.Crops ? "Buy the missing crops" : NameOf(way.Kind);
    }

    /// <summary>Gets what a way on means: what's crossed or bought, what it costs from here on, when it's done, and what the player hasn't allowed.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="way">The way.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="itemName">What the game calls an item.</param>
    /// <param name="clock">The time now.</param>
    /// <param name="behind">How much later than expected it goes on by now, because it has waited for the answer.</param>
    public static string About(CrossUse use, CrossOption way, CropNames names, Func<uint, string> itemName, GardenClock clock, TimeSpan behind = default)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(itemName);
        ArgumentNullException.ThrowIfNull(clock);
        var gives = use.Fork?.Gives ?? use.Target;
        if (way.Lacks != 0)
        {
            return $"Nobody sells {itemName(way.Lacks)} right now.";
        }

        string Two(CrossRule? rule) => rule is null || Crops.Find(rule.One) is not { } one || Crops.Find(rule.Other) is not { } other ? string.Empty : $"{names.One(one)} and {names.One(other)}";
        var what = way.Kind switch
        {
            CrossOnward.Pair => $"{Two(way.Strategy.Crosses.GetValueOrDefault(gives))}, for the same seeds.",
            CrossOnward.Route => $"{Two(way.Strategy.Crosses.GetValueOrDefault(use.Target))} also give {(Crops.Find(use.Target) is { } target ? names.Seeds(target) : "the seeds")}.",
            CrossOnward.Buy => Crops.Find(gives) is not { } crop ? string.Empty
                : Without(way) ? $"You likely have enough {names.Seeds(crop)}."
                : $"{way.Buys} {(way.Strategy.Crosses.Count == 0 && way.Strategy.BuysLast > 0 && use.Crops ? way.Buys == 1 ? names.One(crop) : names.Many(crop) : names.Seeds(crop))}.",
            _ => $"{Two(way.Strategy.Crosses.GetValueOrDefault(gives))}.",
        };
        var when = way.DoneBy <= clock.Now ? "ready today" : $"ready {clock.Between(way.Early + behind, way.DoneBy + behind)}";
        List<string> beyond = [];
        if (use.Limits is { } limits)
        {
            var asks = limits.Beyond(way);
            beyond.AddRange(asks.Contains(CrossAsk.Gil) ? [$"{Near(way.Gil - limits.Gil, up: true)} over the limit. That raises it to {Gil(CrossLimits.Agreed(way.Gil))}."] : asks.Contains(CrossAsk.Dear) ? [$"Something in it costs {Gil(way.Dearest)}, over the limit for one."] : []);
            beyond.AddRange(asks.Contains(CrossAsk.Date) ? [$"Later than {clock.Date(limits.DoneBy)}, your last day."] : []);
            beyond.AddRange(asks.Contains(CrossAsk.Plan) ? ["Takes what another plan needs."] : []);
        }

        return string.Join(" ", new[] { what, $"{Near(way.Left)} gil, {when}." }.Concat(beyond));
    }

    // Whether a way leaves out the cross that did poorly and has nothing to buy for that.
    private static bool Without(CrossOption way) => way is { Kind: CrossOnward.Buy, Buys: 0, Lacks: 0 };

    /// <summary>Gets what's under the ways on: what was spent, or why none of them is recommended and what would help.</summary>
    /// <param name="use">The plan.</param>
    public static string Foot(CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        if (use.Fork is not { } fork)
        {
            return string.Empty;
        }

        var spent = $"Spent so far: {Near(fork.Spent)}{(use.Limits is { Gil: < long.MaxValue } most ? $" of {Near(most.Gil)}" : string.Empty)} gil. These are the costs from here on.";
        if (fork.Best is not null || use.Limits is not { } limits)
        {
            return spent;
        }

        var works = fork.Ways.Where(w => w.Lacks == 0).ToList();
        var over = works.Where(w => w.Gil > limits.Gil).MinBy(w => w.Gil);
        return works.Count == 0 ? "None of them is possible right now. A seed on the market board would help, or one you gather."
            : fork.Ways.TrueForAll(w => w.Kind == CrossOnward.Same) ? $"Other ways are compared once their prices are known. {spent}"
            : works.TrueForAll(w => w.Gil > limits.Gil) ? $"Every way goes over the limit, so none is recommended. The smallest step is {Near(over!.Gil - limits.Gil, up: true)} gil more. {spent}"
            : $"Every way goes beyond what you allowed, so none is recommended. {spent}";
    }

    /// <summary>Gets who goes first when plans need the same things and there aren't enough for all of them.</summary>
    /// <param name="contests">What they all need, one or more.</param>
    /// <param name="nameOf">What the game calls an item.</param>
    public static (string Title, string Line) Contest(IReadOnlyList<CrossKept> contests, Func<uint, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(contests);
        ArgumentNullException.ThrowIfNull(nameOf);
        List<int> plans = [.. contests.SelectMany(k => k.Plans.Select((p, n) => (p.Takes, n)).Where(p => p.Takes > 0).Select(p => p.n)).Distinct().Order()];
        var count = HeaderWords.Capital(HeaderWords.Spelled(plans.Count));
        var then = string.Join(", then ", plans.Skip(1).Select(p => $"to plan {p + 1}"));
        return contests is [var only]
            ? ($"{count} plans need {nameOf(only.Item)}", only.Plans[plans[0]] is var first && first.Kept >= first.Takes
                ? $"Plan {plans[0] + 1} has all it needs. New ones go {then}."
                : $"New ones go to plan {plans[0] + 1} until it has all it needs, then {then}.")
            : ($"{count} plans need the same materials", $"{GoalWords.Listed([.. contests.Select(k => nameOf(k.Item))])} go to plan {plans[0] + 1} first, then {then}.");
    }

    /// <summary>Gets when a new plan can begin, such as "Starts Sat 2 Jan, when Amberdome is harvested."</summary>
    /// <param name="dates">How it's likely to go.</param>
    /// <param name="clock">The time now.</param>
    public static string Starts(CrossDates dates, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(clock);
        if (dates.Growths is not [var first, ..])
        {
            return "Nothing left to grow.";
        }

        var where = first.Patch.Home is { } home ? HomeText.Name(home) : null;
        return first.From > clock.Now ? $"Starts {clock.Date(first.From)}{(where is null ? string.Empty : $", when {where} is harvested")}." : $"Starts now{(where is null ? string.Empty : $" in {where}")}.";
    }

    /// <summary>Gets what the last harvest gave and changed: what to call it, and what there is to say.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="homeOf">Gets the name of a home.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="clock">The time now.</param>
    public static (string Title, string Line) News(CrossUse use, Func<Guid, string?> homeOf, CropNames names, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(homeOf);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(clock);
        if (use.News is not { } news || Crops.Find(news.Gives) is not { } crop)
        {
            return (string.Empty, string.Empty);
        }

        List<string> says = [];
        var what = news.Crops ? names.Many(crop) : names.Seeds(crop);
        says.Add(news.Buys > 0 ? $"{names.Seeds(crop)} are cheap today, about {Gil(news.Each)} gil each, so {news.Buys} are bought instead of grown." :news.Got is { } got ? $"{got} of {news.UpTo} possible {what} harvested." : $"{homeOf(news.Home) ?? "A patch"} harvested.");
        if (news is { More: > 0, NextHome: { } next } && homeOf(next) is { } home)
        {
            says.Add($"{(news.More == 1 ? "One more patch" : $"{HeaderWords.Capital(HeaderWords.Spelled(news.More))} more patches, the next")} in {home}{(news.NextAt > clock.Now ? $" from {clock.Date(news.NextAt.Value)}" : string.Empty)}.");
        }
        else if (news.More < 0)
        {
            says.Add($"{(news.More == -1 ? "One patch" : $"{HeaderWords.Capital(HeaderWords.Spelled(-news.More))} patches")} fewer than planned.");
        }

        var days = Moved(use);
        says.Add(Math.Abs(days) < Same ? "Estimated completion unchanged."
            : $"Estimated completion {Days(TimeSpan.FromDays(Math.Abs(days)))} {(days > 0 ? "later" : "sooner")}.");
        return (news.Buys > 0 ? "Plan adjusted to today's prices" : news.More != 0 || Math.Abs(days) >= Same ? "Plan adjusted after harvest" : "Plan unchanged after harvest", string.Join(" ", says));
    }

    /// <summary>Gets the same item by item, held against what the player allowed.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="homeOf">Gets the name of a home.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="clock">The time now.</param>
    /// <param name="behind">How much later than expected it goes on by now (<see cref="CrossProgress.Behind"/>).</param>
    public static IReadOnlyList<TendDeed> Changes(CrossUse use, Func<Guid, string?> homeOf, CropNames names, GardenClock clock, TimeSpan behind = default)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(homeOf);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(clock);
        if (use.News is not { } news || Crops.Find(news.Gives) is not { } crop)
        {
            return [];
        }

        List<TendDeed> rows = [];
        var what = news.Crops ? names.Many(crop) : names.Seeds(crop);
        rows.Add(news.Buys > 0 ? new(crop, $"{news.Buys} {what} to buy", $"About {Gil(news.Each)} gil each today", Tone.Good) : new(crop, news.Got is { } got ? $"{got} of {news.UpTo} {what} harvested" : $"{what} harvested", $"Expected: about {Math.Max(0, Math.Round(news.Likely)):0}", Tone.Plain));
        if (news.More != 0)
        {
            var more = Math.Abs(news.More) == 1 ? "One" : HeaderWords.Capital(HeaderWords.Spelled(Math.Abs(news.More)));
            var patch = Math.Abs(news.More) == 1 ? "patch" : "patches";
            rows.Add(news.More > 0
                ? new(null, $"{more} more {patch} to plant", news is { NextHome: { } next, NextAt: { } at } && homeOf(next) is { } home ? $"Next: {home}, {(at > clock.Now ? clock.Date(at) : "now")}" : "In free beds", Tone.Pending)
                : new(null, $"{more} fewer {patch} to plant", news.Buys > 0 ? "Their seeds are bought instead" : "Harvests were better than expected", Tone.Good));
        }

        if (use.Limits is { } limits)
        {
            rows.Add(new(null, $"{Gil(news.Gil)} gil in total", $"Limit: {Gil(limits.Gil)}", news.Gil > limits.Gil ? Tone.Attention : Tone.Good));
            if (use is { Early: { } early, Late: { } late })
            {
                rows.Add(new(null, $"{(Math.Abs(Moved(use)) < Same && behind < TimeSpan.FromDays(1) ? "Still ready" : "Ready")} {clock.Between(early + behind, late + behind)}", $"Limit: {clock.Date(limits.DoneBy)}", late + behind > limits.DoneBy ? Tone.Attention : Tone.Good));
            }
        }

        return rows;
    }

    /// <summary>Gets what a plan asks the player for, item by item: what's beyond what they allowed first, and then what isn't.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="homeOf">Gets the name of a home.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="itemName">What the game calls an item.</param>
    /// <param name="clock">The time now.</param>
    /// <param name="behind">How much later than expected it goes on by now, because it has waited for the answer.</param>
    public static IReadOnlyList<TendDeed> Asks(CrossUse use, Func<Guid, string?> homeOf, CropNames names, Func<uint, string> itemName, GardenClock clock, TimeSpan behind = default)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(homeOf);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(itemName);
        ArgumentNullException.ThrowIfNull(clock);
        if (use is not { Asks: { } change, Limits: { } limits })
        {
            return [];
        }

        var beyond = limits.Beyond(change);
        List<TendDeed> rows = [];
        if (beyond.Contains(CrossAsk.Gil))
        {
            // Whoever agrees to a month's gil agrees to it for the months after that too.
            rows.Add(use.Keeps ? new(null, $"Spend up to {Gil(CrossLimits.Agreed(change.Gil))} gil a month", $"Limit now: {Gil(limits.Gil)}", Tone.Attention)
                : new(null, $"Spend up to {Gil(CrossLimits.Agreed(change.Gil))} gil", $"Likely {Near(change.Gil)}. Limit now: {Gil(limits.Gil)}", Tone.Attention));
        }

        if (beyond.Contains(CrossAsk.Dear))
        {
            rows.Add(new(null, $"Buy seeds or soil for up to {Gil(CrossLimits.Agreed(change.Dearest))} gil each", $"Limit now: {Gil(limits.Each)}", Tone.Attention));
        }

        foreach (var home in beyond.Contains(CrossAsk.Home) ? change.Homes.Except(limits.Homes) : [])
        {
            rows.Add(new(null, $"Also grow in {homeOf(home) ?? "another garden"}", "Not one of this plan's gardens", Tone.Attention));
        }

        foreach (var take in beyond.Contains(CrossAsk.Plan) ? change.Takes : [])
        {
            rows.Add(new(null, $"Take {take.Count} {itemName(take.Item)}", Crops.Find(take.From) is { } crop ? $"Reserved for {names.Many(crop)}" : "Reserved for another plan", Tone.Attention));
        }

        if (use.Keeps)
        {
            return rows;
        }

        rows.Add(change.DoneBy + behind > limits.DoneBy
            ? new(null, $"Finish {clock.Between(change.Early + behind, change.DoneBy + behind)}", $"Limit: {clock.Date(limits.DoneBy)}", Tone.Attention)
            : new(null, $"Finish by {clock.Date(change.DoneBy + behind)}", $"Limit: {clock.Date(limits.DoneBy)}", Tone.Good));
        if (!beyond.Contains(CrossAsk.Gil))
        {
            rows.Add(new(null, $"{Gil(change.Gil)} gil in total", $"Limit: {Gil(limits.Gil)}", Tone.Good));
        }

        return rows;
    }

    /// <summary>Gets what a patch is called: its home, and which one it is when the homes have more of them.</summary>
    /// <param name="patch">The patch.</param>
    /// <param name="among">The patches to choose from.</param>
    public static string Place(CrossPatch patch, IReadOnlyList<CrossPatch> among)
    {
        ArgumentNullException.ThrowIfNull(patch);
        var kind = GardenPage.PatchName(patch.Kind);
        return patch is { Kind: PlanterKind.Flowerpot, Home: { } inside } ? $"{HomeText.Name(inside)}, flowerpot {-patch.Number}"
            : patch.Home is null ? $"{(patch.Kind == PlanterKind.Oblong ? "An" : "A")} {char.ToLowerInvariant(kind[0])}{kind[1..]}"
            : among.Count(p => p.Home == patch.Home && p.Kind != PlanterKind.Flowerpot) > 1 ? $"{HomeText.Name(patch.Home)}, patch {patch.Number}"
            : HomeText.Name(patch.Home);
    }

    /// <summary>Gets what a patch can give, and what it gave the player so far.</summary>
    /// <param name="pair">The two crops.</param>
    /// <param name="gives">The crop that's wanted from them.</param>
    /// <param name="beds">How many beds can cross.</param>
    /// <param name="soil">The soil they're planted in.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static IReadOnlyList<(string Label, string Words)> CanGive(CrossPair pair, Crop gives, int beds, Soil soil, HarvestLog? log, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(pair);
        ArgumentNullException.ThrowIfNull(gives);
        ArgumentNullException.ThrowIfNull(soil);
        ArgumentNullException.ThrowIfNull(names);
        var mine = (log?.Crosses ?? []).Where(c => (c.One, c.Other) == (Math.Min(pair.One, pair.Other), Math.Max(pair.One, pair.Other))).ToList();
        var (tried, gave) = (mine.Sum(c => c.Tried), mine.Sum(c => c.Gave.GetValueOrDefault(gives.Id)));
        var also = pair.Gives.Where(g => g != gives.Id).Select(Crops.Find).OfType<Crop>().Select(names.One).ToList();
        var likely = beds * (log ?? new()).Odds()(pair, soil.Item, gives.Id);
        return
        [
            ("Any crossbred seed", $"{soil.CrossesIn100}% per bed"),
            (names.Seeds(gives), $"{soil.CrossesIn100 * pair.Share(gives.Id):0}% per bed"),
            ("Your own success rate", tried == 0 ? "nothing harvested yet" : $"{100.0 * gave / tried:0}%, {gave} of {tried}"),
            ("Otherwise it gives", also.Count > 0 ? string.Join(" or ", also) : pair.Share(gives.Id) < 1 ? "no seed" : "nothing else"),
            ($"Likely from {beds} {(beds == 1 ? "bed" : "beds")}", Likely(likely)),
        ];
    }

    /// <summary>Gets about how many seeds, such as "about 3 seeds".</summary>
    /// <param name="likely">How many on average.</param>
    public static string Likely(double likely) => Math.Round(likely) switch { < 1 => "less than one seed", 1 => "about 1 seed", var count => $"about {count:0} seeds" };

    /// <summary>Gets a number of days in words, such as "a week" or "ten days".</summary>
    /// <param name="time">The time.</param>
    public static string Days(TimeSpan time)
    {
        var days = Math.Max(1, (int)Math.Round(time.TotalDays));
        return days == 1 ? "a day" : days == 7 ? "a week" : days < 14 ? $"{HeaderWords.Spelled(days)} days" : days % 7 == 0 ? $"{HeaderWords.Spelled(days / 7)} weeks" : $"{days} days";
    }

    /// <summary>Gets the same in whole weeks from two weeks up, for comparing plans whose dates are only likely.</summary>
    /// <param name="time">The time.</param>
    public static string Weeks(TimeSpan time) => Days(time.TotalDays < 14 ? time : TimeSpan.FromDays(7 * Math.Round(time.TotalDays / 7)));

    /// <summary>Gets how much later than before a plan is done, in days.</summary>
    private static double Moved(CrossUse use) => use is { News.LateBefore: { } before, Late: { } late } ? (late - before).TotalDays : 0;

    /// <summary>Gets a sum to two figures, or three from a hundred thousand up: nobody compares ways to the last gil.</summary>
    /// <param name="gil">The gil.</param>
    public static string Nearly(long gil)
    {
        // Rounding a million to one hundred thousand is worth a whole plan.
        var step = (long)Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, Math.Abs(gil)))) - (Math.Abs(gil) < 100_000 ? 1 : 2)));
        return Gil((long)Math.Round((double)gil / step) * step);
    }

    /// <summary>Gets what's likely to be spent, to the nearest thousand when it's more than ten of them.</summary>
    /// <param name="gil">The gil.</param>
    /// <param name="up">Whether it's never made smaller than it is.</param>
    public static string Near(long gil, bool up = false) => Gil(gil < 10_000 ? gil : (gil + (up ? 999 : 500)) / 1_000 * 1_000);

    private static string Gil(long gil) => gil.ToString("N0", CultureInfo.InvariantCulture);

    private static string Gardens(CrossWay way)
    {
        var count = way.Dates!.Growths.Select(g => g.Patch.Home?.Id).Distinct().Count();
        return count <= 1 ? "one garden" : $"{HeaderWords.Spelled(count)} gardens";
    }

    // How often the player has to be at one of the gardens.
    private static string Often(CrossWay way)
    {
        var homes = Math.Max(1, way.Dates!.Growths.Select(g => g.Patch.Home?.Id).Distinct().Count());
        return GrowPage.VisitsADay(way) ?? (way.Dates.Visits / homes / Math.Max(1, way.Dates.Days)) switch { >= 0.75 => "a visit a day", >= 0.4 => "a visit every other day", _ => $"{way.Visits} visits" };
    }

    private static string Kinds(int count) => count == 1 ? "one kind" : $"{HeaderWords.Spelled(count)} kinds";
}
