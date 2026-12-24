using System.Globalization;

namespace EstateKeeper.Core.Planning;

/// <summary>Whether the player's submitted entries are already in the reported entry count.</summary>
public enum CountedChoice
{
    /// <summary>Work it out: an entry is counted when the count was reported after the entry was recorded.</summary>
    Auto,

    /// <summary>All submitted entries are already in the count.</summary>
    Yes,

    /// <summary>None of them are in the count yet.</summary>
    No,
}

/// <summary>The player's own entries on one plot.</summary>
/// <param name="Submitted">Entries already submitted (from different characters, or a Free Company).</param>
/// <param name="Planned">More entries the player still plans to make.</param>
/// <param name="SubmittedCounted">How many of the submitted entries the reported count already includes.</param>
public sealed record YourEntries(int Submitted, int Planned, int SubmittedCounted)
{
    /// <summary>Gets no entries.</summary>
    public static YourEntries None { get; } = new(0, 0, 0);

    /// <summary>Gets every entry the player will have once the planned ones are made.</summary>
    public int Total => Math.Max(0, Submitted) + Math.Max(0, Planned);

    /// <summary>Builds the player's entries, working out how many are counted from <paramref name="choice"/>.</summary>
    /// <param name="submittedAt">When each submitted entry was recorded.</param>
    /// <param name="planned">More entries planned.</param>
    /// <param name="choice">Whether the submitted entries are in the count.</param>
    /// <param name="countReportedAt">When the count was reported, if known.</param>
    public static YourEntries From(IReadOnlyCollection<DateTimeOffset> submittedAt, int planned, CountedChoice choice, DateTimeOffset? countReportedAt)
    {
        ArgumentNullException.ThrowIfNull(submittedAt);
        var counted = choice switch
        {
            CountedChoice.Yes => submittedAt.Count,
            CountedChoice.No => 0,
            _ => countReportedAt is { } at ? submittedAt.Count(s => s <= at) : 0,
        };
        return new YourEntries(submittedAt.Count, Math.Max(0, planned), counted);
    }
}

/// <summary>
/// Lottery odds. Each plot draws one winner uniformly from all entries, so with k of the N entries the chance is
/// k / N. Entries on different plots are independent draws.
/// </summary>
public static class LotteryOdds
{
    /// <summary>Gets the entries by other players in a reported count, never counting the player's own twice.</summary>
    public static int OthersIn(int reported, YourEntries yours)
    {
        ArgumentNullException.ThrowIfNull(yours);
        return Math.Max(0, reported - Math.Clamp(yours.SubmittedCounted, 0, yours.Submitted));
    }

    /// <summary>Gets the chance of winning with <paramref name="yours"/> entries against <paramref name="others"/> other entries.</summary>
    public static double Chance(double others, int yours) => yours <= 0 ? 0 : yours / (Math.Max(0, others) + yours);

    /// <summary>
    /// Gets the chance of winning averaged over every possible final count of other entries, weighted by how likely
    /// each is. This is the true chance given the projection; it differs from the chance at the likely count, because
    /// odds fall faster on a quiet plot than they rise on a busy one.
    /// </summary>
    public static double Expected(IEnumerable<(int Final, double Chance)> othersAtClose, int yours)
    {
        ArgumentNullException.ThrowIfNull(othersAtClose);
        var total = 0.0;
        var weight = 0.0;
        foreach (var (final, chance) in othersAtClose)
        {
            total += chance * Chance(final, yours);
            weight += chance;
        }

        return weight <= 0 ? 0 : total / weight;
    }

    /// <summary>Gets the chance that at least one of several independent entries wins.</summary>
    public static double AtLeastOne(IEnumerable<double> chances)
    {
        ArgumentNullException.ThrowIfNull(chances);
        return 1.0 - chances.Aggregate(1.0, (miss, p) => miss * (1.0 - Math.Clamp(p, 0, 1)));
    }
}

/// <summary>
/// The one place chances, counts and ages are formatted, so odds read the same everywhere in EstateKeeper. Use these
/// rather than formatting a probability by hand.
/// </summary>
public static class OddsFormat
{
    /// <summary>
    /// Formats a chance: "6.7%" under 10%, "25%" above, "&lt;0.1%" for tiny chances and "&gt;99%" near the top.
    /// "100%" is kept for real certainty (<paramref name="certain"/>), so a very likely win never reads as guaranteed.
    /// </summary>
    public static string Percent(double p, bool certain = false)
    {
        p = Math.Clamp(p, 0, 1);
        return p >= 1 && certain ? "100%"
            : p > 0.99 ? ">99%"
            : p >= 0.1 ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(p * 100):0}%")
            : p >= 0.001 ? string.Create(CultureInfo.InvariantCulture, $"{p * 100:0.0}%")
            : p > 0 ? "<0.1%" : "0%";
    }

    /// <summary>
    /// Formats the chance "if entries closed now". With nobody else entered it reads "Currently uncontested" while entries
    /// are open (anyone can still enter), and "100%" only once entries have closed with the player the sole entrant.
    /// </summary>
    public static string Current(double p, bool entriesOpen) =>
        p >= 1 ? (entriesOpen ? "Currently uncontested" : "100%") : Percent(p);

    /// <summary>
    /// Formats the odds on a live count as "1 in 12 (8.3%)", or "Currently uncontested" when nobody else has entered.
    /// When <paramref name="includesYou"/> is true the count already includes the player's entry; otherwise theirs would be one more.
    /// </summary>
    public static string OneIn(int entries, bool includesYou)
    {
        var others = Math.Max(0, includesYou ? entries - 1 : entries);
        if (others == 0)
        {
            return "Currently uncontested";
        }

        var total = others + 1;
        return string.Create(CultureInfo.InvariantCulture, $"1 in {total} ({Percent(LotteryOdds.Chance(others, 1))})");
    }

    /// <summary>Formats a range of chances such as "2.2–3.3%", or one value when both ends read the same.</summary>
    public static string PercentRange(double low, double high)
    {
        if (low > high)
        {
            (low, high) = (high, low);
        }

        var a = Percent(low);
        var b = Percent(high);
        return a == b ? a : a.StartsWith('<') || b.StartsWith('>') ? $"{a} to {b}" : $"{a.TrimEnd('%')}–{b}";
    }

    /// <summary>
    /// Formats a range of chances for the middle of a sentence, such as "8 to 14%", or one value when both ends read the
    /// same. Next to a whole number, the lower end is one as well.
    /// </summary>
    public static string Between(double low, double high)
    {
        if (low > high)
        {
            (low, high) = (high, low);
        }

        var to = Percent(high);
        var from = high >= 0.1 && low is >= 0.01 and < 0.1 ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(low * 100):0}%") : Percent(low);
        return from == to ? to : $"{from.TrimEnd('%')} to {to}";
    }

    /// <summary>Formats a count range such as "30–45", or "30" when both ends are equal.</summary>
    public static string CountRange(int low, int high) => low == high ? low.ToString(CultureInfo.InvariantCulture) : string.Create(CultureInfo.InvariantCulture, $"{Math.Min(low, high)}–{Math.Max(low, high)}");

    /// <summary>Formats a count's age: "just now", "4 minutes ago", "2 hours ago", "3 days ago".</summary>
    public static string Ago(TimeSpan age)
    {
        if (age < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        static string Unit(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
        return age.TotalHours < 1 ? $"{Unit((int)(age.TotalMinutes + 1e-6), "minute")} ago"
            : age.TotalDays < 2 ? $"{Unit((int)(age.TotalHours + 1e-6), "hour")} ago"
            : $"{Unit((int)(age.TotalDays + 1e-6), "day")} ago";
    }

    /// <summary>
    /// Formats when somebody last saw a plot at its placard, in fewer and fewer words: "observed 2 days ago", "observed 2d
    /// ago", "2d ago". It is "observed" on every page (Renomaly, 2026-12-24); the player's own things are "seen", and prices
    /// "updated".
    /// </summary>
    /// <param name="age">How long ago it was.</param>
    /// <param name="last">Whether that was before this lottery, so it's the last anybody knows: "last observed 2 days ago".</param>
    public static IReadOnlyList<string> Observed(TimeSpan age, bool last = false)
    {
        var brief = Short(age);
        string[] ways = [.. age.TotalDays >= 2 ? [$"observed {Ago(age)}"] : Array.Empty<string>(), $"observed {brief}"];
        return [.. last ? ways.Select(w => "last " + w) : [], .. last ? ways.TakeLast(1) : ways, brief];
    }

    /// <summary>Formats a count's age briefly for compact rows: "4m ago", "2h ago", "3d ago".</summary>
    public static string Short(TimeSpan age) =>
        age < TimeSpan.FromMinutes(1) ? "just now" : age.TotalHours < 1 ? $"{(int)(age.TotalMinutes + 1e-6)}m ago" : age.TotalDays < 2 ? $"{(int)(age.TotalHours + 1e-6)}h ago" : $"{(int)(age.TotalDays + 1e-6)}d ago";
}
