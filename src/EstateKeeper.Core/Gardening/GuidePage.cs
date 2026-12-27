using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a suggestion says.</summary>
/// <param name="Title">What to do.</param>
/// <param name="Why">Why that helps.</param>
/// <param name="Gain">What it's worth, such as "6 days sooner".</param>
/// <param name="Of">What gains that, longest first, such as "for your onions".</param>
/// <param name="Does">What its button says.</param>
/// <param name="Brief">All of it in a sentence, for Today.</param>
public sealed record AdviceWords(string Title, string Why, string Gain, IReadOnlyList<string> Of, string Does, string Brief);

/// <summary>The words of the Guide about the player's own gardens (Renomaly approved the mock-ups, 2026-12-26).</summary>
public static class GuidePage
{
    /// <summary>Gets what a suggestion says.</summary>
    /// <param name="advice">The suggestion.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="itemName">What it calls its items.</param>
    public static AdviceWords Says(GardenAdvice advice, CropNames names, Func<uint, string> itemName)
    {
        ArgumentNullException.ThrowIfNull(advice);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(itemName);
        var home = HomeText.Name(advice.Home);
        var (gain, of) = Gains(advice, names);
        switch (advice.Kind)
        {
            case AdviceKind.Beds or AdviceKind.Pots:
                var pots = advice.Kind == AdviceKind.Pots;
                var what = pots ? "flowerpot" : "bed";
                var one = advice.Count == 1;
                var title = $"Use the {(one ? $"empty {what}" : $"{HeaderWords.Spelled(advice.Count)} empty {what}s")} in {home}";
                var empty = advice.Days == 0 ? advice.Whole ? "Nothing grows there now." : one ? "It's empty." : "They're empty."
                    : advice.Whole ? $"Nothing has grown there for {CrossPage.Days(TimeSpan.FromDays(advice.Days))}." : $"{(one ? "It's" : "They've")} been empty for {CrossPage.Days(TimeSpan.FromDays(advice.Days))}.";
                var them = one ? "it" : "them";
                return advice.Use is { } use
                    ? new(title, $"{empty} {PlanOf(use, names)} can {(use.Strategy.Crosses.Count > 0 && !use.Keeps ? "cross seeds" : "grow")} in {them} too.", gain, of, $"Add {them} to the plan", $"With {(one ? $"its empty {what}" : $"its {HeaderWords.Spelled(advice.Count)} empty {what}s")} {Then(advice, names)}")
                    : pots ? new(title, $"{empty} Every crop grows in a flowerpot, and so do flowers for your vases.", gain, of, "Choose a crop", $"{empty} Every crop grows in a flowerpot, and so do flowers for your vases.")
                    : new(title, $"{empty} A growing plan finds a crop for {them}, with its seeds and soil.", gain, of, "Create growing plan", $"{empty} A growing plan finds a crop for {them}, with its seeds and soil.");

            case AdviceKind.Patch:
                var (size, has, room) = advice.Yard;
                var price = advice.Gil is { } gil ? $" for {CrossPage.Near(gil)} gil" : string.Empty;
                return new(
                    has == 0 ? $"Place a garden patch at {home}" : $"Place another garden patch at {home}",
                    $"A {size.ToString().ToLowerInvariant()} house has room for {HeaderWords.Spelled(room)}, and yours has {(has == 0 ? "none" : HeaderWords.Spelled(has))}. A {itemName(GrowPage.DeluxePatch)} adds {HeaderWords.Spelled(advice.Count)} beds{price}.",
                    gain,
                    of,
                    "Add one to Shopping",
                    advice.Gain is null ? $"A {itemName(GrowPage.DeluxePatch)} adds {HeaderWords.Spelled(advice.Count)} beds{price}." : $"With {HeaderWords.Spelled(advice.Count)} more beds {Then(advice, names)}");

            case AdviceKind.Larger when advice is { Old: { } old, Here: true }:
                var bags = $"Your {itemName(GrowPage.DeluxePatch)} is in your bags, with {Instead(old)}. {SwapWhen(advice)}";
                return new($"Swap {(Others(advice) ? "a" : "the")} {KindOf(old)} patch at {home}", bags, gain, of, "How to swap it", bags);

            case AdviceKind.Larger when advice.Old is { } old:
                var deluxe = itemName(GrowPage.DeluxePatch);
                var paid = advice.Gil is { } each ? $" and costs {CrossPage.Near(each)} gil" : string.Empty;
                return new(
                    $"Replace {(Others(advice) ? "a" : "the")} {KindOf(old)} patch at {home}",
                    $"A {advice.Yard.Size.ToString().ToLowerInvariant()} house has room for {(advice.Yard.Room == 1 ? "one patch" : $"{HeaderWords.Spelled(advice.Yard.Room)} patches")}. A {deluxe} has {Instead(old)}{paid}. {SwapWhen(advice)}",
                    gain,
                    of,
                    "Add one to Shopping",
                    advice.Gain is null ? $"A {deluxe} has {Instead(old)}{paid}." : $"With {Instead(old)} {Then(advice, names)}");

            case AdviceKind.Harvest:
                var waited = $"Ripe crops in {home} waited {WaitOf(advice.Waited)} on average, and nothing new grows in a bed until then.";
                return new("Harvest sooner", waited, gain, of, "Turn on the reminder", waited);

            default:
                var meal = itemName(TendPlan.Fertilizer);
                var costs = advice.Gil is { } day ? $"costs about {CrossPage.Nearly(day)} gil a day at the Material Supplier in your district" : "makes them ready sooner";
                var growing = $"{HeaderWords.Capital(HeaderWords.Spelled(advice.Count))} {(advice.Count == 1 ? "crop is" : "crops are")} growing.";
                return new("Fertilise when you water", $"{growing} One {meal} for each, once a day, {costs}.", gain, of, "Turn on Fertilise", $"{growing} With one {meal} a day each is ready sooner.");
        }
    }

    /// <summary>
    /// Gets what a choice means for the player's own gardens, or null when there's nothing to say about it yet. "Suggested for
    /// you" is only there for something that would help and isn't chosen.
    /// </summary>
    /// <param name="choice">The choice.</param>
    /// <param name="facts">What it follows from.</param>
    /// <param name="on">Whether it's on.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="itemName">What it calls its items.</param>
    public static (string Title, string Words)? ForYou(GardenChoice choice, AdviceFacts facts, bool on, CropNames names, Func<uint, string> itemName)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(itemName);
        const string Yours = "For your gardens";
        var suggested = on ? Yours : "Suggested for you: on";
        var gardens = facts.Homes.Where(h => h.Garden is not null).ToList();
        var growing = gardens.SelectMany(h => h.Garden!.Planters).SelectMany(p => p.Beds).Where(b => b is { Growing: not null, Look: BedLook.Well or BedLook.Wilting } && b.ReadyAt - facts.Now > FishMeal.LeastLeft).Select(b => b.Growing!).ToList();
        switch (choice)
        {
            case GardenChoice.Fertilise when growing.Count > 0:
                var (longest, shortest) = (growing.MaxBy(c => c.GrowHours)!, growing.MinBy(c => c.GrowHours)!);
                var cost = facts.MealGil is { } each ? $", about {CrossPage.Nearly(each * growing.Count)} gil" : string.Empty;
                var also = longest.GrowHours - shortest.GrowHours < 24 ? string.Empty : $", and {names.Many(shortest)} about {Hours(GardenAdvices.SoonerBy(shortest, CrossFeeding.Daily))}";
                return (suggested, $"{HeaderWords.Capital(HeaderWords.Spelled(growing.Count))} {(growing.Count == 1 ? "crop is" : "crops are")} growing. Each round would use {growing.Count} {itemName(TendPlan.Fertilizer)}{cost}. With one round a day {names.Many(longest)} are ready about {Hours(GardenAdvices.SoonerBy(longest, CrossFeeding.Daily))} sooner{also}.");

            case GardenChoice.Ready when facts.Space.Homes.Sum(h => h.Waits) is >= GardenAdvices.LeastHarvests and var waits:
                var wait = TimeSpan.FromHours(facts.Space.Homes.Sum(h => h.Waited.TotalHours) / waits);
                return (wait >= GardenAdvices.WaitsLong ? suggested : Yours, wait.TotalHours < 1 ? "You harvest your crops as soon as they're ripe." : $"Your ripe crops waited {WaitOf(wait)} on average in the last {HeaderWords.Counted(facts.Space.Days, "day")}.");

            case GardenChoice.EmptyBeds when gardens.SelectMany(h => h.Garden!.Planters).SelectMany(p => p.Beds).Count(b => b.Look == BedLook.Empty) is > 0 and var empty:
                return (suggested, $"{HeaderWords.Capital(HeaderWords.Spelled(empty))} of your beds and flowerpots {(empty == 1 ? "is" : "are")} empty now.");

            case GardenChoice.OnePerGarden when gardens.Count > 0 && gardens.Max(h => h.Garden!.Planters.Sum(p => p.Beds.Count)) is > 1 and var most:
                return (suggested, $"Your largest garden holds {HeaderWords.Spelled(most)} crops. Without this, each of them has a reminder of its own.");

            case (GardenChoice.BeforeWilting or GardenChoice.Water) when growing.Where(c => c.WiltHours is not null).MinBy(c => c.WiltHours) is { WiltHours: { } hours } thirsty:
                return (hours <= 24 ? suggested : Yours, $"{names.Many(thirsty)} grow in your gardens. They need water every {hours} hours.");

            default:
                return null;
        }
    }

    /// <summary>Gets what a home's garden has, such as "8 beds, 2 flowerpots".</summary>
    /// <param name="home">The home.</param>
    public static string Has(HomeSpace home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return string.Join(", ", new[] { home.Beds == 0 ? null : HeaderWords.Counted(home.Beds, "bed"), home.Pots == 0 ? null : HeaderWords.Counted(home.Pots, "flowerpot") }.OfType<string>());
    }

    /// <summary>Gets a share in words, such as "94%". What's little is never none, and what's nearly all isn't all.</summary>
    /// <param name="share">The share, from 0 to 1.</param>
    public static string Percent(double share) => string.Create(CultureInfo.InvariantCulture, $"{share switch { <= 0 => 0, >= 1 => 100, _ => Math.Clamp(Math.Round(share * 100, MidpointRounding.AwayFromZero), 1, 99) }:0}%");

    /// <summary>Gets a number of hours in words, such as "12 hours".</summary>
    /// <param name="hours">The hours.</param>
    public static string Hours(double hours) => hours >= 36 ? HeaderWords.Counted((int)Math.Round(hours / 24), "day") : HeaderWords.Counted(Math.Max(1, (int)Math.Round(hours)), "hour");

    // What it's worth, and to what.
    private static (string Gain, IReadOnlyList<string> Of) Gains(GardenAdvice advice, CropNames names)
    {
        if (advice is { Gain: { } gain, Use: { } use })
        {
            IReadOnlyList<string> of = use.Crops && Crops.Find(use.Target) is { } crop ? [$"for your {names.Many(crop)}", $"for your {LastOf(names.Many(crop))}"] : ["for your seeds"];
            return use.Keeps ? (string.Create(CultureInfo.InvariantCulture, $"{Math.Round(gain.Weekly, 1):0.#} more a week"), of) : ($"{HeaderWords.Counted((int)Math.Round(gain.Days), "day")} sooner", of);
        }

        return advice.Kind switch
        {
            AdviceKind.Harvest => (HeaderWords.Counted((int)advice.More, "more harvest"), ["a month"]),
            AdviceKind.Fertilise when advice.Sooner is { } sooner => ($"{Hours(sooner.Hours)} sooner", [$"for your {names.Many(sooner.Crop)}", $"for your {LastOf(names.Many(sooner.Crop))}"]),
            AdviceKind.Pots => (HeaderWords.Counted(advice.Count, "more flowerpot"), ["to grow in"]),
            _ => (HeaderWords.Counted(advice.Count, "more bed"), ["to grow in"]),
        };
    }

    // "your onions would be ready about 6 days sooner."
    private static string Then(GardenAdvice advice, CropNames names)
    {
        var (use, gain) = (advice.Use!, advice.Gain);
        var what = use.Crops && Crops.Find(use.Target) is { } crop ? $"your {names.Many(crop)}" : "your seeds";
        return gain is null ? $"{what} would be ready sooner."
            : use.Keeps ? string.Create(CultureInfo.InvariantCulture, $"you'd get about {Math.Round(gain.Weekly, 1):0.#} more a week.")
            : $"{what} would be ready about {HeaderWords.Counted((int)Math.Round(gain.Days), "day")} sooner.";
    }

    // "Your plan for ten Thavnairian Onions"
    private static string PlanOf(CrossUse use, CropNames names) => use.Keeps
        ? $"Your plan that keeps growing {CrossPage.Thing(use.Aim, names)}"
        : $"Your plan for {HeaderWords.Spelled(use.Wanted)} {CrossPage.Thing(use.Aim, names)}";

    /// <summary>Gets what a garden's page says once the player has the larger patch: when to swap them, and what to know about it.</summary>
    /// <param name="advice">The suggestion (<see cref="GardenAdvices.LargerFor"/>).</param>
    /// <param name="clock">The time now.</param>
    /// <param name="itemName">What the game calls an item.</param>
    public static (string Title, string Text) Swap(GardenAdvice advice, GardenClock clock, Func<uint, string> itemName)
    {
        ArgumentNullException.ThrowIfNull(advice);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(itemName);
        var old = advice.Old!;
        var bags = $"Your {itemName(GrowPage.DeluxePatch)} is in your bags.";
        var patch = StoreNote.Called(advice.Home, old);
        return advice.Free is not { } free ? ($"Swap {patch} after the next harvest", bags)
            : free > TimeSpan.Zero ? ($"Swap {patch} {(clock.Days(clock.Now + free) == 0 ? "today" : $"on {clock.Date(clock.Now + free)}")}", $"{bags} All crops in the {KindOf(old)} one are ready then, so none are lost.")
            : ($"Time to swap {patch}", old.Beds.TrueForAll(b => b.Look == BedLook.Empty) ? $"{bags} Nothing grows in the {KindOf(old)} one." : $"{bags} Harvest the {KindOf(old)} one first.");
    }

    /// <summary>Gets what the Guide says while it has nothing to suggest. Beds that nobody has looked at yet aren't said to be in good use (DalamudQA on PR 165).</summary>
    /// <param name="homes">The player's homes.</param>
    public static string Nothing(IEnumerable<Estate> homes)
    {
        ArgumentNullException.ThrowIfNull(homes);
        var gardens = homes.Where(h => h.Garden is { Any: true }).ToList();
        if (gardens.Count == 0)
        {
            return "EstateKeeper doesn't know a garden of yours yet. Once it does, you'll find suggestions here.";
        }

        var beds = gardens.SelectMany(h => h.Garden!.Planters.SelectMany(p => p.Beds.Select(b => (b.Look, Unclicked: h.Garden!.Unclicked(p, b))))).ToList();
        var unseen = beds.Count(b => b.Look == BedLook.Unseen);
        return unseen == 0 ? beds.Exists(b => b.Look is BedLook.Empty or BedLook.Dead) ? "Nothing to suggest right now." : "Nothing to suggest. Your gardens are in good use."
            : unseen < beds.Count ? "Nothing to suggest so far. EstateKeeper doesn't know all of your beds yet: click each crop once."
            : beds.Exists(b => b.Unclicked) ? "EstateKeeper doesn't know how your crops are doing yet. Click each one once, and you'll find suggestions here."
            : $"EstateKeeper hasn't seen what grows in your {(gardens.Count == 1 ? "garden" : "gardens")} yet. After your next visit, you'll find suggestions here.";
    }

    /// <summary>Gets what a patch is called by its kind, such as "round".</summary>
    /// <param name="planter">The patch.</param>
    public static string KindOf(Planter planter)
    {
        ArgumentNullException.ThrowIfNull(planter);
        return planter.Kind.ToString().ToLowerInvariant();
    }

    // Whether there are more patches of the kind that a larger one replaces.
    private static bool Others(GardenAdvice advice) => advice.Home.Garden!.Planters.Count(p => p.Kind == advice.Old!.Kind) > 1;

    private static string Instead(Planter old) => $"{HeaderWords.Spelled(Garden.BedsIn(PlanterKind.Deluxe))} beds instead of {HeaderWords.Spelled(old.Beds.Count)}";

    private static string SwapWhen(GardenAdvice advice) => advice.Free is not { } free ? "Swap them after the next harvest."
        : free <= TimeSpan.Zero ? "Swap them now, while nothing grows in it."
        : $"Swap them once the crops there are harvested, {(free.TotalDays < 1 ? "within a day" : $"in about {CrossPage.Days(free)}")}.";

    private static string WaitOf(TimeSpan time) => time.TotalHours < 36 ? $"{time.TotalHours:0} hours" : CrossPage.Days(time);

    // The game's names end with what the crop is: "Thavnairian Onions" are onions.
    private static string LastOf(string name) => name.Split(' ')[^1].ToLowerInvariant();
}
