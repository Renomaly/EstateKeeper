using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Gardening;

/// <summary>One garden of a round.</summary>
/// <param name="Home">The home.</param>
/// <param name="Page">Its garden.</param>
/// <param name="Jobs">What there is to do, such as "Water 4, harvest 1, plant 2".</param>
/// <param name="When">Why now: "dies in 38m", "wilts in 50m" or "ready".</param>
public sealed record GardenStop(Estate Home, GardenPage Page, string Jobs, StatusText When);

/// <summary>
/// The round through all gardens that need the player, the most urgent one first (Renomaly approved the mock-ups,
/// 2026-12-25). Players don't have to do all of it: each garden can be tended alone.
/// </summary>
public static class GardenRound
{
    /// <summary>Gets the round's name, such as "Tonight's round".</summary>
    public static string Title(GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return $"{HeaderWords.Capital(clock.Today)}'s round";
    }

    /// <summary>Gets the gardens of the round, in the order they're visited.</summary>
    /// <param name="gardens">The homes with a garden.</param>
    /// <param name="toDo">Gets what Tend the garden has to do at a home, or null while the player does it by hand.</param>
    public static IReadOnlyList<GardenStop> Stops(IEnumerable<HomeGarden> gardens, Func<Estate, IReadOnlyList<TendStep>>? toDo = null)
    {
        List<GardenStop> stops = [];
        foreach (var (home, page) in GardenList.Sorted(gardens))
        {
            var jobs = toDo is null
                ? Promise(page.Counts.ToWater, page.Counts.Ready, 0)
                : toDo(home) is { Count: > 0 } steps ? Say(page, steps) : string.Empty;
            if (jobs.Length > 0)
            {
                stops.Add(new(home, page, jobs, Why(page)));
            }
        }

        return stops;
    }

    /// <summary>Says why a garden needs the player now, in a few words.</summary>
    /// <param name="page">The garden.</param>
    public static StatusText Why(GardenPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Counts.ToWater > 0)
        {
            var dying = page.Counts.Wilting > 0;
            var left = (dying ? page.Spots.Where(s => s.Reading.State == BedState.Wilting).Min(s => s.Reading.DiesAt) : page.WaterBy) - page.Clock.Now;
            return new(left is { } time && time > TimeSpan.Zero ? $"{(dying ? "dies" : "wilts")} in {PlaceNotes.Left(time)}" : dying ? "wilting" : "water now", dying ? Tone.Lost : Tone.Attention);
        }

        return page.Counts.Ready > 0 ? new("ready", Tone.Good) : new("free beds", Tone.Plain);
    }

    /// <summary>Says what there is to do in a garden, such as "Water 4, harvest 1, plant 2" or "Harvest both flowerpots".</summary>
    /// <param name="page">The garden.</param>
    /// <param name="steps">What there is to do.</param>
    public static string Say(GardenPage page, IReadOnlyList<TendStep> steps)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(steps);
        int Count(TendJob job) => steps.Count(s => s.Job == job);
        var (water, harvest, plant) = (Count(TendJob.Water), Count(TendJob.Harvest), Count(TendJob.Plant));
        var looks = Count(TendJob.Look);
        return looks > 0 ? $"Look at {HeaderWords.Counted(looks, "bed")} again"
            : water + plant == 0 && harvest > 0 && harvest == page.Spots.Count(s => s.Pot) && steps.All(s => s.Pot) && harvest > 1 ? harvest == 2 ? "Harvest both flowerpots" : $"Harvest {harvest} flowerpots"
            : water + harvest + plant == 0 && steps.Count > 0 ? $"Fertilise {HeaderWords.Counted(steps.Count, "crop")}"
            : Promise(water, harvest, plant);
    }

    /// <summary>Says where a round goes that begins where the player stands, such as "Here first, then Hanami House", the longest way first.</summary>
    /// <param name="others">The other homes, in the order they're visited.</param>
    public static IReadOnlyList<string> HereFirst(IReadOnlyList<string> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        var named = others.Count switch { 0 => null, 1 => others[0], 2 => $"{others[0]} and {others[1]}", _ => $"{others[0]} and {others.Count - 1} more" };
        return named is null ? [] : [$"Here first, then {named}", $"Here first, then {others.Count} more"];
    }

    /// <summary>Says the same from the numbers alone.</summary>
    /// <param name="water">How many crops to water.</param>
    /// <param name="harvest">How many to harvest.</param>
    /// <param name="plant">How many beds to plant.</param>
    public static string Promise(int water, int harvest, int plant) => string.Join(", ", new[]
    {
        water > 0 ? $"water {water}" : null,
        harvest > 0 ? $"harvest {harvest}" : null,
        plant > 0 ? $"plant {plant}" : null,
    }.OfType<string>()) is { Length: > 0 } words ? HeaderWords.Capital(words) : string.Empty;
}
