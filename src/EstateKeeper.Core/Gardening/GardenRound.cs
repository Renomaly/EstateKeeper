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

/// <summary>What was done in a garden today, whoever did it.</summary>
/// <param name="Home">The home.</param>
/// <param name="Water">How many crops were watered.</param>
/// <param name="Harvest">How many beds were harvested.</param>
/// <param name="Plant">How many were planted.</param>
public sealed record GardenDone(Estate Home, int Water, int Harvest, int Plant)
{
    /// <summary>Gets a value indicating whether anything was done.</summary>
    public bool Any => Water + Harvest + Plant > 0;

    /// <summary>Gets it in words, such as "Watered 4, harvested 1".</summary>
    public string Words => !Any ? string.Empty : HeaderWords.Capital(string.Join(", ", new[]
    {
        Water > 0 ? $"watered {Water}" : null,
        Harvest > 0 ? $"harvested {Harvest}" : null,
        Plant > 0 ? $"planted {Plant}" : null,
    }.OfType<string>()));

    /// <summary>Gets what was done at a home today. The beds and the harvests say it, so nothing has to be ticked off.</summary>
    /// <param name="home">The home.</param>
    /// <param name="clock">The time now.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    public static GardenDone Of(Estate home, GardenClock clock, HarvestLog? log)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(clock);
        bool Today(DateTimeOffset? at) => at is { } time && clock.Days(time) == 0;
        List<(Planter Planter, Bed Bed)> beds = [.. home.Garden?.Planters.SelectMany(p => p.Beds.Select(b => (p, b))) ?? []];
        int Count(Func<Bed, DateTimeOffset?> done) => beds.Count(b => done(b.Bed) is { } at && Today(b.Planter.Really(at)));
        return new(
            home,
            Count(b => b.WateredAt == b.PlantedAt ? null : b.WateredAt),
            log?.Latest.Where(h => h.Home == home.Id && Today(h.At)).Sum(h => h.Beds) ?? 0,
            Count(b => b.PlantedAt));
    }
}

/// <summary>
/// The round through all gardens that need the player, the most urgent one first (Renomaly approved the mock-ups,
/// 2026-12-25). Players don't have to do all of it: each garden can be tended alone.
/// </summary>
public static class GardenRound
{
    /// <summary>Gets the round's name, such as "Tonight's round".</summary>
    /// <param name="clock">The time now.</param>
    /// <param name="byHand">Whether the player does it all themselves: then it's a list of tasks.</param>
    public static string Title(GardenClock clock, bool byHand = false)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return $"{HeaderWords.Capital(clock.Today)}'s {(byHand ? "tasks" : "round")}";
    }

    /// <summary>Gets the gardens of the round, in the order they're visited.</summary>
    /// <param name="gardens">The homes with a garden.</param>
    /// <param name="toDo">Gets what there is to do at a home.</param>
    /// <param name="later">Gets how many beds a home's plans would plant if the round got their supplies first, and whether those are gathered and not only bought. Null when it gets none.</param>
    public static IReadOnlyList<GardenStop> Stops(IEnumerable<HomeGarden> gardens, Func<Estate, IReadOnlyList<TendStep>> toDo, Func<Estate, (int Beds, bool Gathers)>? later = null)
    {
        ArgumentNullException.ThrowIfNull(toDo);
        return
        [
            .. from garden in GardenList.Sorted(gardens)
               let steps = toDo(garden.Home)
               let supplies = later?.Invoke(garden.Home) ?? default
               let jobs = Say(garden.Page, steps, supplies.Beds, supplies.Gathers)
               where jobs.Length > 0
               select new GardenStop(garden.Home, garden.Page, jobs, Why(garden.Page)),
        ];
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

        return page.Counts.Ready > 0 ? new("ready", Tone.Good) : page.Counts.Dead > 0 ? new("dead crops", Tone.Lost) : new("free beds", Tone.Plain);
    }

    /// <summary>Says what there is to do in a garden, such as "Water 4, harvest 1, plant 2" or "Harvest both flowerpots".</summary>
    /// <param name="page">The garden.</param>
    /// <param name="steps">What there is to do.</param>
    /// <param name="later">How many more beds are planted once the round has their supplies.</param>
    /// <param name="gathers">Whether some of those are gathered, and not only bought.</param>
    public static string Say(GardenPage page, IReadOnlyList<TendStep> steps, int later = 0, bool gathers = false)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(steps);
        if (later > 0)
        {
            var now = steps.Count == 0 ? string.Empty : Say(page, steps);
            var then = $"plant {later}{(now.Contains("lant ", StringComparison.Ordinal) ? " more" : string.Empty)} after {(gathers ? "gathering" : "shopping")}";
            return now.Length == 0 ? HeaderWords.Capital(then) : $"{now}, {then}";
        }

        int Count(TendJob job) => steps.Count(s => s.Job == job);
        var (water, harvest, plant, clear) = (Count(TendJob.Water), Count(TendJob.Harvest), Count(TendJob.Plant), Count(TendJob.Clear));
        var looks = Count(TendJob.Look);
        if (looks > 0 && page.Garden.Checking)
        {
            // The player asked for it, so it's said beside the rest.
            var rest = Promise(water, harvest, plant, clear);
            return $"{(rest.Length == 0 ? "Check" : $"{rest}, check")} {Looked()}";
        }

        return looks > 0 && water + harvest + plant + clear == 0 ? $"Look at {Looked()} again"
            : water + plant + clear == 0 && harvest > 0 && harvest == page.Spots.Count(s => s.Pot) && steps.All(s => s.Pot) && harvest > 1 ? harvest == 2 ? "Harvest both flowerpots" : $"Harvest {harvest} flowerpots"
            : water + harvest + plant + clear == 0 && steps.Count > 0 ? $"Fertilise {HeaderWords.Counted(steps.Count, "crop")}"
            : Promise(water, harvest, plant, clear);

        string Looked() => HeaderWords.Counted(looks, steps.Where(s => s.Job == TendJob.Look).All(s => s.Pot) ? "flowerpot" : "bed");
    }

    /// <summary>Says where the player has to go for work that waits on the other side of the door, such as flowerpots while they stand in the yard.</summary>
    /// <param name="steps">What there is to do there.</param>
    public static string OtherSide(IReadOnlyList<TendStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.All(s => s.Pot) ? "The flowerpots are indoors. Go inside to start it." : "The garden is outdoors. Go outside to start it.";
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
    public static string Promise(int water, int harvest, int plant, int clear = 0) => string.Join(", ", new[]
    {
        water > 0 ? $"water {water}" : null,
        harvest > 0 ? $"harvest {harvest}" : null,
        clear > 0 ? water + harvest + plant > 0 ? $"remove {clear} dead" : $"remove {HeaderWords.Counted(clear, "dead crop")}" : null,
        plant > 0 ? $"plant {plant}" : null,
    }.OfType<string>()) is { Length: > 0 } words ? HeaderWords.Capital(words) : string.Empty;
}
