using System.Globalization;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>The words about the ways to use a lottery's entries, on House Hunt's Plan.</summary>
public static class WayWords
{
    // The plots a card names before it only counts the rest.
    private const int Named = 3;

    /// <summary>Gets what a way is called, such as "One plot each", "Spread over three plots" or "Both on one plot".</summary>
    /// <param name="way">The way.</param>
    /// <param name="entrants">Everyone who enters.</param>
    public static string Title(EntryWay way, IReadOnlyList<StrategyEntrant> entrants)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(entrants);
        return way.Kind switch
        {
            EntryWayKind.OneEach when way.Plan is { } plan && plan.Plots.Count < plan.Assignments.Count => $"Spread over {Dashboard.HeaderWords.Spelled(plan.Plots.Count)} plots",
            EntryWayKind.OneEach => "One plot each",
            EntryWayKind.Together when entrants.DistinctBy(e => e.World, StringComparer.OrdinalIgnoreCase).Count() > 1 => "One plot a world",
            EntryWayKind.Together => entrants.Count == 2 ? "Both on one plot" : "All on one plot",
            _ => way.Plan is null || way.Own ? "Your own mix" : "Best mix",
        };
    }

    /// <summary>
    /// Gets who enters where and what there is to know about it, such as "Kai at Goblet W9 P12, Rho at Mist W14 P7. If both
    /// win, the Free Company keeps one and the other costs 8M."
    /// </summary>
    /// <param name="way">The way.</param>
    /// <param name="entrants">Everyone who enters.</param>
    /// <param name="freeCompany">Whether they enter for a Free Company.</param>
    public static string Text(EntryWay way, IReadOnlyList<StrategyEntrant> entrants, bool freeCompany)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(entrants);
        if (way.Plan is not { } plan)
        {
            return "Pick the plots yourself and watch the chance change.";
        }

        var left = LeftOver(entrants, plan);
        if (plan.Assignments.Count == 0)
        {
            return "Nobody is on a plot yet.";
        }

        var about = left.Count > 0 ? $"{Capital(Who(left))} {(left.Count == 1 ? "isn't" : "aren't")} on a plot yet."
            : Short(plan) ?? (plan.Plots.Count == 1 ? null : TwoWins(plan, freeCompany));
        var where = plan.Plots.Count == 1 && plan.Assignments.Count > 1 ? OnOne(plan, about is null) : Where(plan);
        return about is null ? where : $"{where} {about}";
    }

    /// <summary>Gets who enters where, such as "Kai and Rho at Goblet W9 P12, 2 members at Mist W14 P7."</summary>
    public static string Where(StrategyOutcome plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var plots = plan.Plots;
        var named = plots.Take(plots.Count > Named ? Named - 1 : Named).Select(p => $"{Who(plan.On(p))} at {Place(p)}").ToList();
        if (plots.Count > Named)
        {
            named.Add($"the rest on {Figure(plots.Count - Named + 1)} more plots");
        }

        return $"{string.Join(", ", named)}.";
    }

    /// <summary>Gets what two wins would mean, or null when that can't happen or costs nothing worth a word.</summary>
    /// <param name="plan">Who enters where.</param>
    /// <param name="freeCompany">Whether they enter for a Free Company.</param>
    public static string? TwoWins(StrategyOutcome plan, bool freeCompany)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Plots.Count < 2)
        {
            return null;
        }

        var both = plan.Assignments.Count == 2;
        if (plan.TwoOrMore <= 1e-9)
        {
            return both ? "If both win, you keep both." : "Every plot you win is yours to keep.";
        }

        var cost = $"{(plan.Plots.Select(p => p.Plot.Price).Distinct().Count() > 1 ? "up to " : string.Empty)}{Gil.Coined(plan.FeeAtRisk)}";
        return freeCompany
            ? $"If {(both ? "both" : "two")} win, the Free Company keeps one and the other costs {cost}."
            : $"If {(both ? "both" : "two on one account")} win, only one can be kept and the other costs {cost}.";
    }

    /// <summary>Gets why a way is out of reach now, such as "Too late this cycle, Rho has entered".</summary>
    /// <param name="way">The way.</param>
    public static string TooLate(EntryWay way)
    {
        ArgumentNullException.ThrowIfNull(way);
        return way.TooLate.Count switch
        {
            0 => string.Empty,
            1 => $"Too late this cycle, {way.TooLate[0].First} has entered",
            2 => $"Too late this cycle, {way.TooLate[0].First} and {way.TooLate[1].First} have entered",
            var many => $"Too late this cycle, {Figure(many)} have entered",
        };
    }

    /// <summary>Gets the chances behind a plan and what it takes, a line each.</summary>
    public static IReadOnlyList<string> About(StrategyOutcome plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        List<string> lines = [$"{LotteryStrategy.Percent(plan.Win)} that one of these entries wins"];
        if (plan.TwoOrMore > 1e-9)
        {
            lines.Add($"{LotteryStrategy.Percent(plan.TwoOrMore)} that two win where only one can be kept");
        }

        lines.Add($"{Gil.Short(plan.Deposits)} in deposits, back for everyone who doesn't win");
        return lines;
    }

    /// <summary>Gets who enters, such as "Kai and Rho" or "Kai and 2 members".</summary>
    public static string Who(IReadOnlyList<StrategyEntrant> entrants)
    {
        ArgumentNullException.ThrowIfNull(entrants);
        var names = entrants.Where(e => !e.IsMember).Select(e => e.First).ToList();
        var members = entrants.Count - names.Count;
        if (names.Count > Named)
        {
            return $"{Figure(entrants.Count)} of you";
        }

        return GoalWords.Listed([.. names, .. members == 0 ? [] : new[] { members == 1 ? "a member" : $"{Figure(members)} members" }]);
    }

    /// <summary>Gets a plot's address for the middle of a sentence.</summary>
    public static string Place(StrategyPlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return HousingInfo.PlainAddress(plot.Plot.District, plot.Plot.Ward, plot.Plot.Plot);
    }

    // All on one plot, where no two of them can win at once.
    private static string OnOne(StrategyOutcome plan, bool withReason)
    {
        var place = Place(plan.Plots[0]);
        var there = plan.Assignments.Select(a => a.Entrant).Where(e => e.Entered is not null).ToList();
        var more = plan.Assignments.Select(a => a.Entrant).Where(e => e.Entered is null).ToList();
        var count = plan.Assignments.Count;
        var where = there.Count > 0 && more.Count > 0 ? $"{Who(more)} {(more.Count == 1 ? "joins" : "join")} {Who(there)} at {place}"
            : $"{place} {(count == 2 ? "twice" : $"{Dashboard.HeaderWords.Spelled(count)} times")}";
        return withReason ? $"{where}, so two of you can never win at once." : $"{where}.";
    }

    // Those without a plot in a plan. It may be about what would have been, so who is in it is told by the character.
    private static List<StrategyEntrant> LeftOver(IReadOnlyList<StrategyEntrant> entrants, StrategyOutcome plan) =>
    [
        .. entrants.Where(e => e.Character is { } who && plan.Assignments.All(a => a.Entrant.Character?.ContentId != who.ContentId)),
        .. entrants.Where(e => e.IsMember).Skip(plan.Assignments.Count(a => a.Entrant.IsMember)),
    ];

    private static string? Short(StrategyOutcome plan)
    {
        var missing = plan.Assignments.Select(a => (Who: a.Entrant, Gil: a.Entrant.ShortFor(a.Plot))).Where(m => m.Gil > 0).ToList();
        return missing.Count switch
        {
            0 => null,
            1 => $"{missing[0].Who.First} needs {Gil.Coined(missing[0].Gil)} more.",
            _ => $"{Who([.. missing.Select(m => m.Who)])} need more gil.",
        };
    }

    private static string Capital(string text) => string.Concat(text[..1].ToUpperInvariant(), text[1..]);

    private static string Figure(int number) => number.ToString(CultureInfo.InvariantCulture);
}
