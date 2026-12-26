using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>The words of a crossbreeding plan.</summary>
/// <param name="plan">The plan.</param>
/// <param name="clock">The time now.</param>
/// <param name="seedOf">What the game calls a crop's seeds.</param>
/// <param name="nameOf">What the game calls a crop.</param>
/// <param name="progress">How far it is when the player uses it, or null while they only look at it.</param>
public sealed class CrossPage(CrossPlan plan, GardenClock clock, Func<Crop, string> seedOf, Func<Crop, string> nameOf, CrossProgress? progress = null)
{
    /// <summary>The page's name.</summary>
    public const string Title = "Crossbreeding";

    /// <summary>Gets the plan.</summary>
    public CrossPlan Plan => plan;

    /// <summary>Gets the words on the page's picture, such as "Ten Thavnairian Onion seeds, ready around Sun 24 Jan".</summary>
    public HeaderWords Heading
    {
        get
        {
            var number = HeaderWords.Capital(HeaderWords.Spelled(plan.Wanted));
            var seeds = plan.Wanted == 1 ? "seed" : "seeds";
            var ready = clock.Date(plan.ReadyAt);
            return new(Title, $"{number} {nameOf(plan.Target)} {seeds}, ready around {ready}", $"{number} {seeds} by {ready}");
        }
    }

    /// <summary>Gets why the steps are done again, or null when once is enough.</summary>
    public string? Again => plan.Rounds == 1 ? null : $"Then {Steps}{Times}, because one round gives {HeaderWords.Counted(plan.PerRound, "seed")} at most";

    /// <summary>Gets the same for a narrow window.</summary>
    public string? AgainBriefly => plan.Rounds == 1 ? null : $"Then {Times}, for all {HeaderWords.Spelled(plan.Wanted)}";

    /// <summary>Gets the name of the list with what to get.</summary>
    public string NeedsTitle => progress is not null ? "What it still takes" : plan.Rounds == 1 ? "What it takes" : "For the first round";

    /// <summary>Gets a value indicating whether it's the plan the player uses.</summary>
    public bool InUse => progress is not null;

    /// <summary>Gets how much of that is still to get.</summary>
    public string ToGet => plan.ToGet == 0 ? "you have it all" : $"{plan.ToGet:N0} to get";

    /// <summary>Gets what a plan in use is for, such as "Ten Thavnairian Onion seeds".</summary>
    /// <param name="use">The plan.</param>
    /// <param name="nameOf">What the game calls a crop.</param>
    public static string TitleOf(CrossUse use, Func<Crop, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(nameOf);
        return $"{HeaderWords.Capital(HeaderWords.Spelled(use.Wanted))} {(Crops.Find(use.Target) is { } target ? nameOf(target) : "crossbred")} {(use.Wanted == 1 ? "seed" : "seeds")}";
    }

    /// <summary>Gets when the first step can start, or how far a plan in use is.</summary>
    public string Starts => progress is { } at ? $"{Now(at, clock)}." : plan.WaitsFor is { } patch ? $"Starts when the last bed {In(patch)} is harvested." : $"Step 1 can start now {In(plan.Steps[0].Beds[0].Patch)}.";

    /// <summary>Gets which step a plan in use is at, such as "step 2 of 4".</summary>
    public static string StepOf(CrossProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return $"step {progress.Step} of {progress.Steps}";
    }

    /// <summary>Gets how far a plan in use is, such as "Step 2 of 6 grows until Fri 1 Jan".</summary>
    /// <param name="at">The plan.</param>
    /// <param name="clock">The time now.</param>
    public static string Now(CrossProgress at, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(clock);
        return $"{HeaderWords.Capital(StepOf(at))} " + (at.Next is { } home ? $"is next: {TendPage.Press} plants it in {HomeText.Name(home)}"
            : at.GrowsUntil is { } until && until > clock.Now ? $"grows until {clock.Date(until)}"
            : "is ready to harvest");
    }

    private string Steps => plan.Steps.Count switch
    {
        1 => string.Empty,
        2 => "both steps ",
        var count => $"all {HeaderWords.Spelled(count)} steps ",
    };

    private string Times => plan.Rounds switch
    {
        2 => "once more",
        3 => "twice more",
        var rounds => $"{HeaderWords.Spelled(rounds - 1)} more times",
    };

    /// <summary>Gets the days a step takes, such as "Sat 2 to Thu 7 Jan".</summary>
    public string Dates(CrossStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return clock.Dates(step.From, step.To);
    }

    /// <summary>Gets what grows in a patch, such as "Krakka Root and Midland Cabbage".</summary>
    public string Pair(CrossBed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return $"{Name(bed.Pair.One)} and {Name(bed.Pair.Other)}";

        string Name(int crop) => Crops.Find(crop) is { } known ? nameOf(known) : "?";
    }

    /// <summary>Gets how many seeds a patch gives, such as "up to 7 seeds".</summary>
    public static string UpTo(CrossBed bed, bool brief = false)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return brief ? $"up to {bed.Patch.UpTo}" : $"up to {bed.Patch.UpTo} seeds";
    }

    /// <summary>Gets what a patch is called: its home, and which one it is when the plan's homes have more of them.</summary>
    /// <param name="patch">The patch.</param>
    /// <param name="among">The patches to choose from.</param>
    public static string Place(CrossPatch patch, IReadOnlyList<CrossPatch> among)
    {
        ArgumentNullException.ThrowIfNull(patch);
        return patch.Home is null ? HeaderWords.Capital(Any(patch))
            : among.Count(p => p.Home == patch.Home) > 1 ? $"{HomeText.Name(patch.Home)}, patch {patch.Number}"
            : HomeText.Name(patch.Home);
    }

    /// <summary>Gets what there is to know about a patch while it grows.</summary>
    /// <param name="bed">The patch.</param>
    /// <param name="soil">The soil the crosses are planted in.</param>
    public IReadOnlyList<(string Label, string Words)> About(CrossBed bed, Soil soil)
    {
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(soil);
        return
        [
            ("Each cross takes", $"{soil.CrossesIn100} times in 100"),
            ("It can also give", bed.Also.Count == 0 ? "nothing else" : GoalWords.Listed([.. bed.Also.Select(Crops.Find).OfType<Crop>().Select(seedOf)])),
            ("Water", bed.Water is { } hours ? $"every {hours.TotalHours:0} hours" : "not needed"),
        ];
    }

    /// <summary>Gets what a bed's place in the planting order says, such as "1 first".</summary>
    public static string Turn(int number, int beds) => number == 1 ? "1 first" : number == beds ? $"{number} last" : $"{number}";

    private static string In(CrossPatch patch) => patch.Home is null ? $"in {Any(patch)}" : $"in {HomeText.Name(patch.Home)}";

    private static string Any(CrossPatch patch) => $"{(patch.Kind == PlanterKind.Oblong ? "an" : "a")} {char.ToLowerInvariant(GardenPage.PatchName(patch.Kind)[0])}{GardenPage.PatchName(patch.Kind)[1..]}";
}
