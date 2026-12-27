using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>Where a new plan can go among the others.</summary>
public enum CrossPlace
{
    /// <summary>After all others: it gets the beds, seeds and soil that they leave.</summary>
    After,

    /// <summary>Before all others.</summary>
    Before,

    /// <summary>Only in gardens that no other plan uses.</summary>
    Apart,
}

/// <summary>
/// Says what another order of the plans changes, before anything moves: "Players should be able to prioritise, pause or
/// reorder competing plans" (Renomaly, 2026-12-26).
/// </summary>
public static class CrossOrder
{
    /// <summary>Gets how many days later than before a plan is done, less than none for sooner, or null when one of the two isn't known.</summary>
    /// <param name="was">Its dates before.</param>
    /// <param name="now">Its dates now.</param>
    public static int? Later(CrossDates? was, CrossDates? now) => was is null || now is null ? null : (int)Math.Round((now.Early - was.Early).TotalDays);

    /// <summary>Gets that in words, such as "14 days sooner".</summary>
    /// <param name="days">How many days later, or null when nobody knows.</param>
    public static (string Words, Tone Tone) Shift(int? days) => days switch
    {
        null => (string.Empty, Tone.Plain),
        0 => ("Same date", Tone.Plain),
        < 0 => ($"{Days(-days.Value)} sooner", Tone.Good),
        _ => ($"{Days(days.Value)} later", Tone.Attention),
    };

    /// <summary>Gets the name of a place for a new plan, such as "Before Thavnairian Onions".</summary>
    /// <param name="place">The place.</param>
    /// <param name="others">The plans that are under way.</param>
    /// <param name="apart">The gardens that no plan uses.</param>
    /// <param name="names">What the game calls its crops.</param>
    public static string NameOf(CrossPlace place, IReadOnlyList<CrossUse> others, IReadOnlyCollection<Estate> apart, CropNames names)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(apart);
        var them = others is [var only] ? CrossPage.Thing(only.Aim, names) : "the other plans";
        return place switch
        {
            CrossPlace.After => $"After {them}",
            CrossPlace.Before => $"Before {them}",
            _ => $"Only in {GoalWords.Listed([.. apart.Select(h => HomeText.Name(h))])}",
        };
    }

    /// <summary>Gets what a place means, such as "Starts 13 Feb · Completed 6 to 17 Mar".</summary>
    /// <param name="place">The place.</param>
    /// <param name="dates">How the plan is likely to go there, or null when it can't.</param>
    /// <param name="others">The plans that are under way, and how many days later each of them is done.</param>
    /// <param name="names">What the game calls its crops.</param>
    /// <param name="clock">The time now.</param>
    public static string About(CrossPlace place, CrossDates? dates, IReadOnlyList<(CrossUse Use, int? Later)> others, CropNames names, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(clock);
        if (dates is null)
        {
            return "Not possible with these patches";
        }

        var first = dates.Growths is [var growth, ..] && growth.From > clock.Now ? $"Starts {clock.ShortDate(growth.From)}" : "Starts now";
        var done = $"Ready {CrossPage.Range(dates, clock)}";
        var delayed = others.Where(o => o.Later > 0).ToList();
        return place switch
        {
            CrossPlace.After => $"{first} · {done}",
            CrossPlace.Apart => $"Shares no beds · {done}",
            _ => $"{first} · {done} · " + delayed switch
            {
                [] => "Delays no other plan",
                [var one] => $"{CrossPage.Thing(one.Use.Aim, names)} {Days(one.Later!.Value)} later",
                _ => $"Other plans up to {Days(delayed.Max(o => o.Later!.Value))} later",
            },
        };
    }

    /// <summary>Gets the seeds and soils a plan gets when it goes sooner.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="was">What's kept for the plans before.</param>
    /// <param name="now">What's kept for them then.</param>
    public static IReadOnlyList<(uint Item, int Count)> Items(CrossUse use, CrossShares was, CrossShares now)
    {
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(now);
        return [.. now.Kept.Select(k => (k.Item, Count: Kept(now, k.Item) - Kept(was, k.Item))).Where(k => k.Count > 0)];

        int Kept(CrossShares shares, uint item) => shares.Kept.FirstOrDefault(k => k.Item == item) is { } kept && shares.Plans.ToList().FindIndex(p => p.Use == use) is >= 0 and var n ? kept.Plans[n].Kept : 0;
    }

    /// <summary>Gets the patches a plan gets when it goes sooner, and from when on.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="was">What each plan plants before, in any order.</param>
    /// <param name="now">What each plan plants then.</param>
    public static IReadOnlyList<(CrossPatch Patch, DateTimeOffset From)> Patches(CrossUse use, IReadOnlyList<(CrossUse Use, CrossDates? Dates)> was, IReadOnlyList<(CrossUse Use, CrossDates? Dates)> now)
    {
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(now);
        var before = First(was);
        return
        [
            .. from patch in First(now)
               where patch.Value.Use == use && before.TryGetValue(patch.Key, out var had) && had.Use != use
               orderby patch.Value.Growth.From
               select (patch.Value.Growth.Patch, patch.Value.Growth.From),
        ];

        // Who plants a patch next.
        static Dictionary<(Guid?, int), (CrossUse Use, CrossGrowth Growth)> First(IReadOnlyList<(CrossUse Use, CrossDates? Dates)> plans) => plans
            .SelectMany(p => (p.Dates?.Growths ?? []).Select(g => (p.Use, Growth: g)))
            .GroupBy(g => (g.Growth.Patch.Home?.Id, g.Growth.Patch.Number))
            .ToDictionary(g => g.Key, g => g.MinBy(p => p.Growth.From));
    }

    /// <summary>Gets all of that in one line, such as "4 Royal Kukuru Seeds, 12 Grade 3 Thanalan Topsoil and Frostlantern from Fri 22 Jan", or an empty text when nothing changes hands.</summary>
    /// <param name="items">The seeds and soils.</param>
    /// <param name="patches">The patches, and from when on.</param>
    /// <param name="itemName">What the game calls an item.</param>
    /// <param name="clock">The time now.</param>
    public static string Gets(IReadOnlyList<(uint Item, int Count)> items, IReadOnlyList<(CrossPatch Patch, DateTimeOffset From)> patches, Func<uint, string> itemName, GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(patches);
        ArgumentNullException.ThrowIfNull(itemName);
        ArgumentNullException.ThrowIfNull(clock);
        List<CrossPatch> all = [.. patches.Select(p => p.Patch)];
        return GoalWords.Listed(
        [
            .. items.Select(i => $"{i.Count} {itemName(i.Item)}"),
            .. patches.Select(p => $"{CrossPage.Place(p.Patch, all)}{(p.From > clock.Now ? $" from {clock.Date(p.From)}" : string.Empty)}"),
        ]);
    }

    private static string Days(int days) => days == 1 ? "1 day" : $"{days} days";
}
