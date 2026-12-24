using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>Something to do after a win.</summary>
/// <param name="Title">What it is, such as "Move the house over".</param>
/// <param name="Note">What there is to know about it.</param>
public readonly record struct WinStep(string Title, string Note);

/// <summary>
/// The words on the screen that celebrates a win (Renomaly approved the Daylight mock-ups, 2026-12-23): who won the plot, and
/// the three things to do with it. An amount has a <see cref="Gil.Coin"/> after it.
/// </summary>
public static class WinWords
{
    /// <summary>Gets who won, such as "Kai Vento won it", and as which entry, such as "number 3 of 9 entries".</summary>
    /// <param name="row">The win.</param>
    /// <param name="entries">How many entries the plot had in the end, if that's known.</param>
    public static (string Who, string Which) Winner(HuntRow row, int? entries)
    {
        ArgumentNullException.ThrowIfNull(row);
        var won = $"{row.Name} won it{(row is { Elsewhere: true, Plot.World.Length: > 0 } ? $" on {row.Plot.World}" : string.Empty)}";

        // A count that's lower than the number drawn is an old one.
        return (won, (row.Entry?.LotteryNumber, entries) switch
        {
            (null or 1, 1) => "the only entry",
            ({ } mine, { } all) when mine <= all => $"number {Plain(mine)} of {Plain(all)} entries",
            ({ } mine, _) => $"with number {Plain(mine)}",
            (null, > 1 and var all) => $"out of {Plain(all)} entries",
            _ => string.Empty,
        });
    }

    /// <summary>Gets the first thing to do: claiming the plot, and what it costs to miss that.</summary>
    /// <param name="row">The win.</param>
    /// <param name="now">The time.</param>
    /// <param name="zone">The player's time zone.</param>
    /// <param name="brief">Whether it's the only one shown, in a small window. The time left then comes first.</param>
    public static WinStep Claim(HuntRow row, DateTimeOffset now, TimeZoneInfo zone, bool brief)
    {
        ArgumentNullException.ThrowIfNull(row);
        var until = row.DueAt ?? now;
        var left = $"{PlaceNotes.Left(until - now)} left";
        var at = TimeZoneInfo.ConvertTime(until, zone);
        var fee = Gil.Coined(HuntWords.FeeOf(row));
        return brief
            ? new WinStep($"{left} to claim it", $"by {at.ToString("ddd d MMM 'at' h:mm tt", CultureInfo.InvariantCulture)}, or you lose the plot and {fee}")
            : new WinStep($"Claim it by {at.ToString("ddd d MMM", CultureInfo.InvariantCulture)}", $"{left}. Miss it and you lose the plot and {fee}.");
    }

    /// <summary>
    /// Gets the second thing to do: moving the house the plot takes the place of, or building one. A Free Company and a
    /// character each own one house, so one they already have moves.
    /// </summary>
    /// <param name="row">The win.</param>
    /// <param name="goal">The goal it's for, if any.</param>
    /// <param name="goals">Every goal.</param>
    /// <param name="homes">The player's homes.</param>
    /// <param name="moves">What the player has said about moving them.</param>
    public static WinStep House(HuntRow row, Budget? goal, IReadOnlyList<Budget> goals, IReadOnlyList<Estate> homes, IReadOnlyList<RelocationPlan> moves)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(moves);
        var old = homes.FirstOrDefault(h => h.Id == goal?.ReplacesEstateId)
            ?? homes.FirstOrDefault(h => h.NotListedSince is null && h.VisitCounts(row.CharacterId)
                && h.Kind == (row.Entry?.Buyer == BuyerType.FreeCompany ? EstateKind.FreeCompanyHouse : EstateKind.PersonalHouse));
        if (old is null)
        {
            var size = row.Plot?.Size ?? row.Entry?.Size ?? PlotSize.Small;
            return new WinStep("Build a house on it", $"The permit for a {size.ToString().ToLowerInvariant()} house costs {Gil.Coined(HousingCosts.Permit(size))}.");
        }

        var paid = moves.FirstOrDefault(m => m.EstateId == old.Id)?.FromPrice
            ?? (goal is not null && HousingGoals.LeadingTo(goals, goal) is { IsHouse: true } before && before.Buyer == goal.Buyer ? before.GoalGil : 0);
        var back = Math.Min(row.Entry?.Deposit ?? 0, GoalPathMath.RelocationCredit(paid));
        return new WinStep("Move the house over", $"No new permit, and {(back > 0 ? $"about {Gil.Coined(back)}" : "some gil")} back for {(old.Nickname.Length > 0 ? old.Nickname : "the old plot")}.");
    }

    /// <summary>Gets the third thing to do: the project that goes into the house, or a new one.</summary>
    /// <param name="goal">The goal the plot is for, if any.</param>
    /// <param name="projects">The player's projects.</param>
    public static WinStep Project(Budget? goal, IReadOnlyList<DecorProject> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);
        const string Bring = "Bring a project";
        var meant = projects.Where(p => goal is not null && p.GoalId == goal.Id && p.EstateId is null).ToList();
        if (meant.Count > 0)
        {
            return new WinStep(Bring, meant.Count == 1 ? $"{meant[0].Name} is planned for this house." : $"{meant[0].Name} and {Plain(meant.Count - 1)} more are planned for this house.");
        }

        var free = projects.Where(p => p.EstateId is null && p.GoalId is null).ToList();
        return free.Count switch
        {
            0 => new WinStep("Start a project", "Plan its rooms in Homes, piece by piece."),
            1 => new WinStep(Bring, $"{free[0].Name} has no home yet."),
            var all => new WinStep(Bring, $"{Plain(all)} of your projects have no home yet."),
        };
    }

    private static string Plain(int number) => number.ToString(CultureInfo.InvariantCulture);
}
