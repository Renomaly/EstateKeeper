namespace EstateKeeper.Core.Decorating;

/// <summary>Where one purchase of a shopping run stands.</summary>
public enum PurchaseState
{
    /// <summary>Decided on, nothing sent to the game yet.</summary>
    Planned,

    /// <summary>Sent to the game; the result isn't known yet.</summary>
    Sent,

    /// <summary>The pieces arrived and the gil left.</summary>
    Confirmed,

    /// <summary>Reliably didn't happen: nothing arrived and no gil left while the run was watching.</summary>
    Failed,

    /// <summary>Sent, and what happened can't be told. The player decides.</summary>
    Uncertain,
}

/// <summary>What the bags and the purse say about a purchase that was sent.</summary>
public enum PurchaseEvidence
{
    /// <summary>Neither the item count nor the gil changed.</summary>
    NoChange,

    /// <summary>The count rose and the gil fell: it went through.</summary>
    Bought,

    /// <summary>Only one of the two changed, or gil fell by an amount that doesn't fit.</summary>
    Unclear,
}

/// <summary>One purchase of a run (plan Phase 5): recorded before it's sent, so it can never be sent twice.</summary>
public sealed class LedgerEntry
{
    /// <summary>Gets or sets the entry's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>
    /// Gets or sets whether this is the HQ need of an item a run bought in both qualities (restructure phase 3), kept
    /// apart from the NQ need of the same item. False in older saves and for every other line, and then not saved, so
    /// saves look as they did before.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hq { get; set; }

    /// <summary>Gets or sets the item's name, for the report.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the world or merchant it's bought at.</summary>
    public string Where { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether it's a market board purchase.</summary>
    public bool Market { get; set; }

    /// <summary>Gets or sets how many pieces the purchase is for.</summary>
    public int Quantity { get; set; }

    /// <summary>Gets or sets what it should cost in all, tax included.</summary>
    public long Price { get; set; }

    /// <summary>
    /// Gets or sets the currency item an exchange purchase is paid in (Poetics, scrips), or 0 for gil. Price, Paid
    /// and GilBefore are then in that currency, and the purchase counts towards neither the gil limit nor the gil to keep.
    /// </summary>
    public uint Currency { get; set; }

    /// <summary>Gets or sets the currency's short name ("Poetics") for an exchange purchase, or null for gil.</summary>
    public string? CurrencyName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the purchase was written off only because nothing had changed when
    /// the wait ran out. The game may still deliver it, so it's looked at again before the next purchase.
    /// </summary>
    public bool TimedOut { get; set; }

    /// <summary>
    /// Gets or sets the gil that left during a trip and was counted as its teleport fee, but may have paid for this
    /// purchase, written off by then. It comes out of the fees if the pieces turn up.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long CountedAsFee { get; set; }

    /// <summary>Gets or sets how many of the item were in the bags before sending.</summary>
    public int CountBefore { get; set; }

    /// <summary>Gets or sets the gil on hand before sending.</summary>
    public long GilBefore { get; set; }

    /// <summary>Gets or sets where the purchase stands.</summary>
    public PurchaseState State { get; set; } = PurchaseState.Planned;

    /// <summary>Gets or sets how many pieces arrived (confirmed purchases).</summary>
    public int Got { get; set; }

    /// <summary>Gets or sets the gil that left (confirmed purchases).</summary>
    public long Paid { get; set; }

    /// <summary>Gets or sets when the state last changed.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets why it failed or is uncertain.</summary>
    public string? Reason { get; set; }
}

/// <summary>One thing a run set out to buy at one place, kept so an interrupted run knows what is still missing.</summary>
public sealed class LedgerPlanLine
{
    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>
    /// Gets or sets whether this is the HQ need of an item a run bought in both qualities (restructure phase 3), kept
    /// apart from the NQ need of the same item. False in older saves and for every other line, and then not saved, so
    /// saves look as they did before.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hq { get; set; }

    /// <summary>Gets or sets the item's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets how many were planned there.</summary>
    public int Quantity { get; set; }

    /// <summary>Gets or sets the world or merchant.</summary>
    public string Where { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the price for one the piece was first authorised at (a market price before tax, or a merchant's
    /// price). A continued run hands the first run's price on, so ceilings never climb from run to run.
    /// </summary>
    public long Price { get; set; }

    /// <summary>
    /// Gets or sets why the run left the piece out from the start (the player declined a price above its ceiling in
    /// the review of a continued run); null when the run set out to buy it.
    /// </summary>
    public string? LeftOut { get; set; }
}

/// <summary>
/// The purchases of one shopping run and what the run is allowed to spend (plan Phase 5; Renomaly approved the
/// recovery rules 2026-12-13): a purchase is recorded before it's sent, only a planned one can be sent, a purchase
/// counts as bought only on reliable evidence, and nothing more is spent while one is uncertain.
/// </summary>
public sealed class RunLedger
{
    /// <summary>Gets or sets the run's id.</summary>
    public Guid RunId { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the project the run is for; null for the unsorted wishlist.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Gets or sets the project's name, for messages.</summary>
    public string ProjectName { get; set; } = string.Empty;

    /// <summary>Gets or sets the character the run belongs to.</summary>
    public ulong ContentId { get; set; }

    /// <summary>Gets or sets when the run started.</summary>
    public DateTimeOffset Started { get; set; }

    /// <summary>Gets or sets the estimate the player saw at the start.</summary>
    public long Estimate { get; set; }

    /// <summary>Gets or sets the most the run may spend, as the player confirmed it.</summary>
    public long Limit { get; set; }

    /// <summary>Gets or sets the gil the run never goes below.</summary>
    public long KeepGil { get; set; }

    /// <summary>Gets or sets the price tolerance in percent.</summary>
    public int TolerancePercent { get; set; }

    /// <summary>Gets or sets a value indicating whether the run ended by itself or was stopped by the player.</summary>
    public bool Closed { get; set; }

    /// <summary>Gets or sets the purchases, in order.</summary>
    public List<LedgerEntry> Entries { get; set; } = [];

    /// <summary>Gets or sets the pieces the run's list needs in all, for the report of a run that was cut off.</summary>
    public int Needed { get; set; }

    /// <summary>Gets or sets the pieces of the list owned when the run started.</summary>
    public int HaveBefore { get; set; }

    /// <summary>
    /// Gets or sets the lists a run of several shops for, in picked order, as they stood at the start (Wanted, Needed
    /// and HaveBefore filled), so a cut-off run still reports under each of them (Renomaly, 2026-12-15).
    /// </summary>
    public List<RunRecordProject> Lists { get; set; } = [];

    /// <summary>Gets or sets what each of those lists wanted of each item.</summary>
    public List<RunShare> Shares { get; set; } = [];

    /// <summary>
    /// Gets or sets what the run set out to buy, as planned at the start, so the report of an interrupted run can
    /// say what is still to buy and "Continue run" can plan it (Renomaly approved
    /// estatekeeper/continue-run-concept.png, 2026-12-15). Empty in ledgers saved before it was kept.
    /// </summary>
    public List<LedgerPlanLine> PlannedLines { get; set; } = [];

    /// <summary>
    /// Gets or sets the limit the player first agreed to, when this run continues an interrupted one; 0 when the
    /// run isn't a continuation. Kept through every continued run, also when a later limit was raised.
    /// </summary>
    public long OriginalLimit { get; set; }

    /// <summary>Gets or sets what the runs this one continues had spent, for the report.</summary>
    public long SpentBefore { get; set; }

    /// <summary>Gets or sets the lists with a spending limit of their own, or null when none has one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<RunCap>? Caps { get; set; }

    /// <summary>
    /// Gets or sets the most the run may pay in each currency, by its item, or null when only the balance limits it. A
    /// currency that isn't named may then not be spent at all.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<uint, long>? CurrencyLimits { get; set; }

    /// <summary>Gets or sets what the run's teleports cost, which isn't in what it spent; null when it wasn't counted, as in older saves.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? TeleportFees { get; set; }

    /// <summary>Gets or sets a value indicating whether the player raised this continued run's limit in its review.</summary>
    public bool LimitRaised { get; set; }

    /// <summary>
    /// Gets or sets why the run was interrupted, when the plugin saw it coming (a reload, a logout); null when it
    /// didn't (a crash, a lost connection).
    /// </summary>
    public string? Interruption { get; set; }

    /// <summary>
    /// Gets each list's part of what the run is known to have bought: confirmed purchases only, the first list picked
    /// getting its pieces first. Empty for a run of one list.
    /// </summary>
    /// <returns>One entry per list, in picked order.</returns>
    public List<RunRecordProject> ListsNow()
    {
        if (Lists.Count < 2)
        {
            return [];
        }

        var bought = Entries.Where(e => e.State == PurchaseState.Confirmed && e.ItemId != 0 && e.Got > 0)
            .GroupBy(e => EstateKeeper.Core.Shopping.MixedQuality.Of(e.ItemId, e.Hq))
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Got));
        var given = RunShares.Allocate(Shares, bought);
        return [.. Lists.Select(list =>
        {
            var got = given.FirstOrDefault(g => g.ProjectId == list.ProjectId).Quantity;
            return new RunRecordProject
            {
                ProjectId = list.ProjectId,
                Name = list.Name,
                Wanted = list.Wanted,
                Bought = got,
                Needed = list.Needed,
                HaveBefore = list.HaveBefore,
                HaveAfter = Math.Min(list.Needed, list.HaveBefore + got),
            };
        })];
    }

    /// <summary>
    /// Gets how many pieces of an item the run may have bought for a list, when it stopped before those purchases were
    /// confirmed. What a run of several lists buys goes to the first list picked, then the next.
    /// </summary>
    /// <param name="list">The list; null for the unsorted wishlist.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The pieces only the player can tell about.</returns>
    public int InDoubt(Guid? list, uint itemId)
    {
        var doubted = Uncertain.Where(e => e.ItemId == itemId).Sum(e => e.Quantity);
        if (doubted == 0 || Lists.Count < 2)
        {
            return doubted > 0 && list == ProjectId ? doubted : 0;
        }

        var bought = Entries.Where(e => e.ItemId == itemId && e.State == PurchaseState.Confirmed).Sum(e => e.Got);
        int Given(int pieces) => RunShares.Allocate(Shares.Where(s => s.ItemId == itemId), new Dictionary<uint, int> { [itemId] = pieces })
            .Where(g => g.ProjectId == list).Sum(g => g.Quantity);
        return Given(bought + doubted) - Given(bought);
    }

    /// <summary>Gets what counts against the limit: gil that left, plus what planned, in-flight and uncertain purchases may cost.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Committed => CommittedIn(0);

    /// <summary>Gets what the same purchases come to in one currency.</summary>
    /// <param name="currency">The currency's item, or 0 for gil.</param>
    /// <returns>The sum, in that currency.</returns>
    public long CommittedIn(uint currency) => Entries.Where(e => e.Currency == currency).Sum(e => e.State switch
    {
        PurchaseState.Confirmed => e.Paid,
        PurchaseState.Planned or PurchaseState.Sent or PurchaseState.Uncertain => e.Price,
        _ => 0,
    });

    /// <summary>Gets the gil that reliably left.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Confirmed => Entries.Where(e => e.State == PurchaseState.Confirmed && e.Currency == 0).Sum(e => e.Paid);

    /// <summary>Gets what's left of the authorisation.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Remaining => Math.Max(0, Limit - Committed);

    /// <summary>Gets what each list has paid for so far. A purchase in doubt counts as bought, like it does towards the limit.</summary>
    /// <returns>The parts of every purchase, in order.</returns>
    public IReadOnlyList<RunPart> Parts() => [.. RunCosts.Of(Shares, ProjectId, Counted()).SelectMany(p => p)];

    /// <summary>Gets the list that a purchase would take over its own limit, or null when none.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="hq">Whether it is the item's HQ need.</param>
    /// <param name="quantity">How many pieces.</param>
    /// <param name="price">What it should cost, tax included.</param>
    /// <returns>The list, with what it may still cost now.</returns>
    public RunCap? OverCap(uint itemId, bool hq, int quantity, long price)
    {
        if (Caps is not { Count: > 0 } caps || quantity <= 0)
        {
            return null;
        }

        var parts = RunCosts.Of(Shares, ProjectId, [.. Counted(), (EstateKeeper.Core.Shopping.MixedQuality.Of(itemId, hq), quantity, price)]);
        long Paid(RunCap cap, IEnumerable<RunPart> some) => some.Where(p => p.ProjectId == cap.ListId).Sum(p => p.Gil);
        return caps.Where(c => Paid(c, parts[^1]) is > 0 and var pays && Paid(c, parts.SkipLast(1).SelectMany(p => p)) + pays > c.Left)
            .Select(c => c with { Left = Math.Max(0, c.Left - Paid(c, parts.SkipLast(1).SelectMany(p => p))) }).FirstOrDefault();
    }

    /// <summary>Gets the most that pieces of an item may cost now: what's left for the run, and for the lists that would pay for them.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="hq">Whether it is the item's HQ need.</param>
    /// <param name="quantity">How many pieces.</param>
    /// <returns>The gil, tax included.</returns>
    public long RoomFor(uint itemId, bool hq, int quantity)
    {
        // The largest price that takes no list over its limit. Each pays its share of it, so that's found by halving.
        var (fits, over) = (0L, Remaining);
        if (OverCap(itemId, hq, quantity, over) is null)
        {
            return over;
        }

        while (over - fits > 1)
        {
            var middle = fits + ((over - fits) / 2);
            (fits, over) = OverCap(itemId, hq, quantity, middle) is null ? (middle, over) : (fits, middle);
        }

        return fits;
    }

    // Every purchase in gil that went through, is under way or may have gone through.
    private List<(uint Key, int Pieces, long Gil)> Counted() =>
    [
        .. from e in Entries
           where e.Currency == 0 && e.State != PurchaseState.Failed
           let confirmed = e.State == PurchaseState.Confirmed
           select (EstateKeeper.Core.Shopping.MixedQuality.Of(e.ItemId, e.Hq), confirmed ? e.Got : e.Quantity, confirmed ? e.Paid : e.Price),
    ];

    /// <summary>Gets the purchases the player has to decide on.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<LedgerEntry> Uncertain => Entries.Where(e => e.State == PurchaseState.Uncertain);

    /// <summary>Gets a value indicating whether anything stops the run from spending: an uncertain purchase.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Blocked => Entries.Any(e => e.State == PurchaseState.Uncertain);

    /// <summary>Gets a value indicating whether the run was cut off: not closed, with at least one purchase recorded or sent.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Interrupted => !Closed;

    /// <summary>Classifies what the bags and purse show for a sent purchase.</summary>
    /// <param name="entry">The purchase.</param>
    /// <param name="count">How many of the item are in the bags now.</param>
    /// <param name="gil">Gil on hand now.</param>
    /// <returns>The evidence.</returns>
    public static PurchaseEvidence Evidence(LedgerEntry entry, int count, long gil)
    {
        var arrived = count - entry.CountBefore;
        var paid = entry.GilBefore - gil;
        if (arrived <= 0 && paid == 0)
        {
            return PurchaseEvidence.NoChange;
        }

        // Bought: pieces arrived and gil fell by no more than the purchase could cost (give or take tax rounding). A merchant may sell fewer than
        // asked, so less than the full price is fine; more than it never is. A market listing is sold whole at its own
        // price, so fewer pieces or much less gil is something else: the player bought one by hand, say.
        if (entry.Market && (arrived != entry.Quantity || paid < entry.Price - (entry.Price / 10)))
        {
            return PurchaseEvidence.Unclear;
        }

        return arrived > 0 && arrived <= Math.Max(1, entry.Quantity) && paid > 0 && paid <= entry.Price + Slack(entry)
            ? PurchaseEvidence.Bought
            : PurchaseEvidence.Unclear;
    }

    /// <summary>Gets whether a purchase would take the run over what it may pay in a currency.</summary>
    /// <param name="currency">The currency's item; gil has <see cref="Limit"/>.</param>
    /// <param name="price">What the purchase costs in it.</param>
    /// <returns>True when it may not be made.</returns>
    public bool OverCurrencyLimit(uint currency, long price) =>
        currency != 0 && CurrencyLimits is { } limits && CommittedIn(currency) + price > limits.GetValueOrDefault(currency);

    /// <summary>Records a purchase the run has decided on.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="name">Its name.</param>
    /// <param name="where">The world or merchant.</param>
    /// <param name="market">Whether it's a market board purchase.</param>
    /// <param name="quantity">How many pieces.</param>
    /// <param name="price">What it should cost, tax included.</param>
    /// <param name="now">The time.</param>
    /// <param name="currency">The currency item an exchange is paid in, or 0 for gil (the only one the limit counts).</param>
    /// <param name="currencyName">The currency's short name, for the report.</param>
    /// <returns>The entry, or null when the run may not spend: an uncertain purchase is open, or it's over the limit of the run, of its currency or of the list it's for.</returns>
    public LedgerEntry? Plan(uint itemId, string name, string where, bool market, int quantity, long price, DateTimeOffset now, uint currency = 0, string? currencyName = null, bool hq = false)
    {
        if (Closed || Blocked || quantity <= 0 || price < 0 || OverCurrencyLimit(currency, price) || (currency == 0 && (Committed + price > Limit || OverCap(itemId, hq, quantity, price) is not null)))
        {
            return null;
        }

        var entry = new LedgerEntry { ItemId = itemId, Hq = hq, Name = name, Where = where, Market = market, Quantity = quantity, Price = price, At = now, Currency = currency, CurrencyName = currency == 0 ? null : currencyName };
        Entries.Add(entry);
        return entry;
    }

    /// <summary>Takes back a planned purchase that won't be sent after all.</summary>
    /// <param name="entry">The purchase.</param>
    public void Drop(LedgerEntry entry)
    {
        if (entry.State == PurchaseState.Planned)
        {
            Entries.Remove(entry);
        }
    }

    /// <summary>
    /// Marks a planned purchase as sent, with the bags and purse as they are. Only a planned purchase can be sent,
    /// and only when the gil to keep allows it; anything else returns false and must not reach the game.
    /// </summary>
    /// <param name="entry">The purchase.</param>
    /// <param name="count">How many of the item are in the bags.</param>
    /// <param name="gil">Gil on hand.</param>
    /// <param name="now">The time.</param>
    /// <returns>True when the caller may send it.</returns>
    public bool Send(LedgerEntry entry, int count, long gil, DateTimeOffset now)
    {
        if (Closed || entry.State != PurchaseState.Planned || !Entries.Contains(entry) || (entry.Currency == 0 ? gil - entry.Price < KeepGil : gil < entry.Price)
            || Entries.Any(e => e != entry && e.State is PurchaseState.Uncertain or PurchaseState.Sent))
        {
            return false;
        }

        entry.CountBefore = count;
        entry.GilBefore = gil;
        entry.State = PurchaseState.Sent;
        entry.At = now;
        return true;
    }

    /// <summary>
    /// Looks at the bags and purse for a sent purchase while the run is watching. Confirms it on reliable evidence.
    /// Once <paramref name="timedOut"/>, no change at all means it failed, and anything unclear becomes uncertain.
    /// </summary>
    /// <param name="entry">The purchase.</param>
    /// <param name="count">How many of the item are in the bags now.</param>
    /// <param name="gil">Gil on hand now.</param>
    /// <param name="timedOut">Whether the run has waited long enough.</param>
    /// <param name="now">The time.</param>
    /// <returns>The entry's state afterwards.</returns>
    public PurchaseState Observe(LedgerEntry entry, int count, long gil, bool timedOut, DateTimeOffset now)
    {
        if (entry.State != PurchaseState.Sent)
        {
            return entry.State;
        }

        var evidence = Evidence(entry, count, gil);
        if (evidence == PurchaseEvidence.Bought)
        {
            Settle(entry, PurchaseState.Confirmed, count - entry.CountBefore, entry.GilBefore - gil, null, now);
        }
        else if (timedOut)
        {
            if (evidence == PurchaseEvidence.NoChange)
            {
                Settle(entry, PurchaseState.Failed, 0, 0, "nothing arrived and no gil left", now);
                entry.TimedOut = true;
            }
            else
            {
                Settle(entry, PurchaseState.Uncertain, 0, 0, "the bags and the gil don't agree on whether it went through", now);
            }
        }

        return entry.State;
    }

    /// <summary>
    /// Looks again at the last purchase when it was written off on a timeout (follow-up review, 2026-12-15): a slow
    /// answer from the game must not turn into a second purchase. Call it before anything else is sent, while the
    /// bags can only have gained the item through that purchase. Pieces that arrived with gil that fits confirm it;
    /// pieces with gil that doesn't fit (a teleport fee in between, say) make it uncertain, which blocks spending
    /// until the player answers.
    /// </summary>
    /// <param name="countOf">How many of an item are in the bags now.</param>
    /// <param name="gil">Gil on hand now.</param>
    /// <param name="now">The time.</param>
    /// <returns>The purchase when its state changed; null when there's nothing to look at or still no change.</returns>
    public LedgerEntry? LateArrival(Func<uint, int> countOf, long gil, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(countOf);
        if (Entries.Count == 0 || Entries[^1] is not { State: PurchaseState.Failed, TimedOut: true } last)
        {
            return null;
        }

        // Only pieces arriving count as a sign: gil also leaves for teleports between the two purchases.
        var count = countOf(last.ItemId);
        if (count <= last.CountBefore)
        {
            return null;
        }

        var evidence = Evidence(last, count, gil);

        last.TimedOut = false;
        TeleportFees -= last.CountedAsFee;
        if (evidence == PurchaseEvidence.Bought)
        {
            Settle(last, PurchaseState.Confirmed, count - last.CountBefore, last.GilBefore - gil, "arrived after the wait ran out", now);
        }
        else
        {
            Settle(last, PurchaseState.Uncertain, 0, 0, "it seemed to fail, but the bags or the gil changed afterwards", now);
        }

        return last;
    }

    /// <summary>
    /// Looks at purchases written off on a timeout with others made since. The gil can't tell any more, but more pieces
    /// in the bags than the run's other purchases explain mean one may have landed after all. It becomes uncertain, which
    /// blocks spending until the player answers.
    /// </summary>
    /// <param name="countOf">How many of an item are in the bags now.</param>
    /// <param name="now">The time.</param>
    /// <returns>The purchase now in doubt; null when the bags hold nothing unexplained.</returns>
    public LedgerEntry? LateDoubt(Func<uint, int> countOf, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(countOf);
        for (var i = 0; i < Entries.Count; i++)
        {
            if (Entries[i] is not { State: PurchaseState.Failed, TimedOut: true } late)
            {
                continue;
            }

            var since = Entries.Skip(i + 1).Where(e => e.ItemId == late.ItemId).ToList();
            if (since.Exists(e => e.State is PurchaseState.Sent or PurchaseState.Uncertain)
                || countOf(late.ItemId) <= late.CountBefore + since.Where(e => e.State == PurchaseState.Confirmed).Sum(e => e.Got))
            {
                continue;
            }

            late.TimedOut = false;
            TeleportFees -= late.CountedAsFee;
            Settle(late, PurchaseState.Uncertain, 0, 0, "it seemed to fail, but more pieces turned up later", now);
            return late;
        }

        return null;
    }

    /// <summary>
    /// Takes over what an earlier run wrote off on a timeout and may still land, counted from the bags as they are now.
    /// Call it before anything is bought.
    /// </summary>
    /// <param name="earlier">The earlier run, with nothing landed yet.</param>
    /// <param name="countOf">How many of an item are in the bags now.</param>
    /// <param name="purseOf">What's on hand of a currency now; 0 is gil.</param>
    public void WatchFor(RunLedger earlier, Func<uint, int> countOf, Func<uint, long> purseOf)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(countOf);
        ArgumentNullException.ThrowIfNull(purseOf);
        foreach (var late in earlier.Entries.Where(e => e is { State: PurchaseState.Failed, TimedOut: true }))
        {
            Entries.Add(new LedgerEntry
            {
                ItemId = late.ItemId,
                Hq = late.Hq,
                Name = late.Name,
                Where = late.Where,
                Market = late.Market,
                Quantity = late.Quantity,
                Price = late.Price,
                Currency = late.Currency,
                CurrencyName = late.CurrencyName,
                CountBefore = countOf(late.ItemId),
                GilBefore = purseOf(late.Currency),
                State = PurchaseState.Failed,
                TimedOut = true,
                Reason = late.Reason,
                At = late.At,
            });
        }
    }

    /// <summary>
    /// Counts gil that left during a trip as its teleport fee. About the price of a purchase written off on a timeout,
    /// it may be that one landing instead, and only the pieces can tell.
    /// </summary>
    /// <param name="gil">The gil that left.</param>
    /// <returns>True when it may have been such a purchase, so the trip's own fee may still follow.</returns>
    public bool AddFee(long gil)
    {
        TeleportFees = (TeleportFees ?? 0) + gil;
        if (Entries.Find(e => e is { State: PurchaseState.Failed, TimedOut: true, Currency: 0, CountedAsFee: 0 }
            && gil >= e.Price - (e.Price / 10) && gil <= e.Price + Slack(e)) is not { } late)
        {
            return false;
        }

        late.CountedAsFee = gil;
        return true;
    }

    /// <summary>The run moved pieces between the bags and a retainer, so a purchase that may still land counts from there.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="change">How many pieces came into the bags; less than 0 when they left.</param>
    public void BagsChanged(uint itemId, int change)
    {
        foreach (var late in Entries.Where(e => e.ItemId == itemId && e is { State: PurchaseState.Failed, TimedOut: true }))
        {
            late.CountBefore += change;
        }
    }

    /// <summary>
    /// After a reload, crash or disconnect: every purchase that was in flight becomes uncertain, because the run
    /// wasn't watching and the game may not have reported it yet. Planned ones that never left are dropped.
    /// </summary>
    /// <param name="now">The time.</param>
    /// <returns>How many purchases became uncertain.</returns>
    public int Recover(DateTimeOffset now)
    {
        Entries.RemoveAll(e => e.State == PurchaseState.Planned);
        var changed = 0;
        foreach (var entry in Entries.Where(e => e.State == PurchaseState.Sent))
        {
            Settle(entry, PurchaseState.Uncertain, 0, 0, "the run was interrupted while this purchase was being made", now);
            changed++;
        }

        return changed;
    }

    /// <summary>
    /// Settles an uncertain purchase from the bags and purse once they can be read again. Only clear proof that it
    /// went through settles it; no change is not proof that it failed, so it stays uncertain for the player.
    /// </summary>
    /// <param name="entry">The purchase.</param>
    /// <param name="count">How many of the item are in the bags now.</param>
    /// <param name="gil">Gil on hand now.</param>
    /// <param name="now">The time.</param>
    /// <returns>True when it was confirmed.</returns>
    public bool Reconcile(LedgerEntry entry, int count, long gil, DateTimeOffset now)
    {
        if (entry.State != PurchaseState.Uncertain || Evidence(entry, count, gil) != PurchaseEvidence.Bought || Math.Abs(entry.GilBefore - gil - entry.Price) > Slack(entry))
        {
            return false;
        }

        Settle(entry, PurchaseState.Confirmed, count - entry.CountBefore, entry.Price, null, now);
        return true;
    }

    /// <summary>The player's answer on an uncertain purchase.</summary>
    /// <param name="entry">The purchase.</param>
    /// <param name="bought">Whether it went through.</param>
    /// <param name="now">The time.</param>
    public void Resolve(LedgerEntry entry, bool bought, DateTimeOffset now)
    {
        if (entry.State != PurchaseState.Uncertain)
        {
            return;
        }

        if (bought)
        {
            Settle(entry, PurchaseState.Confirmed, entry.Quantity, entry.Price, "confirmed by you", now);
        }
        else
        {
            Settle(entry, PurchaseState.Failed, 0, 0, "you said it didn't go through", now);
            TeleportFees += entry.CountedAsFee;
        }
    }

    /// <summary>Gets how many pieces of an item are still to buy: wanted, less confirmed, less possibly bought.</summary>
    /// <param name="itemId">The item.</param>
    /// <param name="wanted">How many the run set out to buy.</param>
    /// <returns>The pieces outstanding, never below 0.</returns>
    public int Outstanding(uint itemId, int wanted) =>
        Math.Max(0, wanted - Entries.Where(e => e.ItemId == itemId).Sum(e => e.State switch
        {
            PurchaseState.Confirmed => e.Got,
            PurchaseState.Sent or PurchaseState.Uncertain => e.Quantity,
            _ => 0,
        }));

    // The game rounds the market tax per listing; a gil or so either way is still the same purchase.
    private static long Slack(LedgerEntry entry) => Math.Max(1, entry.Price / 100);

    private static void Settle(LedgerEntry entry, PurchaseState state, int got, long paid, string? reason, DateTimeOffset now)
    {
        entry.State = state;
        entry.Got = Math.Max(0, got);
        entry.Paid = Math.Max(0, paid);
        entry.Reason = reason;
        entry.At = now;
    }
}
