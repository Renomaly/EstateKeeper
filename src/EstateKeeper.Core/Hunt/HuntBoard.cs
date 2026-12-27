using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>Where a character stands in a lottery.</summary>
public enum HuntStep
{
    /// <summary>No plot is chosen yet.</summary>
    NoPlot,

    /// <summary>A plot is chosen, and the entry is still to make.</summary>
    ToEnter,

    /// <summary>Entered, waiting for the draw.</summary>
    Entered,

    /// <summary>Results are out, and this one hasn't been looked at.</summary>
    ToCheck,

    /// <summary>The lottery is over, and its result was never recorded.</summary>
    ToRecord,

    /// <summary>Won, and still to claim.</summary>
    Won,

    /// <summary>Won, and the time to claim it is over without a word that it was claimed.</summary>
    ClaimOver,

    /// <summary>Won and claimed.</summary>
    Claimed,

    /// <summary>Won and not claimed in time.</summary>
    NotClaimed,

    /// <summary>Didn't win, and the deposit is still to collect.</summary>
    NotWon,

    /// <summary>Didn't win, and the deposit is back.</summary>
    Refunded,

    /// <summary>Didn't win, and the 90 days for the deposit are over.</summary>
    RefundGone,
}

/// <summary>Whether the plots for sale on a world are known.</summary>
public enum PlotNews
{
    /// <summary>They are.</summary>
    Known,

    /// <summary>They haven't arrived from PaissaDB yet.</summary>
    Awaited,

    /// <summary>The player doesn't watch the world, so they never arrive.</summary>
    NotWatched,
}

/// <summary>A plot on the board, with what's known about it now.</summary>
/// <param name="World">Its world.</param>
/// <param name="District">Its district.</param>
/// <param name="Ward">Its ward.</param>
/// <param name="Number">Its number in the ward.</param>
/// <param name="Size">Its size, if known.</param>
/// <param name="Price">Its price, or the deposit paid for it; 0 when neither is known.</param>
/// <param name="Live">The plot as PaissaDB has it, if it still does.</param>
public sealed record HuntPlot(string World, ResidentialDistrict District, int Ward, int Number, PlotSize? Size, long Price, LivePlot? Live)
{
    /// <summary>Gets a plot that is for sale.</summary>
    public static HuntPlot Of(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return new HuntPlot(plot.World, plot.District, plot.Ward, plot.Plot, plot.Size, plot.Price, plot);
    }

    /// <summary>Gets an address such as "Goblet, Ward 9, Plot 12".</summary>
    public string Address => HousingInfo.Address(District, Ward, Number);

    /// <summary>Gets a key that is the same for the same plot.</summary>
    public string Key => $"{World.ToUpperInvariant()}|{(int)District}|{Ward}|{Number}";
}

/// <summary>Why the plot EstateKeeper would pick goes before the others that fit.</summary>
public enum PickReason
{
    /// <summary>It's the best one left.</summary>
    Best,

    /// <summary>It's one of the player's favourites. Those count double, so another plot can have a better chance.</summary>
    Favourite,

    /// <summary>The character can pay for it. A plot they can't pay for has a better chance.</summary>
    Affordable,
}

/// <summary>One character on the board.</summary>
public sealed record HuntRow
{
    /// <summary>Gets the character's content id.</summary>
    public required ulong CharacterId { get; init; }

    /// <summary>Gets the character's name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the world they live on, the only one they can enter on.</summary>
    public string World { get; init; } = string.Empty;

    /// <summary>Gets whether the plots for sale on that world are known.</summary>
    public PlotNews News { get; init; }

    /// <summary>Gets where they stand.</summary>
    public required HuntStep Step { get; init; }

    /// <summary>Gets their entry, once made.</summary>
    public LotteryEntry? Entry { get; init; }

    /// <summary>Gets the plot of the entry or the choice, or else the one EstateKeeper would pick; null when nothing fits.</summary>
    public HuntPlot? Plot { get; init; }

    /// <summary>Gets a value indicating whether the plot is EstateKeeper's idea, and nobody has chosen it.</summary>
    public bool Suggested { get; init; }

    /// <summary>Gets why a suggested plot goes before the others.</summary>
    public PickReason Reason { get; init; }

    /// <summary>Gets a value indicating whether the player is logged in with this character.</summary>
    public bool Playing { get; init; }

    /// <summary>Gets a value indicating whether the character lives on another world than the one being played.</summary>
    public bool Elsewhere { get; init; }

    /// <summary>Gets how much gil is missing for the plot's deposit, going by what was last seen on the character and their retainers.</summary>
    public long Short { get; init; }

    /// <summary>Gets how much the character has to collect at a placard before there's enough for the deposit, or 0.</summary>
    public long Collect { get; init; }

    /// <summary>Gets when what is left to do has to be done by, if there's a day for it.</summary>
    public DateTimeOffset? DueAt { get; init; }

    /// <summary>Gets a value indicating whether entries close within a day and this character isn't in yet.</summary>
    public bool LastDay { get; init; }

    /// <summary>Gets a value indicating whether something has to be put right before they can enter: the plot is gone, or there isn't enough gil for it.</summary>
    public bool HeldUp => Step == HuntStep.ToEnter && (Short > 0 || Collect > 0 || (News == PlotNews.Known && Plot?.Live is null));

    /// <summary>Gets the first name, for tags and short lines.</summary>
    public string First => Name.Split(' ')[0];
}

/// <summary>A goal with the characters who enter for it.</summary>
/// <param name="Goal">The goal, or null for characters who enter without one.</param>
/// <param name="Rows">The characters, the one being played first.</param>
/// <param name="Others">Characters who could enter for it too.</param>
public sealed record HuntGroup(Budget? Goal, IReadOnlyList<HuntRow> Rows, IReadOnlyList<TrackedCharacter> Others);

/// <summary>What the board is made from.</summary>
public sealed record HuntSources
{
    /// <summary>Gets the lottery now.</summary>
    public required LotteryState Now { get; init; }

    /// <summary>Gets every goal.</summary>
    public required IReadOnlyList<Budget> Goals { get; init; }

    /// <summary>Gets the player's characters.</summary>
    public required IReadOnlyList<TrackedCharacter> Characters { get; init; }

    /// <summary>Gets the entries.</summary>
    public required EntryLedger Entries { get; init; }

    /// <summary>Gets the plots picked for the characters.</summary>
    public required PlotChoices Choices { get; init; }

    /// <summary>Gets the player's homes.</summary>
    public IReadOnlyList<Estate> Homes { get; init; } = [];

    /// <summary>Gets the plots to pick from, without those the player has ruled out.</summary>
    public IReadOnlyList<Opportunity> Plots { get; init; } = [];

    /// <summary>Gets the gil last seen on each character.</summary>
    public IReadOnlyList<GilSnapshot> Gil { get; init; } = [];

    /// <summary>Gets how much the player wants a plot: 1 normally, 2 for a favourite, 0.5 for a backup.</summary>
    public Func<LivePlot, double> Weight { get; init; } = _ => 1;

    /// <summary>Gets the plot PaissaDB has at an address, if any.</summary>
    public Func<string, ResidentialDistrict, int, int, LivePlot?> Find { get; init; } = (_, _, _, _) => null;

    /// <summary>Gets whether the plots for sale on a world are known.</summary>
    public Func<string, PlotNews> News { get; init; } = _ => PlotNews.Known;

    /// <summary>Gets the content id of the character being played, or 0.</summary>
    public ulong Playing { get; init; }

    /// <summary>Gets the goals an earlier lottery has already won a house for (see <see cref="GoalWins.Before"/>).</summary>
    public IReadOnlySet<Guid> Reached { get; init; } = new HashSet<Guid>();

    /// <summary>Gets the goals somebody can enter for, in the player's order.</summary>
    internal IEnumerable<Budget> OpenGoals => HousingGoals.Active(Goals).Where(g => g.IsHouse && !Reached.Contains(g.Id));

    /// <summary>Gets a character's own deposits that wait at a placard since a lottery that wasn't won.</summary>
    internal long WaitingFor(ulong character) =>
        Entries.Holding(Now.At).Where(e => e.CharacterId == character && e.Outcome == EntryOutcome.Lost).Sum(e => e.Deposit);

    /// <summary>
    /// Gets what a character is missing for a deposit, going by the gil last seen on them and their retainers: how much, or
    /// how much they have to collect first when their own deposits that wait at a placard are enough for it.
    /// </summary>
    internal (long Short, long Collect) MissingFor(ulong character, long price)
    {
        if (Gil.FirstOrDefault(g => g.CharacterId == character) is not { } seen || seen.Total >= price)
        {
            return (0, 0);
        }

        var waiting = WaitingFor(character);
        return seen.Total + waiting >= price ? (0, waiting) : (price - seen.Total - waiting, 0);
    }
}

/// <summary>
/// House Hunt's first page: every goal with the characters who enter for it, and where each of them stands (Renomaly
/// approved the Daylight mock-ups, 2026-12-23). A character enters once in a lottery, so each is on the board once.
/// </summary>
/// <param name="Groups">The goals, the primary one first, then the characters who enter without a goal.</param>
/// <param name="Earlier">What is left to do from earlier lotteries, the first deadline first.</param>
public sealed record HuntBoard(IReadOnlyList<HuntGroup> Groups, IReadOnlyList<HuntRow> Earlier)
{
    /// <summary>An empty board.</summary>
    public static readonly HuntBoard Empty = new([], []);

    /// <summary>Gets every character on the board who enters in this lottery.</summary>
    public IEnumerable<HuntRow> Rows => Groups.SelectMany(g => g.Rows);

    /// <summary>Gets a win that's still to celebrate, the one of the character being played first.</summary>
    public HuntRow? NewWin => Rows.Where(r => r is { Step: HuntStep.Won, Entry.WinSeenAt: null }).OrderByDescending(r => r.Playing).FirstOrDefault();

    /// <summary>Works out the board.</summary>
    public static HuntBoard Build(HuntSources from)
    {
        ArgumentNullException.ThrowIfNull(from);
        return new Builder(from).Build();
    }

    /// <summary>
    /// Gets the plots a character can pick from for a goal, the one that helps most first, going by where the others on the
    /// board enter.
    /// </summary>
    /// <param name="from">What the board was made from.</param>
    /// <param name="goal">The goal, or null for any house of their own.</param>
    /// <param name="characterId">The content id of the character.</param>
    public IReadOnlyList<HuntPlot> PlotsFor(HuntSources from, Budget? goal, ulong characterId)
    {
        ArgumentNullException.ThrowIfNull(from);
        return from.Characters.FirstOrDefault(c => c.ContentId == characterId) is not { } character ? []
            : [.. new Builder(from).Beside(Rows.Where(r => r.CharacterId != characterId)).Ranked(goal, character)];
    }

    /// <summary>
    /// Gets whether a character enters for a goal unless the player says otherwise: the one the goal is for, and otherwise the
    /// one being played and those who have entered before. EstateKeeper can't see who is in a Free Company, so it doesn't
    /// put every character up for it.
    /// </summary>
    /// <param name="goal">The goal.</param>
    /// <param name="character">The character.</param>
    /// <param name="playing">The content id of the character being played, or 0.</param>
    /// <param name="entries">Every entry on record.</param>
    public static bool EntersByDefault(Budget goal, TrackedCharacter character, ulong playing, IEnumerable<LotteryEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(character);
        if (Said(goal, character.ContentId) is { } said)
        {
            return said;
        }

        if (goal.Scope == BudgetScope.Character && character.ContentId == goal.CharacterId)
        {
            return true;
        }

        return (goal.Scope != BudgetScope.Character && character.ContentId == playing)
            || entries.Any(e => e.CharacterId == character.ContentId && e.Buyer == goal.Buyer);
    }

    /// <summary>
    /// Gets whether a character can enter for a goal: on the goal's world, and for a house of their own among the characters
    /// the goal is for. Anyone can enter for a Free Company as far as EstateKeeper knows.
    /// </summary>
    public static bool CanEnterFor(Budget goal, TrackedCharacter character, IReadOnlyList<TrackedCharacter> characters)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(character);
        var meant = BudgetMath.CharactersIn(goal, characters);
        if (goal.Buyer != BuyerType.FreeCompany && meant.All(c => c.ContentId != character.ContentId))
        {
            return false;
        }

        return goal.World.Length > 0 ? SameWorld(goal.World, character.HomeWorldName)
            : goal.Buyer != BuyerType.FreeCompany || meant.Count == 0 || meant.Any(c => SameWorld(c.HomeWorldName, character.HomeWorldName));
    }

    /// <summary>
    /// Says that a character enters for a goal, or doesn't. A character enters once in a lottery, so entering for one goal
    /// takes them out of the others.
    /// </summary>
    public static void SetEntering(IEnumerable<Budget> goals, Budget goal, ulong characterId, bool enters)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(goal);
        if (enters)
        {
            foreach (var other in goals.Where(g => g.Id != goal.Id && Said(g, characterId) == true))
            {
                other.Entering!.Remove(characterId);
            }
        }

        (goal.Entering ??= [])[characterId] = enters;
    }

    /// <summary>Gets what the player has said about a character entering for a goal, or null when they haven't.</summary>
    internal static bool? Said(Budget goal, ulong characterId) =>
        goal.Entering is { } said && said.TryGetValue(characterId, out var enters) ? enters : null;

    private static bool SameWorld(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed class Builder(HuntSources from)
    {
        private readonly List<Budget> goals = [.. from.OpenGoals];
        private readonly Dictionary<Guid, List<HuntRow>> byGoal = [];
        private readonly List<HuntRow> loose = [];

        // The player's own entries on each plot so far, so the next character is sent where it helps most.
        private readonly Dictionary<string, int> mine = [];
        private readonly List<LotteryEntry> everyEntry = [.. from.Entries.All];
        private readonly string? world = from.Characters.FirstOrDefault(c => c.ContentId == from.Playing)?.HomeWorldName;

        // Counts on the entries of characters whose place is known.
        public Builder Beside(IEnumerable<HuntRow> rows)
        {
            foreach (var plot in rows.Select(r => r.Plot).OfType<HuntPlot>())
            {
                mine[plot.Key] = mine.GetValueOrDefault(plot.Key) + 1;
            }

            return this;
        }

        public HuntBoard Build()
        {
            var now = from.Now;
            foreach (var goal in goals)
            {
                byGoal[goal.Id] = [];
            }

            var order = from.Characters.OrderByDescending(c => c.ContentId == from.Playing).ToList();
            var entered = from.Entries.InCycle(now.At);
            var done = new HashSet<ulong>();

            // Who has entered, then who has a plot chosen, then who is expected to enter and has none.
            foreach (var entry in entered.OrderBy(e => order.FindIndex(c => c.ContentId == e.CharacterId) is >= 0 and var i ? i : int.MaxValue))
            {
                if (!done.Add(entry.CharacterId))
                {
                    continue;
                }

                var choice = from.Choices.Of(entry.CharacterId, now.Cycle.EntryStartsAt);
                Put(GoalFor(entry.CharacterId, entry.World, entry.District, entry.Size, entry.Buyer, choice?.GoalId), RowOf(entry));
            }

            if (now.Phase == LotteryPhase.Entry)
            {
                AddUndecided(order, done);
            }

            List<HuntGroup> groups = [];
            foreach (var goal in goals)
            {
                var rows = byGoal[goal.Id];
                if (rows.Count > 0 || now.Phase == LotteryPhase.Entry)
                {
                    groups.Add(new HuntGroup(goal, InOrder(rows, order), OthersFor(goal, rows, entered, order)));
                }
            }

            if (loose.Count > 0)
            {
                groups.Add(new HuntGroup(null, InOrder(loose, order), []));
            }

            return new HuntBoard(groups, Earlier());
        }

        // The characters who haven't entered yet: those with a plot chosen, then those expected to enter.
        private void AddUndecided(List<TrackedCharacter> order, HashSet<ulong> done)
        {
            var period = from.Now.Cycle.EntryStartsAt;
            foreach (var character in order)
            {
                if (done.Contains(character.ContentId) || from.Choices.Of(character.ContentId, period) is not { } choice)
                {
                    continue;
                }

                // A plot that sold or was never confirmed keeps its place, so the player sees why there's no chance beside it.
                var live = from.Find(choice.World, choice.District, choice.Ward, choice.Plot);
                var goal = GoalFor(character.ContentId, choice.World, choice.District, live?.Size, null, choice.GoalId);
                var plot = live is null ? new HuntPlot(choice.World, choice.District, choice.Ward, choice.Plot, null, 0, null) : HuntPlot.Of(live);
                done.Add(character.ContentId);
                Put(goal, NewRow(character, HuntStep.ToEnter, plot));
            }

            List<(Budget? Goal, TrackedCharacter Character)> open = [];
            foreach (var character in order.Where(c => !done.Contains(c.ContentId)))
            {
                var could = goals.Where(g => CanEnterFor(g, character, from.Characters)).ToList();
                var goal = could.FirstOrDefault(g => Said(g, character.ContentId) == true)
                    ?? could.FirstOrDefault(g => g.Scope == BudgetScope.Character && g.CharacterId == character.ContentId && Expected(g, character))
                    ?? could.FirstOrDefault(g => Expected(g, character));
                if (goal is not null)
                {
                    open.Add((goal, character));
                }
                else if (goals.Count == 0 && !OwnsHouse(character) && (character.ContentId == from.Playing || everyEntry.Any(e => e.CharacterId == character.ContentId)))
                {
                    open.Add((null, character));
                }
            }

            foreach (var (goal, character) in open.OrderBy(o => o.Goal is null ? int.MaxValue : goals.IndexOf(o.Goal)))
            {
                var offers = Offers(goal, character).ToList();
                var plot = offers.Count > 0 ? HuntPlot.Of(offers[0].Plot) : null;
                Put(goal, NewRow(character, HuntStep.NoPlot, plot) with { Suggested = plot is not null, Reason = ReasonFor(offers, character) });
            }
        }

        // Someone who already owns a house of their own only enters for another when nobody else could, unless the goal is to
        // move that house.
        private bool Expected(Budget goal, TrackedCharacter character) =>
            EntersByDefault(goal, character, from.Playing, everyEntry)
            && (Said(goal, character.ContentId) is not null
                || goal.Buyer == BuyerType.FreeCompany
                || !OwnsHouse(character, goal.ReplacesEstateId)
                || from.Characters.All(c => !CanEnterFor(goal, c, from.Characters) || OwnsHouse(c, goal.ReplacesEstateId)));

        private bool OwnsHouse(TrackedCharacter character, Guid? except = null) =>
            from.Homes.Any(h => h.Kind == EstateKind.PersonalHouse && h.OwnerCharacterId == character.ContentId && h.Id != except);

        private void Put(Budget? goal, HuntRow row)
        {
            (goal is null ? loose : byGoal[goal.Id]).Add(row);
            Beside([row]);
        }

        // The goal that winning the plot would reach, first of all the one it was chosen for. A small plot doesn't stand under a
        // goal for a medium one: it would count in the chance that somebody wins that.
        private Budget? GoalFor(ulong character, string plotWorld, ResidentialDistrict district, PlotSize? size, BuyerType? buyer, Guid? chosenFor)
        {
            var known = from.Characters.FirstOrDefault(c => c.ContentId == character);
            return goals
                .Where(g => buyer is null || g.Buyer == buyer)
                .Where(g => known is null ? g.Buyer == BuyerType.FreeCompany : CanEnterFor(g, known, from.Characters))
                .Where(g => HousingGoals.Fits(g, plotWorld, district, size))
                .OrderByDescending(g => g.Id == chosenFor)
                .ThenByDescending(g => Said(g, character) == true)
                .ThenByDescending(g => g.Scope == BudgetScope.Character && g.CharacterId == character)
                .FirstOrDefault();
        }

        private HuntRow NewRow(TrackedCharacter character, HuntStep step, HuntPlot? plot)
        {
            var (missing, collect) = plot is null ? (0, 0) : from.MissingFor(character.ContentId, plot.Price);
            return new HuntRow
            {
                CharacterId = character.ContentId,
                Name = character.Name,
                World = character.HomeWorldName,
                News = from.News(character.HomeWorldName),
                Step = step,
                Plot = plot,
                Playing = character.ContentId == from.Playing,
                Elsewhere = world is not null && !SameWorld(world, character.HomeWorldName),
                Short = missing,
                Collect = collect,
                DueAt = from.Now.PhaseEndsAt,
                LastDay = from.Now.Phase == LotteryPhase.Entry && from.Now.Remaining <= PlaceNotes.LastDayWithin,
            };
        }

        private HuntRow RowOf(LotteryEntry entry)
        {
            var now = from.Now.At;
            var cycle = from.Entries.CycleOf(entry);
            var known = from.Characters.FirstOrDefault(c => c.ContentId == entry.CharacterId);
            var over = now >= cycle.EndsAt;
            var (step, due) = EntryStage.DepositOf(entry.Outcome, cycle, now) switch
            {
                DepositState.ClaimDue => over ? (HuntStep.ClaimOver, (DateTimeOffset?)null) : (HuntStep.Won, cycle.EndsAt),
                DepositState.PaidForPlot => (HuntStep.Claimed, null),
                DepositState.HalfKept => (HuntStep.NotClaimed, null),
                DepositState.RefundDue => (HuntStep.NotWon, cycle.EndsAt + EntryLedger.RefundWindow),
                DepositState.Refunded => (HuntStep.Refunded, null),
                DepositState.RefundExpired => (HuntStep.RefundGone, null),
                _ => over ? (HuntStep.ToRecord, null)
                    : now >= cycle.ResultsStartAt ? (HuntStep.ToCheck, cycle.EndsAt)
                    : (HuntStep.Entered, cycle.ResultsStartAt),
            };
            return new HuntRow
            {
                CharacterId = entry.CharacterId,
                Name = known?.Name ?? "Unknown character",
                Step = step,
                Entry = entry,
                Plot = new HuntPlot(entry.World, entry.District, entry.Ward, entry.Plot, entry.Size, entry.Deposit, from.Find(entry.World, entry.District, entry.Ward, entry.Plot)),
                Playing = known is not null && known.ContentId == from.Playing,
                Elsewhere = known is not null && world is not null && !SameWorld(world, known.HomeWorldName),
                DueAt = due,
            };
        }

        // First the plot where one more entry adds the most to the chance of a win, the same way the plan shares entries out
        // (EntryWays). A plot the character can pay for goes before one they can't.
        public IEnumerable<HuntPlot> Ranked(Budget? goal, TrackedCharacter character) =>
            Offers(goal, character).Select(o => HuntPlot.Of(o.Plot));

        private IEnumerable<Opportunity> Offers(Budget? goal, TrackedCharacter character) =>
            from.Plots
                .Where(o => o.Open && o.Eligibility.Status != EligibilityStatus.Ineligible && SameWorld(o.Plot.World, character.HomeWorldName))
                .Where(o => goal is null ? o.Plot.AllowsPersonal : HousingGoals.Wants(goal, o.Plot))
                .OrderByDescending(o => CanPay(character, o))
                .ThenByDescending(Gain)
                .ThenBy(o => o.Plot.Price);

        // Without their gil every plot counts as one they can pay for.
        private bool CanPay(TrackedCharacter character, Opportunity o) =>
            from.Gil.FirstOrDefault(g => g.CharacterId == character.ContentId) is not { } gil || o.Plot.Price <= gil.Total;

        private PickReason ReasonFor(List<Opportunity> offers, TrackedCharacter character) =>
            offers.Count == 0 ? PickReason.Best
                : from.Weight(offers[0].Plot) > 1 ? PickReason.Favourite
                : offers.Any(o => !CanPay(character, o) && Chance(o) > Chance(offers[0])) && CanPay(character, offers[0]) ? PickReason.Affordable
                : PickReason.Best;

        // The chance the page shows and Plan goes by, so that the best plot has the best chance on the page:
        // Opportunity.RankingChance is lower for an unsure one, which only Plots says.
        private static double Chance(Opportunity o) => o.Outlook?.ProjectedChance ?? o.Outlook?.CurrentChance ?? 0;

        private double Gain(Opportunity o)
        {
            // The chance is for the entries already counted on for that plot, or for one when there are none.
            var chance = Chance(o);
            return chance <= 0 ? 0
                : LotteryStrategy.Gain((o.Outlook?.OddsEntries ?? 1) * (1 - chance) / chance, mine.GetValueOrDefault(HuntPlot.Of(o.Plot).Key), 1, from.Weight(o.Plot));
        }

        private IReadOnlyList<HuntRow> InOrder(List<HuntRow> rows, List<TrackedCharacter> order) =>
            rows.OrderBy(r => order.FindIndex(c => c.ContentId == r.CharacterId) is >= 0 and var i ? i : int.MaxValue).ToList();

        private List<TrackedCharacter> OthersFor(Budget goal, List<HuntRow> rows, IReadOnlyList<LotteryEntry> entered, List<TrackedCharacter> order) =>
            from.Now.Phase != LotteryPhase.Entry ? []
                : order.Where(c => rows.All(r => r.CharacterId != c.ContentId)
                    && entered.All(e => e.CharacterId != c.ContentId)
                    && CanEnterFor(goal, c, from.Characters)).ToList();

        private List<HuntRow> Earlier()
        {
            var current = from.Now.Cycle.EntryStartsAt;
            return everyEntry
                .Where(e => e.CycleStart < current)
                .Select(RowOf)
                .Where(r => r.Step is HuntStep.NotWon or HuntStep.ToRecord or HuntStep.ClaimOver)
                .OrderBy(r => r.DueAt ?? DateTimeOffset.MaxValue)
                .ThenByDescending(r => r.Entry!.CycleStart)
                .ToList();
        }
    }
}
