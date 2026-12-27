using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Decorating;

/// <summary>One line of a finished run: an item at one stop.</summary>
public sealed class RunRecordLine
{
    /// <summary>Gets or sets the item; 0 in records made before ids were kept.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets the item's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets how many the run wanted at this stop.</summary>
    public int Wanted { get; set; }

    /// <summary>Gets or sets how many it bought there.</summary>
    public int Bought { get; set; }

    /// <summary>Gets or sets the gil spent there.</summary>
    public long Spent { get; set; }

    /// <summary>Gets or sets the world or merchant.</summary>
    public string Where { get; set; } = string.Empty;

    /// <summary>Gets or sets why it wasn't fully bought; null when it was.</summary>
    public string? Reason { get; set; }

    /// <summary>Gets or sets the price for one the piece was first authorised at, on a line an interrupted run left to buy; else 0.</summary>
    public long Planned { get; set; }

    /// <summary>Gets or sets the currency an exchange line was paid in ("Poetics"), or null for gil; Spent is then in that currency.</summary>
    public string? Currency { get; set; }

    /// <summary>
    /// Gets or sets whether this is the HQ need of an item a run bought in both qualities (restructure phase 3), kept
    /// apart from the NQ need of the same item. False in older saves and for every other line, and then not saved, so
    /// saves look as they did before.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hq { get; set; }
}

/// <summary>One list's part of a run that shopped for several (plan Phase 7).</summary>
public sealed class RunRecordProject
{
    /// <summary>Gets or sets the list; null for the unsorted wishlist.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Gets or sets the list's name when the run started.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the pieces the run set out to buy for it.</summary>
    public int Wanted { get; set; }

    /// <summary>Gets or sets the pieces it got.</summary>
    public int Bought { get; set; }

    /// <summary>Gets or sets the pieces the list needs in all.</summary>
    public int Needed { get; set; }

    /// <summary>Gets or sets the pieces owned before the run.</summary>
    public int HaveBefore { get; set; }

    /// <summary>Gets or sets the pieces owned after it.</summary>
    public int HaveAfter { get; set; }
}

/// <summary>
/// What one shopping run did (plan Phase 6; Renomaly chose "Start Phase 6", 2026-12-14): kept after the run so the
/// report can be read again, a later run can retry what was missed, and a project shows its last runs.
/// </summary>
public sealed class ShoppingRunRecord
{
    /// <summary>Gets or sets the run's id (the ledger's).</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the project; null for the unsorted wishlist.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Gets or sets the project's name when the run started.</summary>
    public string ProjectName { get; set; } = string.Empty;

    /// <summary>Gets or sets the character that ran it.</summary>
    public ulong ContentId { get; set; }

    /// <summary>Gets or sets the strategy's name.</summary>
    public string Strategy { get; set; } = string.Empty;

    /// <summary>Gets or sets where the run was allowed to shop.</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>Gets or sets when it started.</summary>
    public DateTimeOffset Started { get; set; }

    /// <summary>Gets or sets when it ended.</summary>
    public DateTimeOffset Ended { get; set; }

    /// <summary>Gets or sets the estimate the player saw before starting.</summary>
    public long Estimate { get; set; }

    /// <summary>Gets or sets the most the run was allowed to spend.</summary>
    public long Limit { get; set; }

    /// <summary>Gets or sets the gil that reliably left, from the ledger.</summary>
    public long Spent { get; set; }

    /// <summary>Gets or sets what the run's teleports cost, which isn't in what it spent; null when it wasn't counted, as in older saves.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? TeleportFees { get; set; }

    /// <summary>
    /// Gets or sets the saving the plan expected against buying on the home world; null when the home world's data
    /// wasn't reliable enough to say.
    /// </summary>
    public long? PlannedSavings { get; set; }

    /// <summary>Gets or sets how many items that saving covers.</summary>
    public int SavingsItems { get; set; }

    /// <summary>Gets or sets a value indicating whether the run was interrupted by a reload, crash or logout.</summary>
    public bool CutOff { get; set; }

    /// <summary>
    /// Gets or sets when "Continue run" started a run for what this one left (Renomaly approved
    /// estatekeeper/continue-run-concept.png, 2026-12-15); null when it wasn't continued. The unspent part of the
    /// limit is handed on once only.
    /// </summary>
    public DateTimeOffset? ContinuedAt { get; set; }

    /// <summary>Gets or sets the limit first agreed to, when the run continued another; 0 when it didn't. Kept when a later limit was raised.</summary>
    public long OriginalLimit { get; set; }

    /// <summary>Gets or sets what the runs this one continued had spent.</summary>
    public long SpentBefore { get; set; }

    /// <summary>Gets or sets a value indicating whether the player raised this continued run's limit in its review.</summary>
    public bool LimitRaised { get; set; }

    /// <summary>Gets the gil spent by this run and the runs it continued.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long SpentInAll => SpentBefore + Spent;

    /// <summary>Gets the limit the player first agreed to, through any number of continued runs.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long FirstLimit => OriginalLimit > 0 ? OriginalLimit : Limit;

    /// <summary>Gets what was left of the run's limit when it ended: what a continued run may still spend.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long LimitLeft => Limit is > 0 and < long.MaxValue ? Math.Max(0, Limit - Spent) : 0;

    /// <summary>Gets or sets why the run stopped early; null when it ran to the end.</summary>
    public string? StoppedBecause { get; set; }

    /// <summary>Gets or sets the worlds the run bought or tried to buy on, in order.</summary>
    public List<string> Worlds { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the run ended with the trip home.</summary>
    public bool ReturnedHome { get; set; }

    /// <summary>Gets or sets the pieces handed to retainers.</summary>
    public int HandedToRetainers { get; set; }

    /// <summary>Gets or sets the pieces the project needed in all.</summary>
    public int Needed { get; set; }

    /// <summary>Gets or sets the pieces owned before the run.</summary>
    public int HaveBefore { get; set; }

    /// <summary>Gets or sets the pieces owned after it.</summary>
    public int HaveAfter { get; set; }

    /// <summary>
    /// Gets or sets the pieces the run set out to buy per item, keyed like <see cref="KeyOf"/>. The plan can split one
    /// item over several worlds, so the lines alone can't tell a planned split from a fallback world (Renomaly's
    /// report read "5 of 5" with a piece missed, 2026-12-15). Empty in records made before it was kept.
    /// </summary>
    public Dictionary<string, int> PlannedPieces { get; set; } = [];

    /// <summary>The key an item has in <see cref="PlannedPieces"/>: its id, or its name when the id isn't known.</summary>
    /// <param name="itemId">The item, or 0.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(uint itemId, string name) => KeyOf(itemId, name, false);

    /// <summary>Gets the key an item's lines are grouped under; an item's split HQ need is grouped apart from its NQ need.</summary>
    /// <param name="itemId">The item; 0 in older records.</param>
    /// <param name="name">Its name.</param>
    /// <param name="hq">Whether the line is the item's split HQ need.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(uint itemId, string name, bool hq) => itemId != 0 ? (hq ? $"#{itemId}:hq" : $"#{itemId}") : name;

    /// <summary>
    /// Gets or sets the lists a run shopped for when there was more than one (plan Phase 7; Renomaly approved
    /// estatekeeper/multi-project-concept.png, 2026-12-15), in the order they were picked. Empty for a run of one list.
    /// </summary>
    public List<RunRecordProject> Projects { get; set; } = [];

    /// <summary>
    /// Gets or sets what the run collected from retainers before buying (plan Phase 7): Bought is the pieces taken,
    /// Where the retainer's name. Not part of the pieces bought or the gil spent.
    /// </summary>
    public List<RunRecordLine> Collected { get; set; } = [];

    /// <summary>Gets or sets the lines, in the order the run worked through them.</summary>
    public List<RunRecordLine> Lines { get; set; } = [];

    /// <summary>Gets how many pieces the run bought.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Bought => Lines.Sum(l => l.Bought);

    /// <summary>Gets how many pieces the run set out to buy: each item's largest ask, since a fallback world repeats the item.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Wanted => Outstanding(includeBought: true).Sum(o => o.Quantity);

    /// <summary>Gets how long the run took.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TimeSpan Elapsed => Ended > Started ? Ended - Started : TimeSpan.Zero;

    /// <summary>
    /// Gets the saving to show: the planned one, and only when the home data was reliable and the run bought
    /// everything it set out to, because a partial run isn't comparable with the plan.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long? Savings => PlannedSavings is { } saving && SavingsItems > 0 && !CutOff && Unresolved().Count == 0 ? saving : null;

    /// <summary>Gets what's still to buy, per item: what Retry remaining plans.</summary>
    /// <returns>Items with the pieces outstanding, in the run's order.</returns>
    public IReadOnlyList<(uint ItemId, string Name, int Quantity)> Unresolved() => Outstanding(includeBought: false);

    private List<(uint ItemId, string Name, int Quantity)> Outstanding(bool includeBought)
    {
        // The same item can appear at several stops when a fallback world was tried: what it wanted is the largest
        // ask, what it got is the sum.
        var list = new List<(uint, string, int)>();
        foreach (var group in Lines.GroupBy(l => KeyOf(l.ItemId, l.Name, l.Hq)))
        {
            var first = group.First();
            var wanted = PlannedPieces.TryGetValue(group.Key, out var planned) ? Math.Max(planned, group.Sum(l => l.Bought)) : group.Max(l => l.Wanted);
            var quantity = includeBought ? wanted : wanted - group.Sum(l => l.Bought);
            if (quantity > 0)
            {
                list.Add((first.ItemId, first.Name, quantity));
            }
        }

        return list;
    }
}

/// <summary>The saved runs (plan Phase 6): the last 20 per project, newest first.</summary>
public static class ShoppingHistory
{
    /// <summary>Says how long a run took: "10 seconds" under a minute, else whole minutes.</summary>
    /// <param name="elapsed">The time from start to end.</param>
    /// <returns>The words.</returns>
    public static string Took(TimeSpan elapsed)
    {
        var minutes = (int)Math.Round(elapsed.TotalMinutes);
        var seconds = Math.Max(1, (int)elapsed.TotalSeconds);
        return elapsed.TotalSeconds < 60 ? $"{seconds} second{(seconds == 1 ? string.Empty : "s")}" : $"{minutes} minute{(minutes == 1 ? string.Empty : "s")}";
    }

    /// <summary>
    /// Says how a run ended, in a few words that can follow a comma: "finished in 24 minutes", "interrupted: the
    /// connection dropped", "2 pieces missed: over your price limit".
    /// </summary>
    /// <param name="record">The run.</param>
    /// <returns>The words, without a full stop.</returns>
    public static string Ending(ShoppingRunRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var why = WhyItEnded(record);
        if (record.CutOff)
        {
            return why is null ? "interrupted, for a reason that wasn't recorded" : $"interrupted: {why}";
        }

        if (record.StoppedBecause is { Length: > 0 })
        {
            return why ?? "stopped early";
        }

        // What it missed, and why. A run that only went to the retainers missed what they no longer had.
        var collected = record.Lines.Count == 0;
        List<(int Quantity, string Reason)> missing = collected
            ? [.. record.Collected.Where(c => c.Bought < c.Wanted).Select(c => (c.Wanted - c.Bought, c.Reason ?? string.Empty))]
            : [.. record.Unresolved().Select(m => (m.Quantity, record.Lines.LastOrDefault(l => l.Bought < l.Wanted && l.ItemId == m.ItemId && l.Name == m.Name)?.Reason ?? string.Empty))];
        if (missing.Count == 0)
        {
            return $"finished in {Took(record.Elapsed)}";
        }

        // The reason that most of the missing pieces share.
        var reason = missing.GroupBy(m => m.Reason)
            .OrderByDescending(g => g.Key.Length > 0)
            .ThenByDescending(g => g.Sum(m => m.Quantity))
            .First().Key;
        var missed = missing.Sum(m => m.Quantity);
        var pieces = $"{missed} piece{(missed == 1 ? string.Empty : "s")} {(collected ? "not collected" : "missed")}";
        return reason.Length > 0 ? $"{pieces}: {FirstSentence(reason)}" : pieces;
    }

    /// <summary>
    /// Gets what a run's end means for the player: green when it bought everything, and orange when something cut it off, since
    /// it can be continued. One the player stopped, or that found too little, is as they wanted it.
    /// </summary>
    /// <param name="record">The run.</param>
    /// <param name="whole">Whether it got everything it was meant to.</param>
    public static Tone ToneOf(ShoppingRunRecord record, bool whole)
    {
        ArgumentNullException.ThrowIfNull(record);
        return whole ? Tone.Good : record.CutOff ? Tone.Attention : Tone.Plain;
    }

    // Why a run stopped or was interrupted, without what to do about it, or null when nobody knows.
    private static string? WhyItEnded(ShoppingRunRecord record) =>
        record.StoppedBecause is { Length: > 0 } reason && reason != UnknownInterruption && !reason.Contains("cut off", StringComparison.OrdinalIgnoreCase)
            ? FirstSentence(reason)
            : null;

    private static string FirstSentence(string text)
    {
        var end = text.IndexOf(". ", StringComparison.Ordinal);
        return (end > 0 ? text[..end] : text).TrimEnd('.');
    }

    /// <summary>How many runs are kept per project.</summary>
    public const int PerProject = 20;

    /// <summary>
    /// Adds a run and drops runs that are beyond <see cref="PerProject"/> for every list they served. A run already
    /// there is replaced. A run of several lists is one record: it counts once towards each list's limit and stays
    /// while it is among the newest for any of them (Decorate and Shopping restructure, Renomaly 2026-12-18).
    /// </summary>
    /// <param name="history">The saved runs, newest first.</param>
    /// <param name="record">The run.</param>
    public static void Add(List<ShoppingRunRecord> history, ShoppingRunRecord record)
    {
        history.RemoveAll(r => r.Id == record.Id);
        history.Insert(0, record);
        var counts = new Dictionary<Guid, int>();
        history.RemoveAll(r =>
        {
            var keep = false;
            foreach (var source in SourcesOf(r))
            {
                var key = source ?? Guid.Empty;
                var seen = counts.GetValueOrDefault(key);
                counts[key] = seen + 1;
                keep |= seen < PerProject;
            }

            return !keep;
        });
    }

    /// <summary>Gets every list a run served: its first list, and the others of a run of several lists. Null is the unsorted wishlist.</summary>
    /// <param name="record">The run.</param>
    /// <returns>The lists, each once.</returns>
    public static IReadOnlyList<Guid?> SourcesOf(ShoppingRunRecord record)
    {
        var sources = new List<Guid?> { record.ProjectId };
        foreach (var project in record.Projects)
        {
            if (!sources.Contains(project.ProjectId))
            {
                sources.Add(project.ProjectId);
            }
        }

        return sources;
    }

    /// <summary>
    /// Builds the record of a run that was cut off, from its ledger: only what it's known to have bought (moved out
    /// of the run for testing, follow-up review 2026-12-15).
    /// </summary>
    /// <param name="book">The run's ledger.</param>
    /// <returns>The record.</returns>
    public static ShoppingRunRecord CutOff(RunLedger book)
    {
        ArgumentNullException.ThrowIfNull(book);
        var bought = book.Entries.Where(e => e.State == PurchaseState.Confirmed).ToList();
        var pieces = bought.Sum(e => e.Got);

        // What the run was planned to buy and didn't: one line per item, so the report lists it under "Still to buy"
        // and Continue run can plan it.
        var planned = book.PlannedLines.Where(p => p.Quantity > 0 && p.LeftOut is null).GroupBy(p => ShoppingRunRecord.KeyOf(p.ItemId, p.Name, p.Hq)).ToList();
        var missing = new List<RunRecordLine>();
        foreach (var group in planned)
        {
            var first = group.First();
            var got = bought.Where(e => ShoppingRunRecord.KeyOf(e.ItemId, e.Name, e.Hq) == group.Key).Sum(e => e.Got);
            var left = group.Sum(p => p.Quantity) - got;
            if (left > 0)
            {
                missing.Add(new RunRecordLine
                {
                    ItemId = first.ItemId,
                    Name = first.Name,
                    Hq = first.Hq,
                    Wanted = left,
                    Where = string.Join(", ", group.Select(p => p.Where).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)),
                    Planned = group.Max(p => p.Price),
                });
            }
        }

        // Pieces the player declined in the review stay listed, with why, and keep their first price.
        missing.AddRange(book.PlannedLines.Where(p => p.Quantity > 0 && p.LeftOut is not null)
            .Select(p => new RunRecordLine { ItemId = p.ItemId, Name = p.Name, Hq = p.Hq, Wanted = p.Quantity, Where = p.Where, Planned = p.Price, Reason = p.LeftOut }));

        return new ShoppingRunRecord
        {
            Id = book.RunId,
            ProjectId = book.ProjectId,
            ProjectName = book.ProjectName,
            ContentId = book.ContentId,
            Started = book.Started,
            Ended = bought.Count > 0 ? bought.Max(e => e.At) : book.Started,
            Estimate = book.Estimate,
            Limit = book.Limit,
            OriginalLimit = book.OriginalLimit,
            SpentBefore = book.SpentBefore,
            LimitRaised = book.LimitRaised,
            Spent = bought.Where(e => e.Currency == 0).Sum(e => e.Paid),
            TeleportFees = book.TeleportFees,
            CutOff = true,
            StoppedBecause = book.Interruption is { Length: > 0 } why ? why : UnknownInterruption,
            PlannedPieces = planned.ToDictionary(g => g.Key, g => g.Sum(p => p.Quantity)),
            Worlds = [.. bought.Where(e => e.Market).Select(e => e.Where).Distinct()],
            Needed = book.Needed,
            HaveBefore = book.HaveBefore,
            HaveAfter = Math.Min(book.Needed, book.HaveBefore + pieces),
            Projects = book.ListsNow(),

            // One line per item and place, however many purchases it took, as a finished run's report has it.
            Lines = [.. bought.GroupBy(e => (e.ItemId, e.Name, e.Hq, e.Where, e.CurrencyName)).Select(g => new RunRecordLine { ItemId = g.Key.ItemId, Name = g.Key.Name, Hq = g.Key.Hq, Wanted = g.Sum(e => e.Got), Bought = g.Sum(e => e.Got), Spent = g.Sum(e => e.Paid), Where = g.Key.Where, Currency = g.Key.CurrencyName }), .. missing],
        };
    }

    /// <summary>What an interrupted run's record says when the plugin didn't see the interruption coming.</summary>
    public const string UnknownInterruption = "the reason wasn't recorded, which usually means a crash or a lost connection";

    /// <summary>
    /// Brings a saved run up to date after the player settled one of its purchases that was in doubt (follow-up
    /// review, 2026-12-15): a purchase that went through joins the run's lines, gil, progress and each list's share.
    /// A cut-off run's record is rebuilt from its ledger.
    /// </summary>
    /// <param name="history">The saved runs.</param>
    /// <param name="book">The run's ledger, with the purchase settled.</param>
    /// <param name="entry">The purchase.</param>
    /// <returns>The run's record as it now stands, or null when the run isn't saved or nothing changed.</returns>
    public static ShoppingRunRecord? Settle(List<ShoppingRunRecord> history, RunLedger book, LedgerEntry entry)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(book);
        ArgumentNullException.ThrowIfNull(entry);
        var at = history.FindIndex(r => r.Id == book.RunId);
        if (at < 0)
        {
            return null;
        }

        // Gil counted as a teleport fee can turn out to be this purchase's, also while it's still in doubt.
        var record = history[at];
        record.TeleportFees = book.TeleportFees ?? record.TeleportFees;
        if (entry.State != PurchaseState.Confirmed || entry.Got <= 0)
        {
            return null;
        }

        if (record.CutOff)
        {
            var continued = record.ContinuedAt;
            record = CutOff(book);
            record.ContinuedAt = continued;
            history[at] = record;
            return record;
        }

        record.Lines.Add(new RunRecordLine { ItemId = entry.ItemId, Name = entry.Name, Hq = entry.Hq, Wanted = entry.Got, Bought = entry.Got, Spent = entry.Paid, Where = entry.Where, Currency = entry.CurrencyName });
        if (entry.Currency == 0)
        {
            record.Spent += entry.Paid;
        }
        if (record.Needed > 0)
        {
            record.HaveAfter = Math.Min(record.Needed, record.HaveAfter + entry.Got);
        }

        if (book.Lists.Count > 1)
        {
            record.Projects = book.ListsNow();
        }

        return record;
    }

    /// <summary>Gets a project's runs, newest first.</summary>
    /// <param name="history">The saved runs.</param>
    /// <param name="projectId">The project; null for the unsorted wishlist.</param>
    /// <returns>The runs.</returns>
    public static IReadOnlyList<ShoppingRunRecord> For(IEnumerable<ShoppingRunRecord> history, Guid? projectId) =>
        [.. history.Where(r => r.ProjectId == projectId || r.Projects.Any(p => p.ProjectId == projectId)).OrderByDescending(r => r.Ended)];

    /// <summary>
    /// Drops the runs whose lists no longer exist. A run of several lists stays while any of them is still there
    /// (before 2026-12-18 it went with its first list). The unsorted wishlist always exists.
    /// </summary>
    /// <param name="history">The saved runs.</param>
    /// <param name="projects">The ids of the projects that exist.</param>
    /// <returns>How many were dropped.</returns>
    public static int Prune(List<ShoppingRunRecord> history, IReadOnlyCollection<Guid> projects) =>
        history.RemoveAll(r => SourcesOf(r).All(s => s is { } id && !projects.Contains(id)));
}
