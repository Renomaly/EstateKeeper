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
    // Days that make no difference to anyone.
    private const double Same = 1.5;

    /// <summary>Gets what's wanted, such as "Ten Thavnairian Onions" or "Seven Thavnairian Onion seeds".</summary>
    /// <param name="aim">What the player wants.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string TitleOf(CrossAim aim, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(aim);
        return $"{HeaderWords.Capital(HeaderWords.Spelled(aim.Wanted))} {Thing(aim, names)}";
    }

    /// <summary>Gets what a plan in use is for.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="number">Whether to write how many as a number, which is shorter.</param>
    public static string TitleOf(CrossUse use, CropNames names, bool number = false)
    {
        ArgumentNullException.ThrowIfNull(use);
        return number ? $"{use.Wanted} {Thing(use.Aim, names)}" : TitleOf(use.Aim, names);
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
            var title = TitleOf(uses.First(), names);
            return new(Title, $"One plan{(paused > 0 ? ", paused" : done > 0 ? ", done" : string.Empty)}: {char.ToLowerInvariant(title[0])}{title[1..]}", paused > 0 ? "1 plan, paused" : done > 0 ? "1 plan, done" : "1 plan");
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
        return progress.Step > progress.Steps ? "the last step" : $"step {progress.Step} of {progress.Steps}";
    }

    /// <summary>Gets how far a plan in use is, such as "Step 2 of 6 · Ready 30 Dec" (Renomaly's words, 2026-12-26).</summary>
    /// <param name="use">The plan.</param>
    /// <param name="at">How far it is.</param>
    /// <param name="clock">The time now.</param>
    public static string Now(CrossUse use, CrossProgress at, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(clock);
        if (at.Done)
        {
            return $"Completed {clock.ShortDate(use.DoneAt!.Value)}";
        }

        if (use.Paused)
        {
            return $"Paused at {StepOf(at)}";
        }

        var step = HeaderWords.Capital(StepOf(at));
        return $"{step} · " + (use.Asks is not null ? "Needs your OK"

            // What can be planted now comes before what grows.
            : at.Next is { } next ? at.HomeOf(next) is { } home ? $"Plant in {HomeText.Name(home)}" : "Ready to plant"
            : at.Growing is [var first, ..] ? at.ReadyAt(first) is { } ready && ready > clock.Now ? $"Ready {clock.ShortDate(clock.Ripe(ready))}" : "Ready to harvest"
            : at.Later is [var later, ..] ? $"Starts {clock.ShortDate(later.From)}"
            : "No bed for it");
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
        var grown = Math.Min(use.Grown, use.Wanted);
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
        CrossWayKind.Supplies => "Use my supplies",
        CrossWayKind.Fastest => "Fastest to grow",
        CrossWayKind.Buy => "Buy instead",
        _ => "Cheapest overall",
    };

    /// <summary>Gets the line at the foot of a way, such as "Six steps, three kinds to gather".</summary>
    /// <param name="way">The way.</param>
    /// <param name="aim">What the player wants.</param>
    public static string About(CrossWay way, CrossAim aim)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(aim);
        if (way.Kind == CrossWayKind.Buy)
        {
            return way.Works ? $"Market board, {Gil(way.Spend / aim.Wanted)} each" : "None on the market board";
        }

        var steps = way.Route.Count == 0 ? "No crossing" : way.Steps == 1 ? "One step" : $"{HeaderWords.Capital(HeaderWords.Spelled(way.Steps))} steps";
        return way.Unpriced > 0 ? $"{steps}, {Kinds(way.Unpriced)} not for sale"
            : way.Route.Count == 0 && aim.Crops ? $"{steps}, grown from bought seeds"
            : way.Gathers > 0 ? $"{steps}, {Kinds(way.Gathers)} to gather"
            : way.ToGet == 0 ? $"{steps}, all materials owned"
            : steps;
    }

    /// <summary>Gets why a way is recommended, and what to do in a hurry, or nothing.</summary>
    /// <param name="choice">The ways.</param>
    /// <param name="aim">What the player wants.</param>
    public static (string Why, string Hurry) Advice(CrossChoice choice, CrossAim aim)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(aim);
        if (choice.Best is not { } best)
        {
            return (string.Empty, string.Empty);
        }

        var buy = choice[CrossWayKind.Buy];
        var (it, them) = aim.Wanted == 1 ? ("one", "it") : (HeaderWords.Spelled(aim.Wanted), "them");
        if (best.Kind == CrossWayKind.Buy)
        {
            if (choice.All.Count == 1)
            {
                return ("they can't be grown from available seeds.", string.Empty);
            }

            var saves = choice[CrossWayKind.Cheapest] is var cheap && buy.Full > cheap.Full;
            return ($"growing {them} yourself {(saves ? $"saves only {About(buy.Full - cheap.Full)} gil" : $"costs {About(cheap.Full - buy.Full)} gil more")} and takes {Days(cheap.Dates!.Middle - cheap.From)}.", string.Empty);
        }

        List<string> why = [];
        if (buy.Works)
        {
            why.Add($"it costs about {About(buy.Full - best.Full)} gil less than buying {it}");
        }

        var (cheapest, supplies, fastest) = (choice[CrossWayKind.Cheapest], choice[CrossWayKind.Supplies], choice[CrossWayKind.Fastest]);
        if (best.Kind == CrossWayKind.Fastest)
        {
            why.Add($"is ready {Days(cheapest.Dates!.Middle - best.Dates!.Middle)} before {NameOf(CrossWayKind.Cheapest)}");
        }
        else if (supplies.Dates!.Middle - best.Dates!.Middle is { TotalDays: >= Same } later)
        {
            why.Add($"is ready {Days(later)} before {NameOf(CrossWayKind.Supplies)}");
        }
        else if (!buy.Works)
        {
            why.Add("it costs the least, and there are none on the market board");
        }

        if (!buy.Works && why is [var only] && only.StartsWith("is ", StringComparison.Ordinal))
        {
            why[0] = $"it {only}";
        }

        // Faster than the recommended way: buying, unless growing from bought seeds saves something worth the days.
        var hurry = string.Empty;
        if (buy.Works && fastest.Full > best.Full && fastest.Full >= buy.Full * 0.9)
        {
            hurry = $"Buying is fastest: {NameOf(CrossWayKind.Fastest)} {(fastest.Full < buy.Full ? $"saves only {About(buy.Full - fastest.Full)} gil" : "costs even more")} and takes {Days(fastest.Dates!.Middle - fastest.From)}.";
        }
        else if (best.Kind != CrossWayKind.Fastest && best.Dates!.Middle - fastest.Dates!.Middle is { TotalDays: >= Same } sooner)
        {
            hurry = $"{NameOf(CrossWayKind.Fastest)} is ready {Days(sooner)} sooner, for {About(fastest.Full - best.Full)} gil more.";
        }

        return ($"{string.Join(", and ", why)}.", hurry);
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
        says.Add(news.Got is { } got ? $"{got} of {news.UpTo} possible {what} harvested." : $"{homeOf(news.Home) ?? "A patch"} harvested.");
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
        return (news.More != 0 || Math.Abs(days) >= Same ? "Plan adjusted after harvest" : "Plan unchanged after harvest", string.Join(" ", says));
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
        rows.Add(new(crop, news.Got is { } got ? $"{got} of {news.UpTo} {what} harvested" : $"{what} harvested", $"Expected: about {Math.Max(0, Math.Round(news.Likely)):0}", Tone.Plain));
        if (news.More != 0)
        {
            var more = Math.Abs(news.More) == 1 ? "One" : HeaderWords.Capital(HeaderWords.Spelled(Math.Abs(news.More)));
            var patch = Math.Abs(news.More) == 1 ? "patch" : "patches";
            rows.Add(news.More > 0
                ? new(null, $"{more} more {patch} to plant", news is { NextHome: { } next, NextAt: { } at } && homeOf(next) is { } home ? $"Next: {home}, {(at > clock.Now ? clock.Date(at) : "now")}" : "In free beds", Tone.Pending)
                : new(null, $"{more} fewer {patch} to plant", "Harvests were better than expected", Tone.Good));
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
            rows.Add(new(null, $"Spend {Gil(change.Gil)} gil", $"{Gil(change.Gil - limits.Gil)} over the limit", Tone.Attention));
        }

        if (beyond.Contains(CrossAsk.Dear))
        {
            rows.Add(new(null, $"Buy seeds or soil for {Gil(change.Dearest)} gil each", $"Limit: {Gil(limits.Each)}", Tone.Attention));
        }

        foreach (var home in beyond.Contains(CrossAsk.Home) ? change.Homes.Except(limits.Homes) : [])
        {
            rows.Add(new(null, $"Also grow in {homeOf(home) ?? "another garden"}", "Not one of this plan's gardens", Tone.Attention));
        }

        foreach (var take in beyond.Contains(CrossAsk.Plan) ? change.Takes : [])
        {
            rows.Add(new(null, $"Take {take.Count} {itemName(take.Item)}", Crops.Find(take.From) is { } crop ? $"Reserved for {names.Many(crop)}" : "Reserved for another plan", Tone.Attention));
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
        return patch.Home is null ? $"{(patch.Kind == PlanterKind.Oblong ? "An" : "A")} {char.ToLowerInvariant(kind[0])}{kind[1..]}"
            : among.Count(p => p.Home == patch.Home) > 1 ? $"{HomeText.Name(patch.Home)}, patch {patch.Number}"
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
        var likely = beds * (log ?? new()).Chance(soil)(pair, gives.Id);
        return
        [
            ("Any crossbred seed", $"{soil.CrossesIn100}%"),
            (names.Seeds(gives), $"{soil.CrossesIn100 * pair.Share(gives.Id):0}%"),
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

    /// <summary>Gets how much later than before a plan is done, in days.</summary>
    private static double Moved(CrossUse use) => use is { News.LateBefore: { } before, Late: { } late } ? (late - before).TotalDays : 0;

    // Nobody compares ways to the last gil.
    private static string About(long gil)
    {
        var step = (long)Math.Pow(10, Math.Max(0, Math.Floor(Math.Log10(Math.Max(1, Math.Abs(gil)))) - 1));
        return Gil((long)Math.Round((double)gil / step) * step);
    }

    private static string Gil(long gil) => gil.ToString("N0", CultureInfo.InvariantCulture);

    private static string Kinds(int count) => count == 1 ? "one kind" : $"{HeaderWords.Spelled(count)} kinds";
}
