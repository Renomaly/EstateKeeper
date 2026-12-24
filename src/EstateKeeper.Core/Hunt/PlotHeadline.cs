using System.Globalization;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Hunt;

/// <summary>The large number over a plot's entry graph, and the two lines beside it.</summary>
/// <param name="Figure">The number: a chance, or how many entered for a draw the player isn't in.</param>
/// <param name="Known">Whether there is a number to tell.</param>
/// <param name="Rough">Whether it's only a rough estimate.</param>
/// <param name="Whose">Whose chance it is, such as "Kai's chance".</param>
/// <param name="Likely">Where it's likely to end up, such as "likely 8 to 14%", or nothing.</param>
/// <param name="Count">The entries it was worked out from, such as "5 entries, read 18 minutes ago".</param>
/// <param name="Tone">Whether that count is too old to go by.</param>
public sealed record PlotHeadline(string Figure, bool Known, bool Rough, string Whose, string Likely, string Count, HuntTone Tone)
{
    /// <summary>Gets the entries in fewer words, for where the others don't fit in one line: "5 entries, 18m ago".</summary>
    public string Brief { get; private init; } = Count;

    private const string Nothing = "–";

    /// <summary>Works out what a plot's page starts with.</summary>
    /// <param name="outlook">What is known about the plot's lottery.</param>
    /// <param name="on">The characters tied to the plot.</param>
    public static PlotHeadline Of(PlotOutlook outlook, IReadOnlyList<PlotEntrant> on)
    {
        ArgumentNullException.ThrowIfNull(outlook);
        ArgumentNullException.ThrowIfNull(on);
        var open = outlook.Count.EntriesOpen;
        var entries = outlook.Count.Reported;
        if (!open && outlook.Hypothetical)
        {
            return entries is { } all
                ? new PlotHeadline(Number(all), true, false, all == 1 ? "entry in the end" : "entries in the end", string.Empty, "none of them yours", HuntTone.Plain)
                : new PlotHeadline(Nothing, false, false, "The draw is over", string.Empty, "nobody saw how many entered", HuntTone.Plain);
        }

        var chance = (open ? outlook.ProjectedChance : null) ?? outlook.CurrentChance;
        var rough = open && chance is not null && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        var whose = NameThem(outlook.Yours.Total, [.. on.Where(e => e.Tie != PlotTie.Suggested).Select(e => e.First)]);
        var (count, brief, tone) = Read(outlook);
        return new PlotHeadline(
            chance is { } known ? OddsFormat.Percent(known) : Nothing,
            chance is not null,
            rough,
            open ? whose : outlook.Yours.Total == 1 ? $"{whose} in the draw" : $"{whose}, in the draw",
            open ? Range(outlook) : string.Empty,
            count,
            tone) { Brief = brief };
    }

    // The number is for all the player's entries on the plot, so the words name everyone they are from.
    private static string NameThem(int entries, IReadOnlyList<string> names) => (entries, names.Count) switch
    {
        (0, _) => "With one entry",
        (1, 1) => $"{names[0]}'s chance",
        (1, _) => "Your chance",
        (2, 2) => $"{names[0]} and {names[1]} together",
        _ => $"Your {Number(entries)} entries together",
    };

    private static string Range(PlotOutlook outlook)
    {
        if (outlook.ProjectedChanceLow is not { } low || outlook.ProjectedChanceHigh is not { } high)
        {
            return string.Empty;
        }

        var between = OddsFormat.Between(low, high);
        return between == OddsFormat.Percent(high) ? string.Empty : $"likely {between}";
    }

    private static (string Text, string Brief, HuntTone Tone) Read(PlotOutlook outlook)
    {
        if (outlook.Count.Reported is not { } entries)
        {
            return ("No count yet in this lottery", "No count yet", HuntTone.Plain);
        }

        var count = $"{Number(entries)} {(entries == 1 ? "entry" : "entries")}";
        if (!outlook.Count.EntriesOpen)
        {
            return ($"{count} in the end", $"{count} in the end", HuntTone.Plain);
        }

        return outlook.CountAge is not { } age ? (count, count, HuntTone.Plain)
            : ($"{count}, read {OddsFormat.Ago(age)}", $"{count}, {OddsFormat.Short(age)}", age > TimeSpan.FromDays(1) ? HuntTone.Stop : outlook.Freshness == CountFreshness.Stale ? HuntTone.Ask : HuntTone.Plain);
    }

    private static string Number(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
}
