using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Collector;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;
using EstateKeeper.Core.Watchlist;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>Owns the player's tracked data and the objects built on it.</summary>
internal sealed class EstateStore : IDisposable
{
    private static readonly TimeSpan HistorySaveEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RoutineSaveEvery = TimeSpan.FromMinutes(5);
#if DEV_BUILD || QA_BUILD
    private static readonly TimeSpan SlowSave = TimeSpan.FromMilliseconds(30);
#endif

    private readonly JsonFileStore<EstateData> file;
    private readonly JsonFileStore<LotteryHistoryData> historyFile;
    private readonly CancellationTokenSource disposing = new();
    private readonly object historySaveLock = new();
    private Task? historySave;
    private int savedHistoryVersion;
    private DateTimeOffset lastHistorySave = DateTimeOffset.MinValue;
    private Task? projectionBuild;
    private int buildingVersion = -1;

    /// <summary>The main data's safety copy, which stable 0.1.0.349 and earlier leave alone (see <see cref="JsonFileStore{T}"/>).</summary>
    public const string SafetyCopyName = "estate-data.safety-copy.json";

    /// <summary>Initializes a new instance of the <see cref="EstateStore"/> class.</summary>
    /// <param name="directory">The plugin's config folder.</param>
    /// <param name="version">This plugin version, written into the data and used to name backups.</param>
    /// <param name="settingsFile">Dalamud's settings file for EstateKeeper, backed up with the data when the version changes.</param>
    public EstateStore(string directory, string version, string? settingsFile)
    {
        var mainPath = Path.Combine(directory, "estate-data.json");
        var backups = Path.Combine(directory, VersionBackups.FolderName);
        file = new JsonFileStore<EstateData>(
            mainPath,
            keepUnknown: true,
            safetyCopy: Path.Combine(directory, SafetyCopyName),
            savedBy: version,
            olderCopies: () => VersionBackups.NewestFirst(backups, mainPath));
        historyFile = HistoryStorage.StoreIn(directory);

        var loadStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var result = file.Load();

        // Before anything is migrated or saved, a new version (or going back to an older one) copies the files as they are.
        var versionChanged = result.SavedBy != version;
        try
        {
            var made = VersionBackups.BeforeVersionChange(
                backups,
                settingsFile is null ? [file.Path] : [file.Path, settingsFile],
                result.SavedBy,
                version,
                DateTimeOffset.UtcNow);
            if (made.Count > 0)
            {
                Plugin.Log.Information($"Version {result.SavedBy ?? "0.1.0.349 or older"} -> {version}: backed up {made.Count} file(s) in the {VersionBackups.FolderName} folder.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't back up saved data before the version change: {ex.GetType().Name}");
        }

        if (result.FinishedLastSave)
        {
            Plugin.Log.Information($"The last save couldn't replace the file before EstateKeeper closed; it was finished now ({System.Diagnostics.Stopwatch.GetElapsedTime(loadStarted).TotalMilliseconds:F0} ms to load the data).");

            // While the file is still held, saving fails again in a moment, and "nothing was lost" would be followed by a
            // warning (DalamudQA's in-game check of PR 164). That warning, or the save that works, says how it stands.
            if (!result.StillHeld)
            {
                SaveHealth.Tell(new SaveNotice(
                    "EstateKeeper kept your last changes",
                    "Nothing was lost. The last save is finished now: another program was holding the file when EstateKeeper closed.",
                    false,
                    Short: "Nothing was lost."));
            }
        }

        if (result.Restored.Count > 0)
        {
            Plugin.Log.Information($"An older EstateKeeper saved the data and left out {result.Restored.Count} things it didn't know; restored them from {SafetyCopyName}. The file as it was is kept as {Path.GetFileName(result.RestoreBackup)}.");
            SaveHealth.Tell(new SaveNotice(
                "EstateKeeper restored your decorating data",
                $"An older version of EstateKeeper left out data it didn't know, such as decorating projects and shopping runs. It has been put back. The file as the older version left it is kept as {Path.GetFileName(result.RestoreBackup)} in EstateKeeper's settings folder.",
                false));
        }

        if (RecoveryNotice.For(result, DateTimeOffset.UtcNow) is { } recovery)
        {
            // Only file names are logged; full paths contain the local user name.
            var problem = result.CouldNotOpen ? "could not be opened" : result.RecoveredFrom is { } aside ? $"could not be read and was moved aside as {Path.GetFileName(aside)}" : "was missing";
            var used = result.SourcePath is { } copy ? $"loaded {Path.GetFileName(copy)} instead" : "no copy could be read, so it starts fresh";
            Plugin.Log.Warning($"Saved data {problem}; {used}.{(result.KeptSafetyCopy is { } kept ? $" The safety copy as it was is kept as {Path.GetFileName(kept)}." : string.Empty)}");
            SaveHealth.Tell(recovery);
        }

        Data = result.Value;
        Characters = new CharacterRegistry(Data.Characters ??= []);
        Clock = new LotteryClock(Data.LotteryAnchor);

        // Bring older files up to date. The original is copied aside first, so a failed migration loses nothing.
        var before = Data.SchemaVersion;
        if (before != EstateData.CurrentSchemaVersion || Data.EntryHistory is { Count: > 0 })
        {
            file.Backup($"v{before}");
        }

        var migration = DataMigrations.Migrate(Data, Clock);
        if (migration.IsNewerThanSupported)
        {
            Plugin.Log.Warning($"Saved data comes from a newer EstateKeeper (schema {migration.FromVersion}); a copy was kept before saving.");
        }
        else if (migration.Changed)
        {
            Plugin.Log.Information($"Saved data migrated from schema {migration.FromVersion} to {migration.ToVersion}: {migration.ObservationsMigrated} entry counts kept, {migration.ObservationsDropped} dropped.");
        }
        Entries = new EntryLedger(Data.Entries, Clock);
        Watchlist = new PlotWatchlist(Data.Watchlist ??= [], Data.KeptPlotNotes ??= []);
        ViewingChecklist.Ensure(Data);
        Data.LiveWorlds ??= [];
        Estates = new EstateBook(Data.Estates ??= [], Data.DemolitionPauses ??= [], Data.SharedHomes ??= []);
        var gathered = ChoreTicks.Gather(Data.Chores ??= [], [.. Data.Estates, .. Data.SharedHomes]);
        Data.PlotFilter ??= new PlotFilter { Sort = PlotSortDefault.Sort };
        Data.PlotPresets ??= [];
        Data.Gil ??= [];
        Data.Budgets ??= [];
        Data.Wishlist ??= [];
        foreach (var goal in Data.Budgets)
        {
            goal.Districts ??= [];
            goal.World ??= string.Empty;
            goal.Lines ??= [];
        }

        // Project items follow their project's goal (a removed goal unlinks it); Unsorted items from before housing
        // goals belong to the first goal.
        Data.DecorProjects ??= [];
        Core.Gardening.PlanLists.Settle(Data, Features.Gardening);
        DecorProjects.EnsureOrdered(Data);
        DecorProjects.SyncGoals(Data.DecorProjects, Data.Wishlist, Data.Budgets.Select(b => b.Id));
        HousingGoals.AdoptLooseItems(Data.Budgets, Data.Wishlist);
        // Schema 3: the history has its own compact file; older files carry it inside the main data.
        var opened = HistoryStorage.Open(Data, historyFile);
        if (opened.RecoveredFrom is not null)
        {
            Plugin.Log.Warning($"Lottery history could not be read and was moved aside as {Path.GetFileName(opened.RecoveredFrom)}. It starts again from new counts.");
            SaveHealth.Tell(new SaveNotice(
                "EstateKeeper couldn't read its lottery history",
                $"The history file was damaged, so predictions start again from new counts. The old file was kept as {Path.GetFileName(opened.RecoveredFrom)}.",
                true));
        }

        History = new LotteryHistory(opened.History);
        var cleaned = History.Sanitize();
        if (cleaned.InvalidRemoved + cleaned.DuplicatesRemoved > 0)
        {
            Plugin.Log.Information($"Lottery history cleaned: {cleaned.InvalidRemoved} invalid and {cleaned.DuplicatesRemoved} duplicate records removed.");
        }

        if (migration.Changed || opened.MovedFromMain)
        {
            History.RefreshOutcomes(Clock, DateTimeOffset.UtcNow);
            SaveHistoryNow();
            Save();
        }

        savedHistoryVersion = History.Version;
        Data.Relocations ??= [];
        Data.OddsAssumptions ??= [];
        Data.OpportunityAlerts ??= [];
        var cycleStart = Clock.CycleAt(DateTimeOffset.UtcNow).EntryStartsAt;
        Data.OddsAssumptions.RemoveAll(a => a.CycleStart != cycleStart || a.IsDefault);
        Choices = new PlotChoices(Data.PlotChoices ??= []);
        Choices.DropBefore(cycleStart);
        Data.PlanFilter ??= new PlotFilter { Buyer = BuyerFilter.Personal };

        // An older version that saved in between has its homes' chores with the homes again: they're taken in every time.
        if (gathered)
        {
            Plugin.Log.Information($"The homes' chores are in one list now: {Data.Chores.Count}.");
            Save();
        }

        // Save what was restored now, and mark the file with this version, so neither happens again at the next start.
        if ((result.Restored.Count > 0 || versionChanged) && File.Exists(file.Path))
        {
            Save();
        }
    }

    private EntryProjection? projection;
    private int projectionVersion = -1;
    private DateTimeOffset projectionAt;

    public EstateData Data { get; }

    /// <summary>Gets whether saving works, so the player is warned when it doesn't.</summary>
    public SaveHealth SaveHealth { get; } = new();

    public CharacterRegistry Characters { get; }

    public LotteryClock Clock { get; }

    public EntryLedger Entries { get; }

    /// <summary>Gets the chores, one list for all homes and characters.</summary>
    public List<Chore> Chores => Data.Chores ??= [];

    /// <summary>Gets the plots picked for the player's characters.</summary>
    public PlotChoices Choices { get; }

    public PlotWatchlist Watchlist { get; }

    public EstateBook Estates { get; }

    /// <summary>Gets entry counts logged during entry periods.</summary>
    public LotteryHistory History { get; }

    /// <summary>Gets projections learned from <see cref="History"/>, rebuilt when it grows.</summary>
    private List<CycleOutcome>? sharedOutcomes;
    private int sharedVersion = -1;

    /// <summary>Gets the past lotteries shipped with EstateKeeper, if any (empty until a history file is included).</summary>
    public IReadOnlyList<BundledLottery> Bundled { get; private set; } = [];

    /// <summary>Gets the shipped lotteries as outcomes (one per plot and period). Merged with the player's own records, most recent wins.</summary>
    public IReadOnlyCollection<CycleOutcome> SharedOutcomes
    {
        get
        {
            if (sharedOutcomes is null || sharedVersion != History.Version)
            {
                sharedOutcomes = HistoryBundle.ToOutcomes(Bundled, DataCenterOf);
                sharedVersion = History.Version;
            }

            return sharedOutcomes;
        }
    }

    /// <summary>Gets the collected entry counts shipped with EstateKeeper (how each lottery grew, and claims), if any.</summary>
    public CountBundleData BundledCounts { get; private set; } = new();

    /// <summary>Loads the collected counts shipped in the plugin folder, if there are any.</summary>
    public void LoadCountBundle(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                BundledCounts = CountBundle.Read(stream);
                Plugin.Log.Information($"Loaded {BundledCounts.Observations.Count} collected entry counts shipped with EstateKeeper.");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't read the shipped entry counts: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// Gets a copy of the history with the shipped final counts and collected counts added, for building projections,
    /// backtests and performance checks. The player's own records win where both have the same period or moment.
    /// </summary>
    public LotteryHistoryData SnapshotWithShared(DateTimeOffset now)
    {
        var snapshot = History.Data.Snapshot();
        snapshot.Outcomes = HistoryBundle.Merge(snapshot.Outcomes ?? [], SharedOutcomes);
        snapshot.Observations ??= [];
        CountBundle.AddTo(snapshot.Observations, BundledCounts.Observations, now);
        return snapshot;
    }

    /// <summary>Gets a world's data centre, for the shipped history. Set by the plugin.</summary>
    public Func<string, string?>? DataCenterOf { get; set; }

    /// <summary>Loads the history file shipped in the plugin folder, if there is one.</summary>
    public void LoadBundle(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                Bundled = HistoryBundle.Read(stream);
                sharedOutcomes = null;
                Plugin.Log.Information($"Loaded {Bundled.Count} past lotteries shipped with EstateKeeper.");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't read the shipped lottery history: {ex.GetType().Name}");
        }
    }

    /// <summary>Gets a value indicating whether the first projection has been built. Until then predictions show a loading state.</summary>
    public bool PredictionsReady => projection is not null;

    /// <summary>Starts building the first projection in the background, so it is usually ready before anyone looks.</summary>
    public void StartPredictions() => _ = Projection(DateTimeOffset.UtcNow);

    /// <summary>
    /// Gets the current projection, or null while the first one is still being built. Every build, the first included,
    /// runs in the background on a snapshot of the history (new counts every couple of minutes, a new performance
    /// measurement or an hour passing start a rebuild), and the previous projection is used until the new one is ready,
    /// so the game never waits on them.
    /// </summary>
    public EntryProjection? Projection(DateTimeOffset now)
    {
        var stale = projection is null
            ? projectionVersion == -1 || now - projectionAt > TimeSpan.FromMinutes(1) // first build, or a retry after a failed one
            : projectionVersion != History.Version || now - projectionAt > TimeSpan.FromHours(1) || performanceChanged;
        if (stale && projectionBuild is null && !disposing.IsCancellationRequested)
        {
            var version = History.Version;
            var snapshot = History.Data.Snapshot();
            snapshot.Observations ??= [];
            CountBundle.AddTo(snapshot.Observations, BundledCounts.Observations, now);
            var shared = SharedOutcomes.ToList();
            var performance = Data.Performance;
            var token = disposing.Token;
            performanceChanged = false;
            buildingVersion = version;
            projectionBuild = Task.Run(() =>
            {
                try
                {
#if DEV_BUILD || QA_BUILD
                    using var watched = LoadWatch.Part("predictions");
#endif
                    var built = Build(snapshot, shared, performance, now);
                    if (!token.IsCancellationRequested)
                    {
                        Plugin.Framework.RunOnFrameworkThread(() =>
                        {
                            projection = built;
                            projectionVersion = version;
                            projectionAt = now;
                            projectionBuild = null;
                        });
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "Rebuilding projections failed; keeping the previous ones.");
                    Plugin.Framework.RunOnFrameworkThread(() =>
                    {
                        projectionAt = now;
                        projectionVersion = version;
                        projectionBuild = null;
                    });
                }
            }, token);
        }

        return projection;
    }

    private bool performanceChanged;

    private EntryProjection Build(LotteryHistoryData history, IReadOnlyCollection<CycleOutcome> shared, Core.Evaluation.PredictionPerformance? performance, DateTimeOffset now)
    {
        var built = new EntryProjection(history, Clock, now, shared: shared, performance: performance);
        Prime(built, history, shared, now);
        return built;
    }

    /// <summary>
    /// Builds one outlook on the new projection while still in the background, before the game thread can see it. The
    /// first outlook after loading pays for compiling the whole odds path and for the projection's lazy parts (QA on
    /// PR 49: a 2-3 s freeze when that first outlook ran on the game thread while the shopping catalogs were loading).
    /// </summary>
    private void Prime(EntryProjection built, LotteryHistoryData history, IReadOnlyCollection<CycleOutcome> shared, DateTimeOffset now)
    {
        if ((history.Outcomes ?? []).Concat(shared).FirstOrDefault(o => o.Size is not null) is not { } sample)
        {
            return;
        }

        try
        {
            var traits = new PlotTraits(sample.World, sample.District, sample.Ward, sample.Plot, sample.Size, true, true);
            _ = built.Supply.Elasticity;
            _ = PlotOutlook.Build(built, traits, new CountReport(1, now, true), Clock.CycleAt(now), now);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Warming the odds path failed; the first outlook will build on the game thread.");
        }
    }

    /// <summary>Saves the history in the background when it changed, at most every few minutes.</summary>
    public void MaybeSaveHistory(DateTimeOffset now)
    {
        if (History.Version == savedHistoryVersion || now - lastHistorySave < HistorySaveEvery || historySave is { IsCompleted: false })
        {
            return;
        }

        lastHistorySave = now;
        var version = History.Version;
        var snapshot = History.Data.Snapshot();
        historySave = Task.Run(() =>
        {
            if (WriteHistory(snapshot))
            {
                savedHistoryVersion = version;
            }
        });
    }

    /// <summary>Saves the history now, on this thread (after a migration, clearing it, or when unloading).</summary>
    public void SaveHistoryNow()
    {
        historySave?.Wait(TimeSpan.FromSeconds(30));
        if (WriteHistory(History.Data))
        {
            savedHistoryVersion = History.Version;
            lastHistorySave = DateTimeOffset.UtcNow;
        }
    }

    private bool WriteHistory(LotteryHistoryData data)
    {
        lock (historySaveLock)
        {
            try
            {
                historyFile.Save(data);
                SaveHealth.Succeeded(SavedFile.History);
                return true;
            }
            catch (Exception ex)
            {
                // Only the exception type and file name are logged: messages can contain full paths with the local user name.
                LogFailure(
                    SaveHealth.Failed(SavedFile.History, SaveHealth.ReasonFor(ex), DateTimeOffset.UtcNow),
                    $"Could not save the lottery history: {JsonFileStore<LotteryHistoryData>.Describe(ex)}");
                return false;
            }
        }
    }

    /// <summary>
    /// Rebuilds what's calculated from the raw counts (outcomes, the model, measured performance). The counts are kept.
    /// Returns what the clean-up removed.
    /// </summary>
    public Core.History.SanitizeReport RebuildLearning(DateTimeOffset now)
    {
        var report = History.Rebuild(Clock, now);
        Data.Performance = null;
        performanceChanged = true;
        SaveHistoryNow();
        Save();
        return report;
    }

    /// <summary>Deletes the lottery history after copying its file aside. Your entries, houses and settings are untouched.</summary>
    public string? ClearHistory(DateTimeOffset now)
    {
        SaveHistoryNow();
        var backup = historyFile.Backup($"before-clear-{now.UtcDateTime:yyyyMMddTHHmmss}");
        History.Clear();
        Data.Performance = null;
        performanceChanged = true;
        SaveHistoryNow();
        Save();
        return backup is null ? null : Path.GetFileName(backup);
    }

    /// <summary>Gets the history file's size in bytes, or null when it doesn't exist yet.</summary>
    public long? HistoryFileBytes => File.Exists(historyFile.Path) ? new FileInfo(historyFile.Path).Length : null;

    /// <summary>Stops background work and writes anything unsaved.</summary>
    public void Dispose()
    {
        disposing.Cancel();
        try
        {
            projectionBuild?.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // Cancelled or failed: nothing to keep.
        }

        if (History.Version != savedHistoryVersion)
        {
            SaveHistoryNow();
        }

        // The last chance: nothing tries again after this.
        Save(patient: true);
        disposing.Dispose();
    }

    /// <summary>Sets measured projection performance and rebuilds projections with it.</summary>
    public void SetPerformance(Core.Evaluation.PredictionPerformance performance)
    {
        Data.Performance = performance;
        performanceChanged = true;
        Save();
    }

    /// <summary>Gets the player's assumptions for a plot this period, or null when none were set.</summary>
    public OddsAssumption? AssumptionFor(string world, ResidentialDistrict district, int ward, int plot, DateTimeOffset now)
    {
        var start = Clock.CycleAt(now).EntryStartsAt;
        return Data.OddsAssumptions.FirstOrDefault(a => a.CycleStart == start && a.IsAt(world, district, ward, plot));
    }

    /// <summary>Gets or creates the player's assumptions for a plot this period, to edit.</summary>
    public OddsAssumption EditAssumption(string world, ResidentialDistrict district, int ward, int plot, DateTimeOffset now)
    {
        if (AssumptionFor(world, district, ward, plot, now) is { } found)
        {
            return found;
        }

        var created = new OddsAssumption { World = world, District = district, Ward = ward, Plot = plot, CycleStart = Clock.CycleAt(now).EntryStartsAt };
        Data.OddsAssumptions.Add(created);
        return created;
    }

    /// <summary>
    /// Gets the player's entries on a plot this period: the recorded ones (or the number they typed), more planned, with the
    /// characters this plot was picked for among them, and how many the reported count already includes.
    /// </summary>
    public YourEntries YoursOn(string world, ResidentialDistrict district, int ward, int plot, DateTimeOffset? countReportedAt, DateTimeOffset now)
    {
        var cycle = Clock.CycleAt(now);
        var recorded = Entries.InCycle(now)
            .Where(e => e.World.Equals(world, StringComparison.OrdinalIgnoreCase) && e.District == district && e.Ward == ward && e.Plot == plot)
            .Select(e => cycle.MadeAt(e.RecordedAt))
            .ToList();
        var assumption = AssumptionFor(world, district, ward, plot, now);
        var planned = (assumption?.Planned ?? 0) + PickedFor(world, district, ward, plot, now);
        if (assumption?.Submitted is { } typed)
        {
            // Typed by the player: without recording times, Auto treats them as counted only if the count is newer than all recorded ones.
            var times = Enumerable.Range(0, Math.Max(0, typed)).Select(i => i < recorded.Count ? recorded[i] : cycle.MadeAt(now)).ToList();
            return YourEntries.From(times, planned, assumption.Counted, countReportedAt);
        }

        return YourEntries.From(recorded, planned, assumption?.Counted ?? CountedChoice.Auto, countReportedAt);
    }

    /// <summary>Gets how many characters are going to enter for a plot and haven't yet.</summary>
    public int PickedFor(string world, ResidentialDistrict district, int ward, int plot, DateTimeOffset now)
    {
        var state = Clock.StateAt(now);
        if (state.Phase != LotteryPhase.Entry || Data.PlotChoices is not { Count: > 0 })
        {
            return 0;
        }

        var entered = Entries.InCycle(now);
        return Choices.On(world, district, ward, plot, state.Cycle.EntryStartsAt).Count(c => entered.All(e => e.CharacterId != c.CharacterId));
    }

    /// <summary>Resolves whether a live plot is taking entries, in the draw, coming up or awaiting confirmation.</summary>
    public PlotStatus Status(LivePlot live, DateTimeOffset now) => PlotAvailability.Resolve(live, Clock, now);

    /// <summary>Builds the shared outlook for a live lottery plot: count, projection, odds, confidence and explanation.</summary>
    /// <remarks>
    /// Only plots confirmed in the current lottery get one (<see cref="PlotAvailability"/>): an expired phase or a count
    /// from an earlier lottery never feeds this lottery's odds.
    /// </remarks>
    public PlotOutlook? Outlook(LivePlot live, DateTimeOffset now)
    {
        if (live is not { IsLottery: true })
        {
            return null;
        }

        var status = Status(live, now);
        if (status.Status is not (PlotAvailabilityStatus.TakingEntries or PlotAvailabilityStatus.InDraw))
        {
            return null;
        }

        var cycle = Clock.CycleAt(now);
        var open = status.EntryPeriod && status.Status == PlotAvailabilityStatus.TakingEntries;
        var current = status.CountIsCurrent;
        var report = new CountReport(current ? live.Entries : null, current ? live.LastUpdated : null, open);
        var yours = YoursOn(live.World, live.District, live.Ward, live.Plot, report.ReportedAt, now);
        return Projection(now) is { } projection ? PlotOutlook.Build(projection, PlotTraits.Of(live), report, cycle, now, yours) : null;
    }

    /// <summary>Gets what EstateKeeper knows about the player for recommendations: characters, houses, goals, gil and relocation plans.</summary>
    public HousingProfile Profile()
    {
        // A goal whose house is won isn't looking for a plot any more.
        var goals = HousingGoals.Active(Data.Budgets);
        var won = GoalWins.Of(goals, Entries, Data.Characters, DateTimeOffset.UtcNow);
        return HousingProfile.Build(Data.Characters, Data.Estates, goals.Where(g => !won.ContainsKey(g.Id)), Data.Relocations, Data.Gil);
    }

    /// <summary>Builds the housing opportunities for every open plot on a world, with comparisons across the whole world.</summary>
    public IReadOnlyList<Opportunity> Opportunities(string world, DateTimeOffset now, HousingProfile? profile = null, Func<LivePlot, PlotOutlook?>? outlook = null)
    {
        var data = LiveWorld(world);
        if (data is null)
        {
            return [];
        }

        outlook ??= live => Outlook(live, now);
        return Core.Planning.Opportunities.Build(data.Plots.Select(p => (p, outlook(p))), profile ?? Profile(), p => Status(p, now));
    }

    /// <summary>Finds a plot in the last PaissaDB data, if that world has been fetched.</summary>
    public LivePlot? FindLive(string world, ResidentialDistrict district, int ward, int plot) =>
        Data.LiveWorlds.FirstOrDefault(w => w.World.Equals(world, StringComparison.OrdinalIgnoreCase))?
            .Plots.FirstOrDefault(p => p.IsAt(world, district, ward, plot));

    /// <summary>Gets the last fetched data for a world, if any.</summary>
    public LiveWorld? LiveWorld(string world) =>
        Data.LiveWorlds.FirstOrDefault(w => w.World.Equals(world, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Corrects the lottery schedule from an observed phase end. When it moved, what is saved for the current period moves
    /// with it (see <see cref="ScheduleMove"/>). Returns whether it moved.
    /// </summary>
    public bool ObserveSchedule(LotteryPhase phase, DateTimeOffset phaseEndsAt, DateTimeOffset now)
    {
        if (ScheduleMove.Observe(Data, History, Clock, phase, phaseEndsAt, now) is not { } moved)
        {
            return false;
        }

        Plugin.Log.Information($"The lottery schedule moved: this period now starts {moved.To:u} instead of {moved.From:u}. {moved.Entries} entries moved with it.");
        try
        {
            // The file still holds what was saved before the move.
            file.Backup($"before-schedule-move-{now.UtcDateTime:yyyyMMddTHHmmss}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Plugin.Log.Warning($"Couldn't back up saved data before the schedule move: {ex.GetType().Name}");
        }

        Save();
        return true;
    }

    // When the main data was last saved.
    private DateTimeOffset savedAt = DateTimeOffset.MinValue;

    /// <summary>
    /// Saves the main data unless it was saved in the last five minutes. For what comes in all the time and can be had
    /// again, because a save holds the game up for a moment.
    /// </summary>
    /// <param name="now">The time now.</param>
    /// <param name="by">What asks for it; the caller when left out.</param>
    public void SaveRoutinely(DateTimeOffset now, [System.Runtime.CompilerServices.CallerMemberName] string by = "")
    {
        if ((now - savedAt).Duration() >= RoutineSaveEvery)
        {
            Save(by: by);
        }
    }

    /// <summary>Saves the main data. Returns false (and warns the player through <see cref="SaveHealth"/>) when it fails.</summary>
    /// <param name="patient">
    /// Always wait a moment for a file another program holds. Otherwise only the first failed save waits: it holds the game
    /// for about a tenth of a second, which loses clicks when it happens at every try.
    /// </param>
    /// <param name="by">What asks for it, for the log of Dev and QA builds; the caller when left out.</param>
    public bool Save(bool patient = false, [System.Runtime.CompilerServices.CallerMemberName] string by = "")
    {
        Data.LotteryAnchor = Clock.Anchor == LotteryClock.DefaultAnchor ? null : Clock.Anchor;
        try
        {
            file.Save(Data, patient || !SaveHealth.IsFailing(SavedFile.Main));
            SaveHealth.Succeeded(SavedFile.Main);
            savedAt = DateTimeOffset.UtcNow;
            return true;
        }
        catch (Exception ex)
        {
            // Only the exception type and file name are logged: messages can contain full paths with the local user name.
            LogFailure(
                SaveHealth.Failed(SavedFile.Main, SaveHealth.ReasonFor(ex), DateTimeOffset.UtcNow),
                $"Could not save EstateKeeper data: {JsonFileStore<EstateData>.Describe(ex)}");
            return false;
        }
#if DEV_BUILD || QA_BUILD
        finally
        {
            // Dev and QA builds only: one save held the game up for about 116 ms, and nothing said why (DalamudQA, 2027-01-01).
            var times = file.LastSave;
            Plugin.Log.Information($"[save] for {by}, {times.Total.TotalMilliseconds:F0} ms");
            if (times.Total >= SlowSave)
            {
                Plugin.Log.Information($"[perf] a save took {times.Total.TotalMilliseconds:F0} ms: preparing {times.Preparing.TotalMilliseconds:F0}, writing {times.Writing.TotalMilliseconds:F0}, waiting for a busy file {times.Waiting.TotalMilliseconds:F0}");
            }
        }
#endif
    }

    // An error only when the player is told: Dalamud reports a dev plugin's errors, and a file that is busy for a moment
    // isn't one (DalamudQA's in-game check of PR 140).
    private static void LogFailure(SaveFailure failure, string message)
    {
        if (failure == SaveFailure.Announced)
        {
            Plugin.Log.Error(message);
        }
        else
        {
            Plugin.Log.Warning(message);
        }
    }
}
