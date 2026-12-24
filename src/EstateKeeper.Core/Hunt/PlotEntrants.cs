using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Hunt;

/// <summary>What ties a character to a plot, the firmest first.</summary>
public enum PlotTie
{
    /// <summary>They won it.</summary>
    Won,

    /// <summary>They have entered for it.</summary>
    Entered,

    /// <summary>The player picked it for them, and the entry is still to make.</summary>
    Chosen,

    /// <summary>EstateKeeper's idea for a character who has no plot yet.</summary>
    Suggested,
}

/// <summary>A character who is tied to a plot.</summary>
/// <param name="CharacterId">The character's content id.</param>
/// <param name="Name">The character's name.</param>
/// <param name="Tie">What ties them to it.</param>
public sealed record PlotEntrant(ulong CharacterId, string Name, PlotTie Tie)
{
    /// <summary>Gets the first name, for tags and short lines.</summary>
    public string First => Name.Split(' ')[0];
}

/// <summary>Where a character stands with one plot, in the list of who enters for it.</summary>
public enum EntrantStand
{
    /// <summary>They have no plot in that lottery yet.</summary>
    Free,

    /// <summary>This plot is picked for them.</summary>
    Chosen,

    /// <summary>They have entered for this plot.</summary>
    Entered,

    /// <summary>Another plot is picked for them.</summary>
    ChosenElsewhere,

    /// <summary>They have entered for another plot. Nobody enters twice in a lottery.</summary>
    EnteredElsewhere,
}

/// <summary>A character who could enter for a plot.</summary>
public sealed record EntrantOption
{
    /// <summary>Gets the character's content id.</summary>
    public required ulong CharacterId { get; init; }

    /// <summary>Gets the character's name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets where they stand with the plot.</summary>
    public required EntrantStand Stand { get; init; }

    /// <summary>Gets the goal the entry would be for, if one asks for such a plot.</summary>
    public Budget? Goal { get; init; }

    /// <summary>Gets the other plot they have entered or are down for.</summary>
    public HuntPlot? Elsewhere { get; init; }

    /// <summary>Gets their number in the plot's lottery, once entered.</summary>
    public int? Number { get; init; }

    /// <summary>Gets how much gil is missing for the deposit, going by what was last seen on the character and their retainers.</summary>
    public long Short { get; init; }

    /// <summary>Gets how much the character has to collect at a placard before there's enough for the deposit, or 0.</summary>
    public long Collect { get; init; }

    /// <summary>Gets the house of their own that a win would move here.</summary>
    public Estate? Moves { get; init; }

    /// <summary>Gets a value indicating whether the player is logged in with this character.</summary>
    public bool Playing { get; init; }

    /// <summary>Gets a value indicating whether they enter here.</summary>
    public bool Here => Stand is EntrantStand.Chosen or EntrantStand.Entered;

    /// <summary>Gets a value indicating whether nothing can change it any more, because the entry is made.</summary>
    public bool Settled => Stand is EntrantStand.Entered or EntrantStand.EnteredElsewhere;

    /// <summary>Gets the first name, for short lines.</summary>
    public string First => Name.Split(' ')[0];
}

/// <summary>Who enters for a plot: for the tags in the list of plots, and for the plot's own page.</summary>
public static class PlotEntrants
{
    /// <summary>Gets the characters tied to each plot, by <see cref="HuntPlot.Key"/>, the firmest first.</summary>
    /// <param name="from">What the board was made from.</param>
    /// <param name="board">The board.</param>
    public static IReadOnlyDictionary<string, IReadOnlyList<PlotEntrant>> ByPlot(HuntSources from, HuntBoard board)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(board);
        var ties = board.Rows
            .Where(r => r.Plot is not null)
            .Select(r => (r.Plot!.Key, Who: new PlotEntrant(r.CharacterId, r.Name, TieOf(r))))
            .ToList();

        // Plots picked for the next lottery aren't on the board of this one.
        foreach (var choice in from.Choices.In(from.Now.Cycle.EndsAt))
        {
            if (from.Characters.FirstOrDefault(c => c.ContentId == choice.CharacterId) is { } who)
            {
                ties.Add((KeyOf(choice), new PlotEntrant(who.ContentId, who.Name, PlotTie.Chosen)));
            }
        }

        return ties.GroupBy(t => t.Key).ToDictionary(g => g.Key, IReadOnlyList<PlotEntrant> (g) => [.. g.Select(t => t.Who).OrderBy(w => w.Tie)]);
    }

    /// <summary>
    /// Gets the start of the entry period a plot can be entered in: the one that's open, or the next for a plot that joins
    /// then. Null when there's no entering it, such as in the draw or for a plot sold to whoever comes first.
    /// </summary>
    /// <param name="status">Whether the plot is for sale.</param>
    /// <param name="now">The lottery now.</param>
    public static DateTimeOffset? PeriodOf(PlotStatus status, LotteryState now)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(now);
        return status.Status == PlotAvailabilityStatus.ForSale ? null
            : status.Cycle(includeUnconfirmed: true) switch
            {
                PlotCycle.This when now.Phase == LotteryPhase.Entry => now.Cycle.EntryStartsAt,
                PlotCycle.Next => now.Cycle.EndsAt,
                _ => null,
            };
    }

    /// <summary>Gets the characters on a plot's world and where each stands with it, the one being played first.</summary>
    /// <param name="from">What the board was made from.</param>
    /// <param name="plot">The plot.</param>
    /// <param name="period">The start of the entry period it can be entered in (see <see cref="PeriodOf"/>).</param>
    public static IReadOnlyList<EntrantOption> For(HuntSources from, LivePlot plot, DateTimeOffset period)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(plot);
        var entered = period == from.Now.Cycle.EntryStartsAt ? from.Entries.InCycle(from.Now.At) : [];
        return [.. from.Characters
            .Where(c => string.Equals(c.HomeWorldName, plot.World, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.ContentId == from.Playing)
            .Select(Option)];

        EntrantOption Option(TrackedCharacter character)
        {
            var id = character.ContentId;
            var entry = entered.FirstOrDefault(e => e.CharacterId == id);
            var choice = entry is null ? from.Choices.Of(id, period) : null;
            var goal = GoalFor(from, plot, character);
            var (missing, collect) = entry is null ? from.MissingFor(id, plot.Price) : (0, 0);
            var (stand, elsewhere) = (entry, choice) switch
            {
                ({ } e, _) when plot.IsAt(e.World, e.District, e.Ward, e.Plot) => (EntrantStand.Entered, (HuntPlot?)null),
                ({ } e, _) => (EntrantStand.EnteredElsewhere, new HuntPlot(e.World, e.District, e.Ward, e.Plot, e.Size, e.Deposit, from.Find(e.World, e.District, e.Ward, e.Plot))),
                (_, { } c) when plot.IsAt(c.World, c.District, c.Ward, c.Plot) => (EntrantStand.Chosen, null),
                (_, { } c) => (EntrantStand.ChosenElsewhere, from.Find(c.World, c.District, c.Ward, c.Plot) is { } live ? HuntPlot.Of(live) : new HuntPlot(c.World, c.District, c.Ward, c.Plot, null, 0, null)),
                _ => (EntrantStand.Free, null),
            };
            return new EntrantOption
            {
                CharacterId = id,
                Name = character.Name,
                Stand = stand,
                Goal = goal,
                Elsewhere = elsewhere,
                Number = stand == EntrantStand.Entered ? entry!.LotteryNumber : null,
                Short = missing,
                Collect = collect,
                Moves = !plot.AllowsPersonal || goal is { Buyer: BuyerType.FreeCompany } ? null
                    : from.Homes.FirstOrDefault(h => h.Kind == EstateKind.PersonalHouse && h.OwnerCharacterId == id && string.Equals(h.World, plot.World, StringComparison.OrdinalIgnoreCase)),
                Playing = id == from.Playing,
            };
        }
    }

    // The goal that asks for such a plot and that the character can enter for, the one they're down for first.
    private static Budget? GoalFor(HuntSources from, LivePlot plot, TrackedCharacter character) =>
        from.OpenGoals
            .Where(g => HousingGoals.Wants(g, plot) && HuntBoard.CanEnterFor(g, character, from.Characters))
            .OrderByDescending(g => g.Entering is { } said && said.TryGetValue(character.ContentId, out var enters) && enters)
            .FirstOrDefault();

    private static PlotTie TieOf(HuntRow row) => row switch
    {
        { Step: HuntStep.Won or HuntStep.ClaimOver or HuntStep.Claimed } => PlotTie.Won,
        { Entry: not null } => PlotTie.Entered,
        { Suggested: true } => PlotTie.Suggested,
        _ => PlotTie.Chosen,
    };

    private static string KeyOf(PlotChoice choice) => new HuntPlot(choice.World, choice.District, choice.Ward, choice.Plot, null, 0, null).Key;
}
