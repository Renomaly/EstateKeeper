using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;
using EstateKeeper.Core.Watchlist;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>Owns the player's tracked data and the objects built on it.</summary>
internal sealed class EstateStore
{
    private readonly JsonFileStore<EstateData> file;

    public EstateStore(string directory)
    {
        file = new JsonFileStore<EstateData>(Path.Combine(directory, "estate-data.json"));

        var result = file.Load();
        if (result.RecoveredFrom is not null)
        {
            // Only the file name is logged; full paths contain the local user name.
            Plugin.Log.Warning($"Saved data could not be read and was moved aside as {Path.GetFileName(result.RecoveredFrom)}.");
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
        Watchlist = new PlotWatchlist(Data.Watchlist ??= []);
        Data.LiveWorlds ??= [];
        Estates = new EstateBook(Data.Estates ??= []);
        Data.PlotFilter ??= new PlotFilter();
        Data.Gil ??= [];
        Data.Budgets ??= [];
        Data.Wishlist ??= [];
        foreach (var goal in Data.Budgets)
        {
            goal.Districts ??= [];
            goal.World ??= string.Empty;
            goal.Lines ??= [];
        }

        // Wishlist items from before housing goals belong to the first goal.
        HousingGoals.AdoptLooseItems(Data.Budgets, Data.Wishlist);
        History = new LotteryHistory(Data.LotteryHistory ??= new LotteryHistoryData());
        var cleaned = History.Sanitize();
        if (cleaned.InvalidRemoved + cleaned.DuplicatesRemoved > 0)
        {
            Plugin.Log.Information($"Lottery history cleaned: {cleaned.InvalidRemoved} invalid and {cleaned.DuplicatesRemoved} duplicate records removed.");
        }

        if (migration.Changed)
        {
            History.RefreshOutcomes(Clock, DateTimeOffset.UtcNow);
            Save();
        }
        Data.Relocations ??= [];
        Data.PlanFilter ??= new PlotFilter { Buyer = BuyerFilter.Personal };
    }

    private EntryProjection? projection;
    private int projectionVersion = -1;
    private DateTimeOffset projectionAt;

    public EstateData Data { get; }

    public CharacterRegistry Characters { get; }

    public LotteryClock Clock { get; }

    public EntryLedger Entries { get; }

    /// <summary>Gets a character's lottery record (or everyone's when <paramref name="characterId"/> is null), including cleared entries.</summary>
    public EntryRecord RecordOf(ulong? characterId = null)
    {
        var entries = Entries.All.Where(e => characterId is null || e.CharacterId == characterId);
        var cleared = (Data.ClearedRecord ?? []).Where(c => characterId is null || c.Key == characterId)
            .Select(c => c.Value).Aggregate(EntryRecord.None, (a, b) => a.After(b));
        return EntryRecord.Of(entries).After(cleared);
    }

    /// <summary>
    /// Clears finished entries older than the player's chosen history length. Their results stay in the player's record;
    /// nothing else in EstateKeeper uses finished entries (predictions learn from lottery history, not entries).
    /// </summary>
    /// <returns>How many entries were cleared.</returns>
    public int ClearOldEntries(int? keepDays, DateTimeOffset now)
    {
        if (keepDays is not { } days)
        {
            return 0;
        }

        var removed = Entries.ClearFinishedBefore(now.AddDays(-days));
        if (removed.Count == 0)
        {
            return 0;
        }

        Data.ClearedRecord ??= [];
        foreach (var group in removed.GroupBy(e => e.CharacterId))
        {
            Data.ClearedRecord[group.Key] = EntryRecord.Of(group).After(Data.ClearedRecord.GetValueOrDefault(group.Key));
        }

        Save();
        return removed.Count;
    }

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

    public EntryProjection Projection(DateTimeOffset now)
    {
        if (projection is null || projectionVersion != History.Version || now - projectionAt > TimeSpan.FromHours(1))
        {
            projection = new EntryProjection(History.Data, Clock, now, shared: SharedOutcomes);
            projectionVersion = History.Version;
            projectionAt = now;
        }

        return projection;
    }

    /// <summary>Finds a plot in the last PaissaDB data, if that world has been fetched.</summary>
    public LivePlot? FindLive(string world, ResidentialDistrict district, int ward, int plot) =>
        Data.LiveWorlds.FirstOrDefault(w => w.World.Equals(world, StringComparison.OrdinalIgnoreCase))?
            .Plots.FirstOrDefault(p => p.IsAt(world, district, ward, plot));

    /// <summary>Gets the last fetched data for a world, if any.</summary>
    public LiveWorld? LiveWorld(string world) =>
        Data.LiveWorlds.FirstOrDefault(w => w.World.Equals(world, StringComparison.OrdinalIgnoreCase));

    public void Save()
    {
        Data.LotteryAnchor = Clock.Anchor == LotteryClock.DefaultAnchor ? null : Clock.Anchor;
        try
        {
            file.Save(Data);
        }
        catch (IOException ex)
        {
            Plugin.Log.Error($"Could not save EstateKeeper data: {ex.GetType().Name}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Plugin.Log.Error($"Could not save EstateKeeper data: {ex.GetType().Name}");
        }
    }
}
