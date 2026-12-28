using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.History;

/// <summary>What one call to <see cref="LotteryHistory.Record"/> did.</summary>
public sealed class RecordReport
{
    /// <summary>Gets the number of new observations kept.</summary>
    public int Added { get; internal set; }

    /// <summary>Gets the number already stored (the same download seen again).</summary>
    public int Duplicates { get; internal set; }

    /// <summary>Gets the number skipped because the count hadn't changed recently.</summary>
    public int Unchanged { get; internal set; }

    /// <summary>Gets the number kept but flagged and excluded from learning.</summary>
    public int Flagged { get; internal set; }

    /// <summary>Gets the plots rejected, by reason.</summary>
    public Dictionary<RejectReason, int> Rejected { get; } = [];

    /// <summary>Gets the observations accepted this time (new or not), for recording predictions.</summary>
    public List<LotteryObservation> Accepted { get; } = [];
}

/// <summary>What <see cref="LotteryHistory.Sanitize"/> cleaned up.</summary>
/// <param name="InvalidRemoved">Unreadable or impossible records dropped.</param>
/// <param name="DuplicatesRemoved">Exact duplicates dropped.</param>
public sealed record SanitizeReport(int InvalidRemoved, int DuplicatesRemoved);

/// <summary>
/// The lottery history: validated observations, per-period outcomes and recorded projections. Only data that
/// passes <see cref="ObservationCheck"/> gets in; anything suspicious is kept but flagged so it never trains a model.
/// </summary>
public sealed class LotteryHistory
{
    /// <summary>How long observations are kept.</summary>
    public static readonly TimeSpan KeepObservations = TimeSpan.FromDays(120);

    /// <summary>How long outcomes are kept (they are small).</summary>
    public static readonly TimeSpan KeepOutcomes = TimeSpan.FromDays(400);

    /// <summary>How long recorded projections are kept.</summary>
    public static readonly TimeSpan KeepPredictions = TimeSpan.FromDays(120);

    /// <summary>An unchanged count is stored again only after this long, to bound storage.</summary>
    public static readonly TimeSpan RepeatAfter = TimeSpan.FromHours(6);

    /// <summary>A last entry-period count this close to the close counts as "last seen before close".</summary>
    public static readonly TimeSpan NearClose = TimeSpan.FromHours(12);

    /// <summary>How far a schedule move can shift a period: half of one, since the nearest period is the one that moved.</summary>
    private static readonly TimeSpan LongestMove = LotteryRules.Default.CycleLength / 2;

    /// <summary>Initializes a new instance of the <see cref="LotteryHistory"/> class.</summary>
    public LotteryHistory(LotteryHistoryData data)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        Data.Observations ??= [];
        Data.Outcomes ??= [];
        Data.Predictions ??= [];
    }

    /// <summary>Gets the stored data.</summary>
    public LotteryHistoryData Data { get; }

    /// <summary>Gets a number that changes whenever the history does, for caching.</summary>
    public int Version { get; private set; }

    /// <summary>Validates and stores the counts from one download.</summary>
    public RecordReport Record(IEnumerable<LivePlot> plots, LotteryClock clock, DateTimeOffset downloadedAt, Func<string, string?>? dataCenterOf = null)
    {
        ArgumentNullException.ThrowIfNull(plots);
        ArgumentNullException.ThrowIfNull(clock);
        var report = new RecordReport();
        var touched = new HashSet<PlotCycleKey>();

        // A world's download brings some hundred plots, and the history has thousands of counts: sorted once, not searched
        // for every plot.
        var kept = Data.Observations.GroupBy(o => (o.Ward, o.Plot)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var plot in plots)
        {
            var reason = ObservationCheck.Check(plot, clock, downloadedAt, dataCenterOf?.Invoke(plot.World), out var observation);
            if (reason != RejectReason.None)
            {
                report.Rejected[reason] = report.Rejected.GetValueOrDefault(reason) + 1;
                continue;
            }

            report.Accepted.Add(observation!);
            switch (Add(observation!, kept))
            {
                case AddResult.Added: report.Added++; touched.Add(observation!.Key); break;
                case AddResult.Flagged: report.Flagged++; touched.Add(observation!.Key); break;
                case AddResult.Duplicate: report.Duplicates++; break;
                default: report.Unchanged++; break;
            }
        }

        var pruned = Prune(downloadedAt);
        UpdateOutcomes(touched, clock, downloadedAt);
        if (touched.Count > 0 || pruned)
        {
            Version++;
        }

        return report;
    }

    /// <summary>
    /// Keeps a full world download's open lottery plots as that period's housing supply. One census per world and
    /// period. Plots don't open during a period, but won plots can drop off the list during results, so a later
    /// download only replaces an earlier one when it lists more plots.
    /// </summary>
    public bool RecordCensus(SupplyCensus census)
    {
        ArgumentNullException.ThrowIfNull(census);
        Data.Supply ??= [];
        var existing = Data.Supply.FirstOrDefault(c => c.World.Equals(census.World, StringComparison.OrdinalIgnoreCase) && c.CycleStart == census.CycleStart);
        if (existing is not null && existing.Plots.Count >= census.Plots.Count)
        {
            return false;
        }

        if (existing is not null)
        {
            Data.Supply.Remove(existing);
        }

        Data.Supply.Add(census);
        Data.Supply.RemoveAll(c => census.ObservedAt - c.CycleStart > KeepOutcomes);
        Version++;
        return true;
    }

    /// <summary>
    /// Files everything kept for the period starting at <paramref name="from"/> under <paramref name="to"/> instead,
    /// because the lottery schedule moved. Call <see cref="RefreshOutcomes"/> afterwards. Changed records are replaced
    /// by copies, since a background snapshot may still be reading the originals.
    /// </summary>
    public void MovePeriod(DateTimeOffset from, DateTimeOffset to)
    {
        if (from == to)
        {
            return;
        }

        Data.Observations = Data.Observations.Select(o => o.CycleStart == from ? o.InPeriod(to) : o).ToList();
        Data.Predictions = Data.Predictions.Select(p => p.CycleStart == from ? p.InPeriod(to) : p).ToList();

        var taken = Data.Outcomes.Where(o => o.CycleStart == to).Select(o => o.Key).ToHashSet();
        Data.Outcomes.RemoveAll(o => o.CycleStart == from && taken.Contains(o.Key with { CycleStart = to }));
        foreach (var outcome in Data.Outcomes.Where(o => o.CycleStart == from))
        {
            outcome.CycleStart = to;
        }

        // One census per world and period: the one listing more plots wins, as in RecordCensus.
        Data.Supply = (Data.Supply ?? [])
            .Select(c => c.CycleStart == from ? c.InPeriod(to) : c)
            .GroupBy(c => (World: c.World.ToUpperInvariant(), c.CycleStart))
            .Select(g => g.MaxBy(c => c.Plots.Count)!)
            .ToList();
        Version++;
    }

    /// <summary>Re-derives every outcome, for example after a schedule change or migration.</summary>
    public void RefreshOutcomes(LotteryClock clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clock);
        UpdateOutcomes(Data.Observations.Select(o => o.Key).ToHashSet(), clock, now);
        Version++;
    }

    /// <summary>
    /// Rebuilds what's calculated from the raw counts: removes invalid records and duplicates, then re-derives every
    /// outcome. The counts themselves are kept. Returns what the clean-up removed.
    /// </summary>
    public SanitizeReport Rebuild(LotteryClock clock, DateTimeOffset now)
    {
        var report = Sanitize();
        RefreshOutcomes(clock, now);
        return report;
    }

    /// <summary>Deletes everything learned: counts, outcomes, recorded projections and supply. Can't be undone.</summary>
    public void Clear()
    {
        Data.Observations.Clear();
        Data.Outcomes.Clear();
        Data.Predictions.Clear();
        Data.Supply.Clear();
        Version++;
    }

    /// <summary>Stores a projection, once per plot, period, checkpoint (or stage, for older records) and model version.</summary>
    public bool RecordPrediction(PredictionRecord prediction)
    {
        ArgumentNullException.ThrowIfNull(prediction);
        var key = prediction.Key;
        if (Data.Predictions.Any(p => p.IsFor(key) && p.ModelVersion == prediction.ModelVersion
            && (prediction.Checkpoint is { } c ? p.Checkpoint == c : p.Stage == prediction.Stage)))
        {
            return false;
        }

        Data.Predictions.Add(prediction);
        var outcome = Data.Outcomes.FirstOrDefault(o => o.IsFor(key));
        if (outcome is not null)
        {
            outcome.EstimatedEntries = prediction.Likely;
        }

        Version++;
        return true;
    }

    /// <summary>Removes impossible records and exact duplicates, such as those left by a damaged or hand-edited file.</summary>
    public SanitizeReport Sanitize()
    {
        var before = Data.Observations.Count + Data.Outcomes.Count + Data.Predictions.Count;
        Data.Observations.RemoveAll(o => o is null || !IsValid(o));
        Data.Outcomes.RemoveAll(o => o is null || string.IsNullOrWhiteSpace(o.World) || o.Ward is < 1 or > HousingInfo.Wards || o.Plot is < 1 or > HousingInfo.PlotsPerWard);
        Data.Predictions.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.World) || p.Ward is < 1 or > HousingInfo.Wards || p.Plot is < 1 or > HousingInfo.PlotsPerWard);
        var invalid = before - (Data.Observations.Count + Data.Outcomes.Count + Data.Predictions.Count);

        var countBefore = Data.Observations.Count + Data.Outcomes.Count;
        Data.Observations = Data.Observations
            .GroupBy(o => (o.Key, o.Phase, o.ObservedAt, o.Entries))
            .Select(g => g.First())
            .OrderBy(o => o.ObservedAt)
            .ToList();
        Data.Outcomes = Data.Outcomes
            .GroupBy(o => o.Key)
            .Select(g => g.OrderByDescending(o => o.Status == OutcomeStatus.Confirmed).First())
            .ToList();
        var duplicates = countBefore - (Data.Observations.Count + Data.Outcomes.Count);
        if (invalid + duplicates > 0)
        {
            Version++;
        }

        return new SanitizeReport(invalid, duplicates);
    }

    /// <summary>Works out a plot's outcome for one period from its observations.</summary>
    public static CycleOutcome Derive(IReadOnlyList<LotteryObservation> observations, LotteryCycle cycle, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(observations);
        var usable = observations.Where(o => o.IsUsable).ToList();
        var latest = observations.OrderBy(o => o.ObservedAt).Last();
        var outcome = new CycleOutcome
        {
            World = latest.World,
            DataCenter = observations.Select(o => o.DataCenter).LastOrDefault(d => d is not null),
            District = latest.District,
            Ward = latest.Ward,
            Plot = latest.Plot,
            Size = observations.Select(o => o.Size).LastOrDefault(s => s is not null),
            Personal = observations.Select(o => o.Personal).LastOrDefault(s => s is not null),
            FreeCompany = observations.Select(o => o.FreeCompany).LastOrDefault(s => s is not null),
            Price = observations.Select(o => o.Price).LastOrDefault(s => s is not null),
            CycleStart = cycle.EntryStartsAt,
            SeenAt = latest.ObservedAt,
        };

        var entry = usable.Where(o => o.Phase == ObservedPhase.Entry).OrderBy(o => o.ObservedAt).ToList();
        var results = usable.Where(o => o.Phase == ObservedPhase.Results).ToList();
        var highestEntry = entry.Count > 0 ? entry.Max(o => o.Entries) : (int?)null;
        outcome.LastEntrySeenAt = entry.LastOrDefault()?.ObservedAt;

        if (results.Count > 0)
        {
            var counts = results.Select(o => o.Entries).Distinct().ToList();
            if (counts.Count == 1 && (highestEntry is null || counts[0] >= highestEntry))
            {
                outcome.Status = OutcomeStatus.Confirmed;
                outcome.ConfirmedEntries = counts[0];
                outcome.AtLeast = counts[0];
                return outcome;
            }

            // Results-period counts that disagree with each other or with entries: keep only what is certain.
            outcome.Status = OutcomeStatus.Partial;
            outcome.AtLeast = Math.Max(highestEntry ?? 0, results.Min(o => o.Entries));
            return outcome;
        }

        if (entry.Count == 0)
        {
            outcome.Status = OutcomeStatus.Unknown;
            return outcome;
        }

        outcome.AtLeast = highestEntry;
        outcome.Status = now < cycle.ResultsStartAt
            ? OutcomeStatus.InProgress
            : cycle.ResultsStartAt - entry[^1].ObservedAt <= NearClose ? OutcomeStatus.LastSeenBeforeClose : OutcomeStatus.Partial;
        return outcome;
    }

    private static bool IsValid(LotteryObservation o) =>
        !string.IsNullOrWhiteSpace(o.World)
        && o.Ward is >= 1 and <= HousingInfo.Wards
        && o.Plot is >= 1 and <= HousingInfo.PlotsPerWard
        && o.Entries >= 0
        && o.ObservedAt >= ObservationCheck.EarliestPlausible
        && o.CycleStart >= ObservationCheck.EarliestPlausible - TimeSpan.FromDays(9)
        // A period that turned out to start later (the schedule moved) keeps the counts seen before its new start.
        && o.ObservedAt >= o.CycleStart - LongestMove;

    private AddResult Add(LotteryObservation observation, Dictionary<(int Ward, int Plot), List<LotteryObservation>> kept)
    {
        var key = observation.Key;
        if (!kept.TryGetValue((observation.Ward, observation.Plot), out var here))
        {
            kept[(observation.Ward, observation.Plot)] = here = [];
        }

        var same = here.Where(o => o.IsFor(key)).ToList();

        // The same download (or the same sighting downloaded again after a restart).
        var exact = same.Where(o => o.Phase == observation.Phase && (o.ObservedAt - observation.ObservedAt).Duration() < TimeSpan.FromSeconds(1)).ToList();
        if (exact.Count > 0)
        {
            if (exact.Exists(o => o.Entries == observation.Entries))
            {
                return AddResult.Duplicate;
            }

            // Two counts for one sighting: neither can be trusted.
            exact.ForEach(o => o.Issue = ObservationIssue.Conflict);
            observation.Issue = ObservationIssue.Conflict;
            Keep();
            return AddResult.Flagged;
        }

        // An unchanged count seen again shortly after adds nothing but storage. A flagged count isn't one to compare
        // with: a good count that happens to equal it would be thrown away.
        var before = same.Where(o => o.Phase == observation.Phase && o.ObservedAt < observation.ObservedAt).ToList();
        if (Repeats(before.Where(o => o.IsUsable).MaxBy(o => o.ObservedAt)))
        {
            return AddResult.Unchanged;
        }

        // Entries can't be withdrawn, so a count below an earlier one in the same period is wrong.
        var earlierHigh = same.Where(o => o.IsUsable && o.ObservedAt < observation.ObservedAt).Select(o => (int?)o.Entries).Max();
        if (earlierHigh is { } high && observation.Entries < high)
        {
            // The same wrong count again is no news either.
            if (Repeats(before.MaxBy(o => o.ObservedAt)))
            {
                return AddResult.Unchanged;
            }

            observation.Issue = ObservationIssue.Decrease;
            Keep();
            return AddResult.Flagged;
        }

        // A late-arriving older sighting can also show that a newer one was too low.
        foreach (var later in same.Where(o => o.IsUsable && o.ObservedAt > observation.ObservedAt && o.Entries < observation.Entries))
        {
            later.Issue = ObservationIssue.Decrease;
        }

        Keep();
        return AddResult.Added;

        void Keep()
        {
            Data.Observations.Add(observation);
            here.Add(observation);
        }

        bool Repeats(LotteryObservation? last) =>
            last is not null && last.Entries == observation.Entries && observation.ObservedAt - last.ObservedAt < RepeatAfter;
    }

    // Returns whether anything was removed: what is built from the history is then out of date.
    private bool Prune(DateTimeOffset now) =>
        Data.Observations.RemoveAll(o => now - o.ObservedAt > KeepObservations)
        + Data.Outcomes.RemoveAll(o => now - o.CycleStart > KeepOutcomes)
        + Data.Predictions.RemoveAll(p => now - p.MadeAt > KeepPredictions) > 0;

    private void UpdateOutcomes(HashSet<PlotCycleKey> keys, LotteryClock clock, DateTimeOffset now)
    {
        if (keys.Count == 0)
        {
            return;
        }

        var byKey = Data.Observations.Where(o => keys.Contains(o.Key)).GroupBy(o => o.Key);
        foreach (var group in byKey)
        {
            var cycle = clock.CycleFrom(group.Key.CycleStart);
            var derived = Derive(group.ToList(), cycle, now);
            var existing = Data.Outcomes.FirstOrDefault(o => o.IsFor(group.Key));
            if (existing is not null)
            {
                // A confirmed outcome stays confirmed even after its observations expire, but not when one speaks against it.
                if (existing.Status == OutcomeStatus.Confirmed && derived.Status != OutcomeStatus.Confirmed && !group.Any(o => Contradicts(o, existing)))
                {
                    continue;
                }

                derived.EstimatedEntries = existing.EstimatedEntries;
                Data.Outcomes.Remove(existing);
            }

            derived.EstimatedEntries ??= Data.Predictions.Where(p => p.IsFor(group.Key)).MaxBy(p => p.MadeAt)?.Likely;
            Data.Outcomes.Add(derived);
        }
    }

    // A different final count, or more entries than the final count before the draw. A count flagged as too low says nothing.
    private static bool Contradicts(LotteryObservation seen, CycleOutcome confirmed) => seen.Phase == ObservedPhase.Results
        ? seen.Issue != ObservationIssue.Decrease && seen.Entries != confirmed.ConfirmedEntries
        : seen.IsUsable && seen.Entries > confirmed.ConfirmedEntries;

    private enum AddResult
    {
        Added,
        Flagged,
        Duplicate,
        Unchanged,
    }
}
