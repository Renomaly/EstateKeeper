using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// What a plan says about the outdoor storeroom: that one of its patches is there, or when it helps to store one, for a pause
/// that's longer than its crops can go without water, or because another patch can take its place between two stages
/// ("Storing a patch", specification approved by Renomaly, 2026-12-26).
/// </summary>
/// <param name="Title">What it's about.</param>
/// <param name="Text">What to know about it.</param>
/// <param name="Home">The home.</param>
/// <param name="Planter">The patch that could be stored, or null when it's about patches that are.</param>
public sealed record StoreNote(string Title, string Text, Estate Home, Planter? Planter)
{
    // For less, moving two patches isn't worth it.
    private static readonly TimeSpan WorthMoving = TimeSpan.FromDays(3);

    /// <summary>Gets what a plan says about it now, the most important first.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="progress">How far it is.</param>
    /// <param name="clock">The time now.</param>
    /// <param name="another">Whether the player has another garden patch that could take a place.</param>
    public static IReadOnlyList<StoreNote> For(CrossUse use, CrossProgress progress, GardenClock clock, bool another)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(clock);
        if (progress.Done)
        {
            return [];
        }

        var places = progress.Patches.Select(p => (Home: progress.HomeOf(p.Home), Planter: progress.PlanterOf(p.Home, p.Patch))).Where(p => p.Home is not null && p.Planter is not null).ToList();
        var here = places.Where(p => !p.Home!.Garden!.Stored.Contains(p.Planter!)).ToList();
        List<StoreNote> notes = [.. places.Except(here).GroupBy(p => p.Home!).Select(g => Away(progress, g.Key, [.. g.Select(p => p.Planter!).OrderBy(p => p.Number)], clock))];
        if (use.Paused)
        {
            if (DryAt(progress, clock.Now) is { } dry)
            {
                notes.Add(new("Pausing for longer?", $"Its crops need water by {clock.Date(dry.At)}. In the outdoor storeroom they need none, and they don't grow.", dry.Home, dry.Planter));
            }

            return notes;
        }

        foreach (var (home, planter) in another ? here : [])
        {
            // Without crops in it, other seeds can go into the patch itself.
            if (planter!.Beds.Exists(b => b.Growing is not null) && !Storeroom.Grows(planter, clock.Now) && NeededAt(progress, home!, planter) is { } at && at - clock.Now >= WorthMoving)
            {
                notes.Add(new($"Nothing grows in {Called(home!, planter)} until {clock.Date(at)}", "You have another garden patch. Store this one with its crops, and grow something else in the other one until then.", home!, planter));
                break;
            }
        }

        return notes;
    }

    /// <summary>Gets which patch of a plan needs water first and by when, or null when none does.</summary>
    /// <param name="progress">How far the plan is.</param>
    /// <param name="now">The time now.</param>
    public static (Estate Home, Planter Planter, DateTimeOffset At)? DryAt(CrossProgress progress, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return progress.Patches.Where(p => !progress.Stored(p.Home, p.Patch) && progress.PlanterOf(p.Home, p.Patch) is not null)
            .Select(p => (Home: progress.HomeOf(p.Home)!, Planter: progress.PlanterOf(p.Home, p.Patch)!))
            .Select(p => (p.Home, p.Planter, At: p.Planter.Beds.Where(b => Storeroom.Grows(b, now)).Min(b => BedReading.Of(b, now).WaterBy)))
            .Where(p => p.At is not null).OrderBy(p => p.At).Select(p => ((Estate, Planter, DateTimeOffset)?)(p.Home, p.Planter, p.At!.Value)).FirstOrDefault();
    }

    /// <summary>Gets how a patch is called in a sentence, such as "patch 2", or "the patch" when the home has no other.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    public static string Called(Estate home, Planter planter)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(planter);
        return Alone(home) ? "the patch" : $"patch {planter.Number}";
    }

    /// <summary>Says that a home's patches are in the storeroom, or nothing when none is.</summary>
    /// <param name="home">The home.</param>
    public static string Line(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Garden is { Stored.Count: > 0 } garden ? Line(home, [.. garden.Stored.OrderBy(p => p.Number)]) : string.Empty;
    }

    /// <summary>Says the same as briefly as it can be, such as "Patch 1 stored".</summary>
    /// <param name="home">The home, with at least one stored patch.</param>
    public static string Brief(Estate home)
    {
        ArgumentNullException.ThrowIfNull(home);
        return home.Garden!.Stored is [var only] ? $"{(Alone(home) ? "Patch" : $"Patch {only.Number}")} stored" : $"{home.Garden.Stored.Count} patches stored";
    }

    /// <summary>Gets what a stored patch's card in its garden says.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    /// <param name="clock">The time now.</param>
    public static (string Title, string Text) Of(Estate home, Planter planter, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(clock);
        var crops = planter.Beds.Count(b => b.Growing is not null && b.Look != BedLook.Dead);
        var since = planter.Rests is [.., var rest] ? clock.Date(rest.From) : string.Empty;
        var them = crops == 1 ? ("doesn't", "needs") : ("don't", "need");
        return (Line(home, [planter]),
            $"Since {since}, {(crops == 0 ? "without crops." : $"with {HeaderWords.Counted(crops, "crop")}. {(crops == 1 ? "It" : "They")} {them.Item1} grow there and {them.Item2} no water.")}");
    }

    private static string Line(Estate home, IReadOnlyList<Planter> stored) =>
        stored.Count == 1 ? $"{HeaderWords.Capital(Called(home, stored[0]))} is in the storeroom" : $"Patches {string.Join(", ", stored.SkipLast(1).Select(p => p.Number))} and {stored[^1].Number} are in the storeroom";

    // Whether a home has no other patch, stored ones included.
    private static bool Alone(Estate home) => home.Garden!.Planters.Concat(home.Garden.Stored).Count(p => p.Kind != PlanterKind.Flowerpot) == 1;

    // When the plan plants in a patch next, or null when it doesn't.
    private static DateTimeOffset? NeededAt(CrossProgress progress, Estate home, Planter planter) => progress.Later.FirstOrDefault(s => (s.Home, s.Patch) == (home.Id, planter.Number))?.From;

    private static StoreNote Away(CrossProgress progress, Estate home, IReadOnlyList<Planter> stored, GardenClock clock)
    {
        var one = stored.Count == 1;
        var it = one ? "it's" : "they're";
        var moves = stored.Any(p => Storeroom.Grows(p, clock.Now));
        var needed = stored.Select(p => NeededAt(progress, home, p)).Min();
        return new(Line(home, stored),
            moves ? $"The plan's dates move along until {it} back at {HomeText.Name(home)}."
            : needed > clock.Now ? $"The plan needs {(one ? "it" : "them")} at {HomeText.Name(home)} again on {clock.Date(needed.Value)}."
            : $"The plan goes on there once {it} back at {HomeText.Name(home)}.",
            home, null);
    }
}
