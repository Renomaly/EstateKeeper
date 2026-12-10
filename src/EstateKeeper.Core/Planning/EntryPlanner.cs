using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Core.Planning;

/// <summary>A plot the planner may use, with how many other entries it expects there when entries close.</summary>
/// <param name="Plot">The plot.</param>
/// <param name="ExpectedOthers">Projected entries by other players (not counting the player's planned ones).</param>
/// <param name="Weight">How much the player wants it: 1 normally, more for a favourite, less for a backup.</param>
public sealed record PlanCandidate(LivePlot Plot, double ExpectedOthers, double Weight = 1);

/// <summary>One character's suggested entry.</summary>
/// <param name="Character">The character.</param>
/// <param name="Plot">The plot to enter.</param>
/// <param name="Odds">This entry's chance of winning, sharing the plot with any other planned entries.</param>
public sealed record PlannedEntry(TrackedCharacter Character, LivePlot Plot, double Odds);

/// <summary>A suggested set of entries.</summary>
/// <param name="Entries">One entry per character that should enter.</param>
/// <param name="AtLeastOne">The chance that at least one entry wins.</param>
/// <param name="TotalDeposit">Gil locked as deposits until results.</param>
/// <param name="Warnings">Things the player should check before entering.</param>
public sealed record EntryPlan(IReadOnlyList<PlannedEntry> Entries, double AtLeastOne, long TotalDeposit, IReadOnlyList<string> Warnings);

/// <summary>
/// Suggests which plot each character should enter to make winning at least one as likely as possible,
/// within a deposit budget. Each character enters at most once, only on its home world. Spreading
/// characters over quiet plots usually beats stacking them on one, and the planner does that on its own.
/// </summary>
public static class EntryPlanner
{
    // A plot nobody else enters still has a few late entries in practice; this keeps it from looking certain.
    private const double MinimumOthers = 0.5;

    /// <summary>Builds a plan.</summary>
    /// <param name="characters">Characters free to enter this period.</param>
    /// <param name="candidates">Plots that match the player's filters, in their entry phase.</param>
    /// <param name="budget">Most gil to lock in deposits, or null for no limit.</param>
    /// <param name="estates">Homes the player already has, used to warn about private-house limits.</param>
    /// <param name="allCharacters">Every tracked character, to find the account of each estate's owner.</param>
    public static EntryPlan Plan(
        IEnumerable<TrackedCharacter> characters,
        IEnumerable<PlanCandidate> candidates,
        long? budget,
        IEnumerable<Estate>? estates = null,
        IEnumerable<TrackedCharacter>? allCharacters = null)
    {
        ArgumentNullException.ThrowIfNull(characters);
        ArgumentNullException.ThrowIfNull(candidates);
        var free = characters.ToList();
        var plots = candidates.ToList();
        var ours = new Dictionary<LivePlot, int>();
        var picks = new List<(TrackedCharacter Character, PlanCandidate Candidate)>();
        var spent = 0L;

        while (free.Count > 0)
        {
            // Pick the single entry that lowers the chance of winning nothing the most.
            (TrackedCharacter Character, PlanCandidate Candidate, double Gain)? best = null;
            foreach (var character in free)
            {
                foreach (var candidate in plots.Where(c => string.Equals(c.Plot.World, character.HomeWorldName, StringComparison.OrdinalIgnoreCase)))
                {
                    if (budget is { } limit && spent + candidate.Plot.Price > limit)
                    {
                        continue;
                    }

                    var others = Math.Max(candidate.ExpectedOthers, MinimumOthers);
                    var mine = ours.GetValueOrDefault(candidate.Plot);
                    // The plot's miss factor others / (others + mine) shrinks; its log drops by this much.
                    // Favourite plots count for more and backups for less, so a much-wanted house can win out over a slightly better chance.
                    var gain = Math.Log((others + mine + 1) / (others + mine)) * Math.Max(0.01, candidate.Weight);
                    if (best is null || gain > best.Value.Gain + 1e-12 || (Math.Abs(gain - best.Value.Gain) <= 1e-12 && candidate.Plot.Price < best.Value.Candidate.Plot.Price))
                    {
                        best = (character, candidate, gain);
                    }
                }
            }

            if (best is not { } chosen || chosen.Gain <= 1e-9)
            {
                break;
            }

            picks.Add((chosen.Character, chosen.Candidate));
            ours[chosen.Candidate.Plot] = ours.GetValueOrDefault(chosen.Candidate.Plot) + 1;
            spent += chosen.Candidate.Plot.Price;
            free.Remove(chosen.Character);
        }

        var entries = picks
            .Select(p =>
            {
                var others = Math.Max(p.Candidate.ExpectedOthers, MinimumOthers);
                return new PlannedEntry(p.Character, p.Candidate.Plot, 1.0 / (others + ours[p.Candidate.Plot]));
            })
            .OrderBy(e => e.Character.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var missAll = ours.Aggregate(1.0, (miss, pair) =>
        {
            var others = Math.Max(plots.First(c => c.Plot == pair.Key).ExpectedOthers, MinimumOthers);
            return miss * (others / (others + pair.Value));
        });

        return new EntryPlan(entries, entries.Count == 0 ? 0 : 1 - missAll, spent, Warnings(entries, estates?.ToList() ?? [], allCharacters?.ToList() ?? free.Concat(picks.Select(p => p.Character)).ToList()));
    }

    // The game limits private houses per service account per world; Free Company houses are counted
    // separately. Characters without an account label are treated as their own account.
    private static string AccountKey(TrackedCharacter character) =>
        character.AccountTag is { Length: > 0 } tag ? "tag:" + tag.ToUpperInvariant() : "id:" + character.ContentId;

    private static string AccountName(TrackedCharacter character) =>
        character.AccountTag is { Length: > 0 } tag ? $"account \"{tag}\"" : character.Name + "'s account";

    private static List<string> Warnings(IReadOnlyList<PlannedEntry> entries, IReadOnlyList<Estate> estates, IReadOnlyList<TrackedCharacter> characters)
    {
        var warnings = new List<string>();
        var privateOnly = entries.Where(e => e.Plot.AllowsPersonal && !e.Plot.AllowsFreeCompany).ToList();

        // Two or more characters on one account trying for a private house on the same world.
        foreach (var group in privateOnly
            .GroupBy(e => (Account: AccountKey(e.Character), World: e.Plot.World.ToUpperInvariant()))
            .Where(g => g.Count() > 1))
        {
            var first = group.First();
            var names = string.Join(" and ", group.Select(e => e.Character.Name));
            warnings.Add($"{names} are on {AccountName(first.Character)} and would {(group.Count() == 2 ? "both" : "all")} enter for a private house on {first.Plot.World}. "
                + "A service account can own one private house per world, so only one win could be kept. Free Company houses are counted separately.");
        }

        // An account that already owns a private house on that world.
        var byId = characters.GroupBy(c => c.ContentId).ToDictionary(g => g.Key, g => g.First());
        var ownedPrivate = estates
            .Where(e => e.Kind == EstateKind.PersonalHouse && byId.ContainsKey(e.OwnerCharacterId))
            .Select(e => (Account: AccountKey(byId[e.OwnerCharacterId]), World: e.World.ToUpperInvariant()))
            .ToHashSet();
        foreach (var entry in privateOnly
            .Where(e => ownedPrivate.Contains((AccountKey(e.Character), e.Plot.World.ToUpperInvariant())))
            .GroupBy(e => (AccountKey(e.Character), e.Plot.World.ToUpperInvariant()))
            .Select(g => g.First()))
        {
            warnings.Add($"{AccountName(entry.Character)} already owns a private house on {entry.Plot.World}. If {entry.Character.Name} wins, the game relocates that house to the new plot "
                + "(you get about 15% of the old plot's value back) rather than giving you a second one. Plan it as a relocation below to check the cost and furnishings.");
        }

        foreach (var shared in entries.GroupBy(e => e.Plot).Where(g => g.Count() > 1))
        {
            warnings.Add($"{shared.Count()} of your characters share {shared.Key.Label}: there are no quieter plots left in your budget.");
        }

        return warnings;
    }
}
