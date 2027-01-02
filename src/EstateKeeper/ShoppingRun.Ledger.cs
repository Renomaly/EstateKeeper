using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;
using FFXIVClientStructs.FFXIV.Client.Game;
using EstateKeeper.Shopping;

namespace EstateKeeper;

/// <summary>
/// The run's purchase ledger and recovery (plan Phase 5, part 1; Renomaly said "start on phase 5", 2026-12-14):
/// every purchase is written down and saved before it's sent, only a planned one can be sent, a purchase counts as
/// bought only when the pieces arrived and the gil left, and the run spends nothing while one is uncertain.
/// </summary>
internal sealed partial class ShoppingRun
{
    /// <summary>What the planner knows about a run when it starts, for the saved record (plan Phase 6).</summary>
    /// <param name="ProjectId">The project; null for the unsorted wishlist.</param>
    /// <param name="Strategy">The strategy's name.</param>
    /// <param name="Scope">Where the run may shop, in words.</param>
    /// <param name="Savings">The saving the plan expects against the home world, or null when that isn't reliable.</param>
    /// <param name="SavingsItems">How many items the saving covers.</param>
    /// <param name="Completion">Reads the list's pieces owned and needed, now.</param>
    internal sealed record RunContext(Guid? ProjectId, string Strategy, string Scope, long? Savings, int SavingsItems, Func<(int Have, int Needed)>? Completion)
    {
        /// <summary>Gets the lists a run of several shops for, in picked order (plan Phase 7); empty for one list.</summary>
        public IReadOnlyList<RunList> Lists { get; init; } = [];

        /// <summary>Gets what each of those lists wants of each item.</summary>
        public IReadOnlyList<RunShare> Shares { get; init; } = [];

        /// <summary>Gets the most the run may spend as the review showed it, or null for the estimate and the tolerance.</summary>
        public long? Limit { get; init; }

        /// <summary>Gets the lists with a spending limit of their own.</summary>
        public IReadOnlyList<RunCap> Caps { get; init; } = [];

        /// <summary>Gets the most the run may pay in each currency, or null when only the balance limits it.</summary>
        public IReadOnlyDictionary<uint, long>? CurrencyLimits { get; init; }

        /// <summary>Gets a value indicating whether the run leaves the retainers alone, whatever the settings say.</summary>
        public bool NoRetainers { get; init; }

        /// <summary>Gets a value indicating whether the run is shown elsewhere: it opens no window and says nothing in the chat.</summary>
        public bool Quiet { get; init; }
    }

    /// <summary>One list of a run that shops for several.</summary>
    /// <param name="ProjectId">The list; null for the unsorted wishlist.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Completion">Reads its pieces owned and needed, now.</param>
    internal sealed record RunList(Guid? ProjectId, string Name, Func<(int Have, int Needed)> Completion);

    private readonly List<(int Have, int Needed)> listsBefore = [];

    private readonly List<string> seenWorlds = [];
    private readonly Dictionary<string, uint> itemIds = [];
    private readonly Dictionary<string, int> plannedPieces = [];
    private RunContext? context;
    private string? stopReason;
    private (int Have, int Needed)? haveBefore;

    /// <summary>Gets the saved record of the run whose report is on show, or null.</summary>
    public ShoppingRunRecord? LastRecord { get; private set; }

    /// <summary>Gets the record key of a report line, by its name: an item's split HQ need is kept apart from its NQ need.</summary>
    private string KeyOfName(string name)
    {
        var key = itemIds.GetValueOrDefault(name);
        return ShoppingRunRecord.KeyOf(MixedQuality.ItemOf(key), name, MixedQuality.IsHq(key));
    }

    /// <summary>Writes the finished run into the history: lines from the report, gil from the ledger.</summary>
    private void SaveRecord()
    {
        if (ledger is null)
        {
            return;
        }

        CountFee();
        var now = DateTimeOffset.UtcNow;
        var bought = results.Sum(r => r.Bought);
        var after = context?.Completion?.Invoke();

        // A run of several lists: per item, the first list picked gets its pieces first.
        var parts = new List<RunRecordProject>();
        if (context is { Lists.Count: > 1 } several && listsBefore.Count == several.Lists.Count)
        {
            var boughtByItem = results.Where(r => r.Bought > 0 && itemIds.GetValueOrDefault(r.Name) != 0)
                .GroupBy(r => itemIds[r.Name])
                .ToDictionary(g => g.Key, g => g.Sum(r => r.Bought));
            var wanted = RunShares.Wanted(several.Shares);
            var given = RunShares.Allocate(several.Shares, boughtByItem);
            for (var i = 0; i < several.Lists.Count; i++)
            {
                var list = several.Lists[i];
                var was = listsBefore[i];
                var got = given.FirstOrDefault(g => g.ProjectId == list.ProjectId).Quantity;
                parts.Add(new RunRecordProject
                {
                    ProjectId = list.ProjectId,
                    Name = list.Name,
                    Wanted = wanted.FirstOrDefault(w => w.ProjectId == list.ProjectId).Quantity,
                    Bought = got,
                    Needed = was.Needed,
                    HaveBefore = was.Have,
                    HaveAfter = Math.Min(was.Needed, Math.Max(list.Completion().Have, was.Have + got)),
                });
            }
        }
        var record = new ShoppingRunRecord
        {
            Id = ledger.RunId,
            ProjectId = context?.ProjectId,
            ProjectName = ProjectName,
            ContentId = ledger.ContentId,
            Strategy = context?.Strategy ?? string.Empty,
            Scope = context?.Scope ?? string.Empty,
            Started = ledger.Started,
            Ended = now,
            Estimate = ledger.Estimate,
            Limit = ledger.Limit,
            OriginalLimit = ledger.OriginalLimit,
            SpentBefore = ledger.SpentBefore,
            LimitRaised = ledger.LimitRaised,
            Spent = ledger.Entries.Where(e => e.State == PurchaseState.Confirmed && e.Currency == 0).Sum(e => e.Paid),
            TeleportFees = ledger.TeleportFees,
            PlannedSavings = context?.Savings,
            SavingsItems = context?.SavingsItems ?? 0,
            StoppedBecause = stopReason,
            Worlds = [.. seenWorlds],
            ReturnedHome = wentHome && stopReason is null,
            HandedToRetainers = HandedToRetainers,
            Needed = haveBefore?.Needed ?? 0,
            HaveBefore = haveBefore?.Have ?? 0,

            // The bags are read every few seconds, so the count right at the end can lag by the last purchase.
            HaveAfter = haveBefore is { } before ? Math.Min(before.Needed, Math.Max(after?.Have ?? 0, before.Have + bought)) : 0,
            Projects = parts,
            Collected = [.. Collected.Select(c => new RunRecordLine { ItemId = c.ItemId, Name = c.Name, Wanted = c.Wanted, Bought = c.Got, Where = c.Retainer, Reason = c.Problem })],
            PlannedPieces = plannedPieces.ToDictionary(p => KeyOfName(p.Key), p => p.Value),
            Lines = [.. results.Select(r => new RunRecordLine
            {
                ItemId = MixedQuality.ItemOf(itemIds.GetValueOrDefault(r.Name)),
                Hq = MixedQuality.IsHq(itemIds.GetValueOrDefault(r.Name)),
                Name = r.Name,
                Wanted = r.Wanted,
                Bought = r.Bought,
                Spent = r.Spent,
                Where = r.Where,
                Reason = r.Problem,
                Currency = r.Currency,
            })],
        };
        ShoppingHistory.Add(host.Data.ShoppingHistory, record);
#if PARTNER_TRIPS
        ShoppingHistory.Prune(host.Data.ShoppingHistory, [.. host.Data.DecorProjects.Select(p => p.Id), Partners.PartnerTrips.ListId]);
#else
        ShoppingHistory.Prune(host.Data.ShoppingHistory, [.. host.Data.DecorProjects.Select(p => p.Id)]);
#endif
        LastRecord = record;
        Plugin.Log.Information($"{Tag} record: {record.Bought} of {record.Wanted} pieces, {record.Spent:N0} gil of {record.Limit:N0} allowed, {record.Worlds.Count} worlds, {record.Elapsed.TotalMinutes:N0} min; {host.Data.ShoppingHistory.Count} runs kept");
    }

    private RunLedger? ledger;

    /// <summary>
    /// Gets the gil this run has spent so far: every purchase the bags and purse confirmed, including those on the
    /// line still being bought. The finished lines alone lag behind until the line ends (live Dev run, 2026-12-18).
    /// </summary>
    public long SpentThisRun => ledger?.Confirmed ?? results.Where(r => r.Currency is null).Sum(r => r.Spent);

    /// <summary>Gets what this run has spent so far in each currency (Poetics, scrips), by short name.</summary>
    public IReadOnlyDictionary<string, long> CurrencySpentThisRun => ledger is not null
        ? ledger.Entries.Where(e => e.State == PurchaseState.Confirmed && e.Currency != 0 && e.CurrencyName is not null).GroupBy(e => e.CurrencyName!).ToDictionary(g => g.Key, g => g.Sum(e => e.Paid))
        : results.Where(r => r.Currency is not null).GroupBy(r => r.Currency!).ToDictionary(g => g.Key, g => g.Sum(r => r.Spent));
    private LedgerEntry? pending;

    /// <summary>How long after a run ends a purchase written off on a timeout is still watched for.</summary>
    private const long LateWatchFor = 60_000;

    /// <summary>The ledger of the run that just ended, watched for a late purchase until <see cref="lateWatchUntil"/>.</summary>
    private RunLedger? lateWatch;
    private long lateWatchUntil;

    // The character whose saved run was looked at, so it happens once per login.
    private ulong recovered;

    /// <summary>Gets the ledger of the run in progress, or of the last one while it still has open questions.</summary>
    public RunLedger? Ledger => ledger ?? host.Data.ActiveRun;

    /// <summary>Gets the purchases the player has to decide on before anything more is bought.</summary>
    public IReadOnlyList<LedgerEntry> Unresolved => Ledger?.Uncertain.ToList() ?? [];

    /// <summary>
    /// Gets the purchases in doubt of every character. The run's own window asks only about <see cref="Unresolved"/>;
    /// a list several characters shop for asks about all of them, so none is bought twice.
    /// </summary>
    public IReadOnlyList<LedgerEntry> AllUnresolved => [.. RunLedgers.All(host.Data).SelectMany(r => r.Uncertain)];

    /// <summary>Gets how many pieces of an item a run may have bought for a list, whichever character shopped.</summary>
    /// <param name="list">The list; null for the unsorted wishlist.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The pieces only the player can tell about.</returns>
    public int InDoubt(Guid? list, uint itemId) => RunLedgers.InDoubt(host.Data, list, itemId);

    private RunLedger? BookOf(LedgerEntry entry) => RunLedgers.All(host.Data).FirstOrDefault(r => r.Entries.Contains(entry));

    /// <summary>The player's answer on an uncertain purchase: it arrived, or it didn't.</summary>
    public void Resolve(LedgerEntry entry, bool bought)
    {
        // Answered already: the record has it, and must not count it again.
        if (entry.State != PurchaseState.Uncertain || BookOf(entry) is not { } book)
        {
            return;
        }

        book.Resolve(entry, bought, DateTimeOffset.UtcNow);
        Plugin.Log.Information($"{Tag} ledger: an uncertain purchase of item {entry.ItemId} was settled by the player as {(bought ? "bought" : "not bought")}");
        if (bought && Running && pending == entry)
        {
            CountOnLine(entry);
        }

        // The saved report of a run that is over catches up with the answer (follow-up review, 2026-12-15).
        if (book != ledger && UpdateRecord(book, entry))
        {
            Tell($"{entry.Name} counts as bought now ({entry.Got} for {entry.Paid:N0} {entry.CurrencyName ?? "gil"}). The run's report has it.", "EstateKeeper");
        }

        RunLedgers.DropSettled(host.Data);
        SaveLedger();
        host.InvalidatePlan();
        if (Running && book == ledger && !book.Blocked)
        {
            Note("Thanks. Press Resume to carry on.");
        }
    }

    /// <summary>Adds a purchase to the line being bought.</summary>
    private void CountOnLine(LedgerEntry entry)
    {
        NoteBought(entry.ItemId, entry.Got);
        boughtOfItem += entry.Got;
        if (entry.Market)
        {
            spentOfItem += entry.Paid;
        }
    }

    /// <summary>
    /// Before a run stops: a purchase that landed since the last look joins its line, so the report and the saved
    /// record have it. Anything still open is left to <see cref="CloseLedger"/>.
    /// </summary>
    private void CountLanded()
    {
        if (pending is { State: PurchaseState.Sent } sent && Observe(timedOut: false) == PurchaseState.Confirmed)
        {
            CountOnLine(sent);
        }
    }

    /// <summary>Brings the saved record and the report on show up to date with a purchase that was settled after its run ended.</summary>
    private bool UpdateRecord(RunLedger book, LedgerEntry entry)
    {
        if (ShoppingHistory.Settle(host.Data.ShoppingHistory, book, entry) is not { } updated)
        {
            return false;
        }

        if (LastRecord?.Id == updated.Id)
        {
            LastRecord = updated;
            Report = LateReport(Report ?? [], entry);
        }

        Plugin.Log.Information($"{Tag} record: updated, {updated.Bought} pieces, {updated.Spent:N0} gil");
        return true;
    }

    /// <summary>
    /// After a run ends: a purchase written off on a timeout that lands now is counted in the report and the saved
    /// record, or becomes a question for the player when the bags and gil disagree. Nothing is sent to the game.
    /// Returns whether one landed.
    /// </summary>
    private bool WatchLateArrival()
    {
        if (Running || lateWatch is not { } book)
        {
            return false;
        }

        if (game.Now > lateWatchUntil || book.ContentId != game.ContentId)
        {
            lateWatch = null;
            return false;
        }

        if (Late(book) is not { } late)
        {
            return false;
        }

        Plugin.Log.Information($"{Tag} ledger: item {late.ItemId} x{late.Quantity} looked failed after the wait, now {late.State} (after the run ended)");
        if (late.State == PurchaseState.Confirmed)
        {
            UpdateRecord(book, late);
            Tell($"{late.Name} arrived after the run had finished, so it was bought after all ({late.Got} for {late.Paid:N0} gil). The report now counts it.", "EstateKeeper");
        }
        else
        {
            UpdateRecord(book, late);
            TellError($"EstateKeeper can't tell whether {late.Name} was bought: your bags or gil changed after the run finished. Check your bags, then answer in the shopping run window.", "EstateKeeper");
        }

        SaveLedger();
        host.InvalidatePlan();
        return true;
    }

    // A purchase written off on a timeout that the bags now show, bought or in doubt.
    private LedgerEntry? Late(RunLedger book)
    {
        var now = DateTimeOffset.UtcNow;
        return book.LateArrival(id => game.ItemCount(id), Purse(book.Entries.LastOrDefault()?.Currency ?? 0), now) ?? book.LateDoubt(id => game.ItemCount(id), now);
    }

    /// <summary>The report with a late purchase counted on its item's first short line (or added when there is none).</summary>
    internal static List<ShoppingResult> LateReport(IReadOnlyList<ShoppingResult> report, LedgerEntry late)
    {
        var lines = report.ToList();
        var at = lines.FindIndex(r => r.Name == late.Name && r.Bought < r.Wanted);
        if (at < 0)
        {
            lines.Add(new ShoppingResult(late.Name, late.Got, late.Got, late.Paid, late.Where, null) { Currency = late.CurrencyName });
            return lines;
        }

        var line = lines[at];
        var bought = line.Bought + late.Got;
        lines[at] = line with { Bought = bought, Spent = line.Spent + late.Paid, Problem = bought >= line.Wanted ? null : line.Problem };
        return lines;
    }

    /// <summary>
    /// After a reload or crash: purchases that were in flight become uncertain, and those the bags and purse clearly
    /// show as bought are confirmed. Called once the character is loaded.
    /// </summary>
    private void RecoverLedger()
    {
        if (recovered == game.ContentId || Running || !game.PlayerLoaded)
        {
            return;
        }

        recovered = game.ContentId;
        if (RunLedgers.SwitchTo(host.Data, game.ContentId))
        {
            SaveLedger();
            host.InvalidatePlan();
        }

        if (host.Data.ActiveRun is not { } book || book.ContentId != game.ContentId)
        {
            return;
        }

        // Another plugin's list isn't here to continue, and its trip is that plugin's to report.
        string? again = null;
#if PARTNER_TRIPS
        again = book.ProjectId == Partners.PartnerTrips.ListId ? book.ProjectName : null;
#endif
        Quiet = again is not null;
        var now = DateTimeOffset.UtcNow;
        var cutOff = !book.Closed;
        var changed = book.Recover(now);
        var settled = 0;
        foreach (var entry in book.Uncertain.ToList())
        {
            if (book.Reconcile(entry, game.ItemCount(entry.ItemId), Purse(entry.Currency), now))
            {
                settled++;

                // A run that had ended is saved already. One that was cut off is saved below, from the ledger.
                if (!cutOff && UpdateRecord(book, entry))
                {
                    Tell($"{entry.Name} was bought after all ({entry.Got} for {entry.Paid:N0} {entry.CurrencyName ?? "gil"}). The run's report now counts it.", "EstateKeeper");
                }
            }
        }

        if (!cutOff && changed == 0 && settled == 0)
        {
            return;
        }

        book.Closed = true;
        SaveLedger();
        var open = book.Uncertain.Count();

        // The report of a cut-off run comes from the ledger: what it's known to have bought (Renomaly, 2026-12-14).
        var boughtLines = book.Entries.Where(e => e.State == PurchaseState.Confirmed).ToList();
        var pieces = boughtLines.Sum(e => e.Got);
        var paid = boughtLines.Where(e => e.Currency == 0).Sum(e => e.Paid);

        if (cutOff)
        {
            ReportAt = now;
            ProjectName = book.ProjectName;
            Planned = (pieces, paid);
            CutOff = true;
            LastRecord = ShoppingHistory.CutOff(book);
            Report = [.. LastRecord.Lines.Where(l => l.Bought > 0).Select(l => new ShoppingResult(l.Name, l.Wanted, l.Bought, l.Spent, l.Where, null) { Currency = l.Currency })];
            ShoppingHistory.Add(host.Data.ShoppingHistory, LastRecord);
            SaveLedger();
            Status = $"The run was interrupted. This is what it had bought. {(again is null ? "Continue run buys the rest." : $"Start it again in {again}.")}";
        }

        Plugin.Log.Information($"{Tag} ledger: recovered a run that was interrupted; {changed} in flight, {settled} confirmed from the bags, {open} uncertain");
        if (open > 0)
        {
            TellError(
                $"Your shopping run was interrupted while {open} purchase{(open == 1 ? " was" : "s were")} being made. Open the shopping run window (/estate shop) and answer whether {(open == 1 ? "it was" : "they were")} bought. Nothing more is bought until then.",
                "EstateKeeper");
        }
        else if (cutOff)
        {
            Tell($"Your last shopping run was interrupted after buying {pieces} piece{(pieces == 1 ? string.Empty : "s")} for {paid:N0} gil. Nothing was left in doubt. The report is in the shopping run window (/estate shop); Continue run there buys what is still missing.", "EstateKeeper");
        }

        if ((open > 0 || cutOff) && !Quiet)
        {
            // The report (or the question about a purchase in doubt) opens by itself, so Continue run is one click
            // away after a reload (Renomaly, 2026-12-15).
            host.ShowShoppingWindow();
        }
    }

    /// <summary>
    /// The plugin is unloading or the character is logging out mid-run (Renomaly's reload test, 2026-12-14): stop
    /// moving, keep the ledger open so the next login treats the run as cut off, and don't report it as finished.
    /// </summary>
    /// <param name="why">What interrupted the run, in words for its report.</param>
    public void Unload(string why)
    {
        recovered = 0;
        if (!Running)
        {
            return;
        }

        if (ledger is { Interruption: null })
        {
            ledger.Interruption = why;
        }

        CountFee();
        StopWalking();
        if (game.TravelBusy)
        {
            game.AbortTravel();
        }

        Plugin.Log.Information($"{Tag} interrupted ({why}); the ledger stays open");
        if (ledger is not null && pending is { State: PurchaseState.Planned } planned)
        {
            ledger.Drop(planned);
        }

        SaveLedger();
        ledger = null;
        pending = null;
        Paused = false;
        PausePending = false;
        step = Step.Idle;
        route = null;
        market = [];
        Status = null;
#if DEV_BUILD
        TestLimit?.End();
#endif
        Finished?.Invoke();
    }

    /// <summary>Gets a value indicating whether the report on show is of a run that was cut off.</summary>
    public bool CutOff { get; private set; }

    private void BeginLedger(long estimate)
    {
        CutOff = false;
        fees.Stop();
        ledger = new RunLedger
        {
            TeleportFees = 0,
            ProjectName = ProjectName,
            ContentId = game.ContentId,
            ProjectId = context?.ProjectId,
            Started = DateTimeOffset.UtcNow,
            Estimate = estimate,
            Limit = spendLimit,
            OriginalLimit = originalLimit,
            SpentBefore = spentBefore,
            LimitRaised = limitRaised,
            Caps = context is { Caps.Count: > 0 } capped ? [.. capped.Caps] : null,
            CurrencyLimits = context?.CurrencyLimits is { } most ? new(most) : null,
            KeepGil = keepGil,
            TolerancePercent = capPercent,
            Needed = haveBefore?.Needed ?? 0,
            HaveBefore = haveBefore?.Have ?? 0,

            // The plan as it stood at the start, so an interrupted run knows what is still to buy.
            PlannedLines =
            [
                .. (route?.Stops ?? []).SelectMany(st => st.Items.Select(i => new LedgerPlanLine { ItemId = i.ItemId, Name = i.Name, Quantity = i.Quantity, Where = st.Vendor.Vendor.Name, Price = st.Vendor.Exchange ? 0 : i.UnitPrice })),
                .. market.SelectMany(m => m.Items.Select(i => new LedgerPlanLine { ItemId = i.ItemId, Hq = i.SplitHq, Name = i.Name, Quantity = i.Quantity, Where = m.World, Price = i.FirstPlanned })),
                .. leftOut.Select(p => new LedgerPlanLine { ItemId = MixedQuality.ItemOf(p.ItemId), Hq = MixedQuality.IsHq(p.ItemId), Name = p.Name, Quantity = p.Quantity, Where = p.Where, Price = p.First, LeftOut = p.Reason }),
            ],
        };
        if (context is { Lists.Count: > 1 } several && listsBefore.Count == several.Lists.Count)
        {
            // Kept with the ledger so a cut-off run can still say what each list got.
            var wanted = RunShares.Wanted(several.Shares);
            ledger.Shares = [.. several.Shares];
            ledger.Lists = [.. several.Lists.Select((list, i) => new RunRecordProject
            {
                ProjectId = list.ProjectId,
                Name = list.Name,
                Wanted = wanted.FirstOrDefault(w => w.ProjectId == list.ProjectId).Quantity,
                Needed = listsBefore[i].Needed,
                HaveBefore = listsBefore[i].Have,
            })];
        }

        // What the last run gave up on a moment ago can still land. From here on it's this run's to watch for.
        if (lateWatch is { } earlier)
        {
            ledger.WatchFor(earlier, id => game.ItemCount(id), Purse);
            lateWatch = null;
        }

        pending = null;
        host.Data.ActiveRun = ledger;
        SaveLedger();
    }

    private void CloseLedger()
    {
        if (ledger is null)
        {
            return;
        }

        // The last purchase may have been written off on a timeout and still land (DalamudQA Phase 3c finding):
        // keep watching the bags for a minute so the report catches up instead of saying it didn't go through.
        lateWatch = ledger;
        lateWatchUntil = game.Now + LateWatchFor;

        if (pending is { State: PurchaseState.Planned } planned)
        {
            ledger.Drop(planned);
        }

        // A purchase still in flight when the run stops (on a prompt it didn't know, say) is looked at once more:
        // with nothing arrived and nothing paid it's written off, and the late watch above still counts it if it lands.
        // Left in flight, the next load asked "Was this item bought?" about a run that had ended cleanly (DalamudQA
        // live check of PR 25, 2026-12-18).
        if (pending is { State: PurchaseState.Sent })
        {
            Observe(timedOut: true);
        }

        ledger.Closed = true;
        SaveLedger();
        pending = null;
        ledger = null;
    }

    private bool SaveLedger()
    {
        try
        {
            return host.Save();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error($"{Tag} ledger: saving failed ({ex.GetType().Name})");
            return false;
        }
    }

    // Why a purchase would take a list over its own limit.
    private static string OverCap(RunCap cap, long price) => $"{price:N0} gil is more than the {cap.Left:N0} left for {cap.Name}";

    /// <summary>
    /// Writes a purchase into the ledger and saves it. Returns null when it may be sent to the game, otherwise the
    /// reason it must not be. The caller sends only on null.
    /// </summary>
    private string? Authorise(uint itemId, string name, string where, bool marketBoard, int quantity, long price, uint currency = 0, string? currencyName = null, bool hq = false)
    {
        // The last check before a purchase is sent: a build without automatic shopping never buys.
        if (gate.Refuse(AutomatedAction.Purchase) is { } testingOnly)
        {
            return testingOnly;
        }

        if (ledger is null)
        {
            return "the run has no ledger";
        }
        var now = DateTimeOffset.UtcNow;

        // A purchase written off on a timeout may have arrived since (follow-up review, 2026-12-15). Nothing else was
        // sent since the last one, so the bags and purse still tell; for the ones before it only the bags do. The run
        // stops either way: its counts are behind, and a fresh plan reads the bags.
        if (Late(ledger) is { } late)
        {
            Plugin.Log.Information($"{Tag} ledger: item {late.ItemId} x{late.Quantity} looked failed after the wait, now {late.State}");
            SaveLedger();
            if (late.State == PurchaseState.Confirmed)
            {
                results.Add(new ShoppingResult(late.Name, late.Got, late.Got, late.Paid, late.Where, null) { Currency = late.CurrencyName });
                NoteBought(late.ItemId, late.Got);
                return $"an earlier purchase of {late.Name} arrived late, after EstateKeeper had counted it as failed. Start the run again and it will plan only what is still missing";
            }

            return $"an earlier purchase of {late.Name} may have arrived late. Check your bags and {(Quiet ? "say whether it arrived" : "answer in the shopping run window")}, then start the run again";
        }

        if (ledger.Blocked)
        {
            return "an earlier purchase is still in doubt";
        }

        if (ledger.OverCurrencyLimit(currency, price))
        {
            return $"it would take the run over its limit of {ledger.CurrencyLimits!.GetValueOrDefault(currency):N0} {currencyName}";
        }

        var entry = ledger.Plan(itemId, name, where, marketBoard, quantity, price, now, currency, currencyName, hq);
        if (entry is null)
        {
            return currency == 0 && ledger.OverCap(itemId, hq, quantity, price) is { } cap ? OverCap(cap, price) : $"it would take the run over its limit of {ledger.Limit:N0} gil";
        }

#if DEV_BUILD
        // Last, so only a purchase that is really sent counts against a test run's limit.
        if (TestLimit?.Buy(price, currency, game.Gil) is { } overLimit)
        {
            ledger.Drop(entry);
            return overLimit;
        }

#endif
        if (!ledger.Send(entry, game.ItemCount(itemId), Purse(currency), now))
        {
            ledger.Drop(entry);
            return currency == 0 ? $"it would leave you under the {ledger.KeepGil:N0} gil you keep" : $"you don't have {price:N0} {currencyName}";
        }

        if (!SaveLedger())
        {
            // Not sent yet, so it's safe to take back. Without a saved record the run must not spend.
            entry.State = PurchaseState.Planned;
            ledger.Drop(entry);
            return "EstateKeeper couldn't save its progress, so it won't spend more";
        }

        fees.Stop();
        pending = entry;
        return null;
    }

    /// <summary>Gets what's on hand to pay with: gil, or the currency an exchange takes (Poetics, scrips).</summary>
    private long Purse(uint currency) => currency == 0 ? game.Gil : game.CurrencyCount(currency);

    /// <summary>Looks at the bags and purse for the purchase in flight, and saves when its state changes.</summary>
    private PurchaseState Observe(bool timedOut)
    {
        if (ledger is null || pending is null)
        {
            return PurchaseState.Failed;
        }
        var before = pending.State;
        var state = ledger.Observe(pending, game.ItemCount(pending.ItemId), Purse(pending.Currency), timedOut, DateTimeOffset.UtcNow);
        if (state != before)
        {
            Plugin.Log.Information($"{Tag} ledger: item {pending.ItemId} x{pending.Quantity} for up to {pending.Price:N0} is {state}{(pending.Reason is { } why ? $" ({why})" : string.Empty)}; run total {ledger.Committed:N0} of {ledger.Limit:N0}");
            SaveLedger();
        }

        return state;
    }

    /// <summary>Gets a value indicating whether the run, or the last one, is shown by the plugin that asked for it and not here.</summary>
    public bool Quiet { get; private set; }

    /// <summary>Gets what the run last had to say while it was quiet, or null.</summary>
    public string? Unsaid { get; private set; }

    /// <summary>Gets what a quiet run waits for the player to do by hand, such as walking to a merchant, or null.</summary>
    public string? Asks { get; private set; }

    /// <summary>Has a quiet run talk to the player after all, when nobody else does any more.</summary>
    public void SpeakUp() => Quiet = false;

    private void Tell(string words, string from)
    {
        Unsaid = words;
        if (!Quiet)
        {
            game.Print(words, from);
        }
    }

    private void TellError(string words, string from)
    {
        Unsaid = words;
        if (!Quiet)
        {
            game.PrintError(words, from);
        }
    }

    // Something only the player can do. The run goes on by itself once it's done.
    private void AskFor(string words)
    {
        Asks = words;
        Tell(words, "EstateKeeper");
    }

    private string DoubtWords(string name) =>
        $"EstateKeeper can't tell whether {name} was bought. Check your bags, then {(Quiet ? "say whether it arrived" : "answer in the shopping run window")}.";

    /// <summary>Holds the run with an explanation the player sees, until they press Resume.</summary>
    private void Hold(string why)
    {
        if (Paused)
        {
            return;
        }

        Paused = true;
        PausePending = false;
        StopWalking();
        Status = $"Paused · {Status}";
        Note(why, sticky: true);
        Plugin.Log.Information($"{Tag} paused: {why}");
        TellError($"Shopping run paused: {why}", "EstateKeeper");
    }

    /// <summary>Pauses for combat or a duty; never in the middle of a purchase.</summary>
    private bool HeldForDanger()
    {
        if (step is Step.Purchase or Step.Confirm)
        {
            return false;
        }

        var combat = game.InCombat;
        var duty = game.InDuty;
        if (!combat && !duty)
        {
            return false;
        }

        if (game.TravelBusy)
        {
            game.AbortTravel();
        }

        Hold(combat ? "you are in combat. Press Resume when it's over." : "you are in a duty. Press Resume when you are out.");
        return true;
    }

    /// <summary>Checks the plugins a trip needs right before it starts, and holds the run with the reason if one is missing.</summary>
    private bool TravelReady(bool needsWorldChange)
    {
        if (needsWorldChange && !game.CanChangeWorld)
        {
            Hold("Lifestream isn't loaded, and the next stop is on another world. Turn it on, then press Resume.");
            return false;
        }

        return true;
    }
}
