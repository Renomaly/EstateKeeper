using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;
using EstateKeeper.Core.Watchlist;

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
        Characters = new CharacterRegistry(Data.Characters);
        Clock = new LotteryClock(Data.LotteryAnchor);
        Entries = new EntryLedger(Data.Entries, Clock);
        Watchlist = new PlotWatchlist(Data.Watchlist ??= []);
        Data.LiveWorlds ??= [];
        Estates = new EstateBook(Data.Estates ??= []);
        Data.PlotFilter ??= new PlotFilter();
        Data.Gil ??= [];
        Data.Budgets ??= [];
        Data.Wishlist ??= [];
        History = new EntryHistory(Data.EntryHistory ??= []);
        Data.Relocations ??= [];
        Data.PlanFilter ??= new PlotFilter { Buyer = BuyerFilter.Personal };
    }

    private EntryProjection? projection;
    private int projectionSamples = -1;
    private DateTimeOffset projectionAt;

    public EstateData Data { get; }

    public CharacterRegistry Characters { get; }

    public LotteryClock Clock { get; }

    public EntryLedger Entries { get; }

    public PlotWatchlist Watchlist { get; }

    public EstateBook Estates { get; }

    /// <summary>Gets entry counts logged during entry periods.</summary>
    public EntryHistory History { get; }

    /// <summary>Gets projections learned from <see cref="History"/>, rebuilt when it grows.</summary>
    public EntryProjection Projection(DateTimeOffset now)
    {
        if (projection is null || projectionSamples != History.All.Count || now - projectionAt > TimeSpan.FromHours(1))
        {
            projection = new EntryProjection(History.All, Clock, now);
            projectionSamples = History.All.Count;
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
