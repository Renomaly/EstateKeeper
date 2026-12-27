using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Entries;

/// <summary>Records lottery entries and works out deadlines, totals and what needs doing.</summary>
public sealed class EntryLedger
{
    /// <summary>How long a losing entry's refund can be collected after results close.</summary>
    public static readonly TimeSpan RefundWindow = TimeSpan.FromDays(90);

    private readonly List<LotteryEntry> entries;
    private readonly LotteryClock clock;

    /// <summary>Initializes a new instance of the <see cref="EntryLedger"/> class.</summary>
    /// <param name="entries">The stored list, which the ledger edits in place.</param>
    /// <param name="clock">The lottery schedule.</param>
    public EntryLedger(List<LotteryEntry> entries, LotteryClock clock)
    {
        this.entries = entries ?? throw new ArgumentNullException(nameof(entries));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Gets every entry, newest cycle first.</summary>
    public IReadOnlyList<LotteryEntry> All =>
        entries.OrderByDescending(e => e.CycleStart).ThenBy(e => e.RecordedAt).ToList();

    /// <summary>Finds an entry by id.</summary>
    public LotteryEntry? Find(Guid id) => entries.Find(e => e.Id == id);

    /// <summary>Gets the entries placed in the cycle containing <paramref name="now"/>.</summary>
    public IReadOnlyList<LotteryEntry> InCycle(DateTimeOffset now)
    {
        var start = clock.CycleAt(now).EntryStartsAt;
        return All.Where(e => e.CycleStart == start).ToList();
    }

    /// <summary>
    /// Records a new entry in the current cycle. The game allows one entry per character per cycle,
    /// and entries can only be placed during the entry period.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entry breaks a game rule.</exception>
    public LotteryEntry Add(LotteryEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return clock.StateAt(now).Phase == LotteryPhase.Entry ? AddMissed(entry, now)
            : throw new InvalidOperationException("Entries can only be placed during the entry period.");
    }

    /// <summary>
    /// Records an entry the player adds by hand because EstateKeeper missed it. It was made in the current cycle, and can still
    /// be added once results are out.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entry breaks a game rule.</exception>
    public LotteryEntry AddMissed(LotteryEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Ward is < 1 or > HousingInfo.Wards)
        {
            throw new InvalidOperationException($"Ward must be between 1 and {HousingInfo.Wards}.");
        }

        if (entry.Plot is < 1 or > HousingInfo.PlotsPerWard)
        {
            throw new InvalidOperationException($"Plot must be between 1 and {HousingInfo.PlotsPerWard}.");
        }

        if (entry.Deposit <= 0)
        {
            throw new InvalidOperationException("The deposit must be more than 0 gil.");
        }

        var cycleStart = clock.StateAt(now).Cycle.EntryStartsAt;
        if (entries.Any(e => e.CharacterId == entry.CharacterId && e.CycleStart == cycleStart))
        {
            throw new InvalidOperationException("This character already has an entry this cycle.");
        }

        entry.CycleStart = cycleStart;
        entry.Outcome = EntryOutcome.Entered;
        entry.RecordedAt = now;
        entries.Add(entry);
        return entry;
    }

    /// <summary>How far back a placard result can reach: one full cycle plus a day of slack.</summary>
    private static readonly TimeSpan ResultReach = TimeSpan.FromDays(10);

    /// <summary>
    /// Finds the entry a placard's result belongs to: the character's newest entry for that plot that is still waiting
    /// on its result. Null when there is none, for example when the entry was never recorded.
    /// </summary>
    public LotteryEntry? AwaitingResult(ulong characterId, ResidentialDistrict district, int ward, int plot, DateTimeOffset now) => All
        .Where(e => e.CharacterId == characterId && e.Outcome == EntryOutcome.Entered
            && e.District == district && e.Ward == ward && e.Plot == plot
            && now - e.CycleStart < ResultReach)
        .FirstOrDefault();

    /// <summary>How long after a placard was open gil can still be the deposit collected at it.</summary>
    private static readonly TimeSpan RefundReach = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Finds the entry whose deposit just came back, or null when the gil is something else. The game says "You obtain
    /// N gil." for every bit of gil a character picks up, so it only counts as a deposit when all of these hold: the
    /// placard of the entry's plot is open or was a moment ago, the entry didn't win and results are out, and the
    /// amount is what was paid or a price plots are sold at (a deposit recorded by hand can be off). An entry still
    /// marked waiting counts too: EstateKeeper can miss the result prompt (QA on PR 68, 2026-12-21).
    /// </summary>
    public LotteryEntry? RefundCandidate(ulong characterId, PlacardVisit? visit, long gil, DateTimeOffset now)
    {
        if (visit is null || visit.CharacterId != characterId || now - visit.At > RefundReach)
        {
            return null;
        }

        return Holding(now)
            .Where(e => e.CharacterId == characterId
                && (e.Outcome == EntryOutcome.Lost || (e.Outcome == EntryOutcome.Entered && now >= CycleOf(e).ResultsStartAt))
                && e.District == visit.District && e.Ward == visit.Ward && e.Plot == visit.Plot
                && (e.Deposit == gil || Enum.GetValues<PlotSize>().Any(s => HousingCosts.PlotTiers(s).Contains(gil))))
            .MaxBy(e => e.CycleStart);
    }

    /// <summary>Marks an entry refunded, through Lost when it was still waiting on its result.</summary>
    /// <exception cref="InvalidOperationException">The entry can't have been refunded (it won, or is already settled).</exception>
    public void MarkRefunded(Guid id)
    {
        var entry = Find(id) ?? throw new InvalidOperationException("Unknown entry.");
        if (entry.Outcome == EntryOutcome.Entered)
        {
            SetOutcome(id, EntryOutcome.Lost);
        }

        SetOutcome(id, EntryOutcome.Refunded);
    }

    /// <summary>
    /// Records a win the game announced at the placard for an entry EstateKeeper never saw being placed (Renomaly's
    /// capture, 2026-12-21: "Congratulations! You are the winner of this lottery."). Only during the results period, and
    /// only when the character has nothing recorded for that cycle, since the game allows one entry per character.
    /// </summary>
    /// <exception cref="InvalidOperationException">It's not the results period, or the entry breaks a game rule.</exception>
    public LotteryEntry AddWon(LotteryEntry entry, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var state = clock.StateAt(now);
        if (state.Phase != LotteryPhase.Results)
        {
            throw new InvalidOperationException("A win can only be announced during the results period.");
        }

        if (entry.Ward is < 1 or > HousingInfo.Wards || entry.Plot is < 1 or > HousingInfo.PlotsPerWard)
        {
            throw new InvalidOperationException("That isn't a valid plot.");
        }

        if (entry.Deposit <= 0)
        {
            throw new InvalidOperationException("The deposit must be more than 0 gil.");
        }

        var cycleStart = state.Cycle.EntryStartsAt;
        if (entries.Any(e => e.CharacterId == entry.CharacterId && e.CycleStart == cycleStart))
        {
            throw new InvalidOperationException("This character already has an entry recorded for this cycle.");
        }

        entry.CycleStart = cycleStart;
        entry.Outcome = EntryOutcome.Won;
        entry.RecordedAt = now;
        entries.Add(entry);
        return entry;
    }

    /// <summary>
    /// Marks the character's won entry for that plot as claimed when the game says the deed was bought. An entry still
    /// waiting on its result is moved through Won first, since a plot can only be bought by its winner. Null when no
    /// recent entry for that plot is open.
    /// </summary>
    public LotteryEntry? MarkClaimed(ulong characterId, ResidentialDistrict district, int ward, int plot, DateTimeOffset now)
    {
        var entry = All.FirstOrDefault(e => e.CharacterId == characterId
            && e.Outcome is EntryOutcome.Entered or EntryOutcome.Won
            && e.District == district && e.Ward == ward && e.Plot == plot
            && now - e.CycleStart < ResultReach);
        if (entry is null)
        {
            return null;
        }

        Set(entry, EntryOutcome.Claimed);
        return entry;
    }

    /// <summary>
    /// Marks wins claimed when the plot is already one of the player's homes (Renomaly, 2026-12-23): the claim message can
    /// be missed, for example when the plot was claimed on another PC or before EstateKeeper read that message, but
    /// the game listing the house for the winner proves it. Only a listing from after the results came out counts. An
    /// entry still waiting on its result counts for a personal house; a Free Company house could have been won by
    /// another member's entry, so there the win itself must be recorded.
    /// </summary>
    /// <returns>The entries that were marked claimed.</returns>
    public IReadOnlyList<LotteryEntry> ClaimOwned(IEnumerable<Estate> homes)
    {
        ArgumentNullException.ThrowIfNull(homes);
        var claimed = new List<LotteryEntry>();
        foreach (var home in homes.Where(h => h.CanBeDemolished && h.NotListedSince is null && h.LastListedAt is not null))
        {
            // Each character's newest entry for the plot: an older win there was not the one that got the house.
            var newest = All
                .Where(e => home.VisitCounts(e.CharacterId)
                    && string.Equals(e.World, home.World, StringComparison.OrdinalIgnoreCase)
                    && e.District == home.District && e.Ward == home.Ward && e.Plot == home.Plot)
                .DistinctBy(e => e.CharacterId);
            foreach (var entry in newest)
            {
                var open = entry.Outcome == EntryOutcome.Won
                    || (entry.Outcome == EntryOutcome.Entered && home.Kind == EstateKind.PersonalHouse);
                if (!open || home.LastListedAt < CycleOf(entry).ResultsStartAt)
                {
                    continue;
                }

                Set(entry, EntryOutcome.Claimed);
                entry.Buyer = home.Kind == EstateKind.FreeCompanyHouse ? BuyerType.FreeCompany : BuyerType.Personal;
                claimed.Add(entry);
            }
        }

        return claimed;
    }

    /// <summary>Sets an entry's outcome.</summary>
    /// <exception cref="InvalidOperationException">The change is not a valid next step.</exception>
    public void SetOutcome(Guid id, EntryOutcome outcome)
    {
        var entry = Find(id) ?? throw new InvalidOperationException("Unknown entry.");
        if (!NextOutcomes(entry.Outcome).Contains(outcome))
        {
            throw new InvalidOperationException($"An entry that is {entry.Outcome} cannot become {outcome}.");
        }

        Set(entry, outcome);
    }

    /// <summary>
    /// Corrects an entry's outcome by hand to any other outcome, for example when a result was recorded by mistake.
    /// Unlike <see cref="SetOutcome"/>, which only allows the next step, this can go back.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entry doesn't exist.</exception>
    public void Correct(Guid id, EntryOutcome outcome)
    {
        Set(Find(id) ?? throw new InvalidOperationException("Unknown entry."), outcome);
    }

    // A win put right to something else and back is a new one to celebrate.
    private static void Set(LotteryEntry entry, EntryOutcome outcome)
    {
        entry.Outcome = outcome;
        entry.WinSeenAt = null;
    }

    /// <summary>Gets the outcomes an entry can move to next.</summary>
    public static IReadOnlyList<EntryOutcome> NextOutcomes(EntryOutcome current) => current switch
    {
        EntryOutcome.Entered => [EntryOutcome.Won, EntryOutcome.Lost],
        EntryOutcome.Won => [EntryOutcome.Claimed, EntryOutcome.Forfeited],
        EntryOutcome.Lost => [EntryOutcome.Refunded],
        _ => [],
    };

    /// <summary>Removes an entry, for example one recorded by mistake.</summary>
    public bool Remove(Guid id) => entries.RemoveAll(e => e.Id == id) > 0;

    /// <summary>Gets the cycle an entry belongs to. It starts when the entry says, also after the schedule has moved.</summary>
    public LotteryCycle CycleOf(LotteryEntry entry) => clock.CycleFrom(entry.CycleStart);

    /// <summary>
    /// Gets the entries whose deposit is still tied up at <paramref name="now"/>: awaiting a result, won but not yet
    /// claimed, or not won with the refund still collectable. A refund left past its 90-day window can't come back, so
    /// it no longer counts (QA on PR 69).
    /// </summary>
    public IReadOnlyList<LotteryEntry> Holding(DateTimeOffset now) => entries
        .Where(e => EntryStage.DepositOf(e.Outcome, CycleOf(e), now) is DepositState.Held or DepositState.ClaimDue or DepositState.RefundDue)
        .ToList();

    /// <summary>Gets the gil still tied up in deposits at <paramref name="now"/> (see <see cref="Holding"/>).</summary>
    public long GilHeldAt(DateTimeOffset now) => Holding(now).Sum(e => e.Deposit);

    /// <summary>Counts entries still waiting on a result.</summary>
    public int ActiveCount => entries.Count(e => e.Outcome == EntryOutcome.Entered);

    /// <summary>Lists what needs doing, most urgent deadline first.</summary>
    public IReadOnlyList<ActionItem> ActionItems(DateTimeOffset now)
    {
        var items = new List<ActionItem>();
        foreach (var entry in entries)
        {
            var cycle = CycleOf(entry);
            switch (entry.Outcome)
            {
                case EntryOutcome.Entered when now >= cycle.EndsAt:
                    items.Add(new ActionItem(ActionKind.RecordResult, entry, null));
                    break;
                case EntryOutcome.Entered when now >= cycle.ResultsStartAt:
                    items.Add(new ActionItem(ActionKind.CheckResult, entry, cycle.EndsAt));
                    break;
                case EntryOutcome.Won when now < cycle.EndsAt:
                    items.Add(new ActionItem(ActionKind.ClaimPlot, entry, cycle.EndsAt));
                    break;
                case EntryOutcome.Lost when now < cycle.EndsAt + RefundWindow:
                    items.Add(new ActionItem(ActionKind.CollectRefund, entry, cycle.EndsAt + RefundWindow));
                    break;
            }
        }

        return items
            .OrderBy(i => i.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(i => i.IsUrgent)
            .ToList();
    }
}
