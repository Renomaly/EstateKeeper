using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Hunt;

/// <summary>The plot a character is going to enter for in one lottery. The player picks it; the entry itself is made at the placard.</summary>
public sealed class PlotChoice
{
    /// <summary>Gets or sets the content id of the character.</summary>
    public ulong CharacterId { get; set; }

    /// <summary>Gets or sets the world the plot is on.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; } = 1;

    /// <summary>Gets or sets the plot, 1 to 60.</summary>
    public int Plot { get; set; } = 1;

    /// <summary>Gets or sets the start of the entry period it's for. A choice never outlives its lottery.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets the housing goal it's for, if any.</summary>
    public Guid? GoalId { get; set; }

    /// <summary>Gets or sets when the player picked it.</summary>
    public DateTimeOffset ChosenAt { get; set; }

    /// <summary>Gets whether this is the given plot.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        string.Equals(World, world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;
}

/// <summary>Keeps which plot each character is going to enter for: one a character in each lottery, as the game allows.</summary>
public sealed class PlotChoices
{
    private readonly List<PlotChoice> choices;

    /// <summary>Initializes a new instance of the <see cref="PlotChoices"/> class.</summary>
    /// <param name="choices">The stored list, which is edited in place.</param>
    public PlotChoices(List<PlotChoice> choices) => this.choices = choices ?? throw new ArgumentNullException(nameof(choices));

    /// <summary>
    /// Gets the start of the entry period a plot is picked for now: the one that's open, or while results are out the next.
    /// </summary>
    public static DateTimeOffset PeriodFor(LotteryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Phase == LotteryPhase.Entry ? state.Cycle.EntryStartsAt : state.Cycle.EndsAt;
    }

    /// <summary>Gets the choices for the entry period that starts at <paramref name="period"/>.</summary>
    public IReadOnlyList<PlotChoice> In(DateTimeOffset period) => choices.Where(c => c.CycleStart == period).ToList();

    /// <summary>Gets a character's choice, or null.</summary>
    public PlotChoice? Of(ulong characterId, DateTimeOffset period) => choices.Find(c => c.CharacterId == characterId && c.CycleStart == period);

    /// <summary>Gets the choices for one plot.</summary>
    public IEnumerable<PlotChoice> On(string world, ResidentialDistrict district, int ward, int plot, DateTimeOffset period) =>
        choices.Where(c => c.CycleStart == period && c.IsAt(world, district, ward, plot));

    /// <summary>Picks a plot for a character, in place of the one picked before.</summary>
    public PlotChoice Choose(ulong characterId, LivePlot plot, Guid? goalId, DateTimeOffset period, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plot);
        Clear(characterId, period);
        var choice = new PlotChoice
        {
            CharacterId = characterId,
            World = plot.World,
            District = plot.District,
            Ward = plot.Ward,
            Plot = plot.Plot,
            CycleStart = period,
            GoalId = goalId,
            ChosenAt = now,
        };
        choices.Add(choice);
        return choice;
    }

    /// <summary>Takes a character's choice back. Returns whether there was one.</summary>
    public bool Clear(ulong characterId, DateTimeOffset period) => choices.RemoveAll(c => c.CharacterId == characterId && c.CycleStart == period) > 0;

    /// <summary>Drops the choices of lotteries that are over. Returns whether there were any.</summary>
    /// <param name="current">The start of the entry period that's open, or was open last.</param>
    public bool DropBefore(DateTimeOffset current) => choices.RemoveAll(c => c.CycleStart < current) > 0;
}
