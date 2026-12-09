using System.Net.Http;
using System.Reflection;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper;

/// <summary>
/// Fetches open plots for the watched worlds from PaissaDB, the service behind PaissaHouse. Off by default.
/// Polite by design: only watched worlds, only while the EstateKeeper window is open (at most every 10 minutes)
/// plus once after each lottery phase change, with backoff on errors. Nothing is ever uploaded.
/// </summary>
internal sealed class LivePlotService : IDisposable
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(2);
    private static readonly TimeSpan ManualCooldown = TimeSpan.FromMinutes(1);

    private readonly Plugin plugin;
    private readonly HttpClient http;
    private readonly CancellationTokenSource stop = new();
    private DateTimeOffset nextFetch = DateTimeOffset.MinValue;
    private TimeSpan backoff = RefreshInterval;
    private LotteryPhase? lastPhase;
    private bool inFlight;

    public LivePlotService(Plugin plugin)
    {
        this.plugin = plugin;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0";
        http = new HttpClient { BaseAddress = new Uri("https://paissadb.zhu.codes/"), Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"EstateKeeper/{version} (+https://github.com/Renomaly/Renomaly-Plugins)");
    }

    /// <summary>Gets the last error, or null after a successful fetch.</summary>
    public string? LastError { get; private set; }

    /// <summary>Gets a value indicating whether a fetch is running.</summary>
    public bool IsFetching => inFlight;

    /// <summary>Gets a value indicating whether "Refresh now" may be used.</summary>
    public bool CanRefreshNow(DateTimeOffset now) =>
        !inFlight && plugin.Store.Data.LiveWorlds.All(w => now - w.FetchedAt >= ManualCooldown);

    /// <summary>Called every frame.</summary>
    public void Tick(DateTimeOffset now, bool windowOpen)
    {
        if (!plugin.Configuration.LivePlotData || inFlight)
        {
            return;
        }

        var phase = plugin.Store.Clock.StateAt(now).Phase;
        var phaseChanged = lastPhase is not null && lastPhase != phase;
        lastPhase = phase;
        if (phaseChanged)
        {
            // PaissaDB needs a few minutes to see the new phase; spread clients out a little.
            nextFetch = Min(nextFetch, now + TimeSpan.FromMinutes(5 + Random.Shared.Next(0, 6)));
        }

        if (now < nextFetch || (!windowOpen && !phaseChanged && nextFetch != DateTimeOffset.MinValue))
        {
            return;
        }

        Start(now);
    }

    /// <summary>Fetches now, if the cooldown allows.</summary>
    public void RefreshNow(DateTimeOffset now)
    {
        if (plugin.Configuration.LivePlotData && CanRefreshNow(now))
        {
            Start(now);
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        http.Dispose();
        stop.Dispose();
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private void Start(DateTimeOffset now)
    {
        var worlds = plugin.Configuration.WatchedWorlds
            .Select(name => (Name: name, Id: plugin.Worlds.IdOf(name)))
            .Where(w => w.Id is not null)
            .ToList();
        if (worlds.Count == 0)
        {
            nextFetch = now + RefreshInterval;
            return;
        }

        inFlight = true;
        var token = stop.Token;
        _ = Task.Run(
            async () =>
            {
                var results = new List<LiveWorld>();
                string? error = null;
                foreach (var (name, id) in worlds)
                {
                    try
                    {
                        var json = await http.GetStringAsync($"worlds/{id}", token).ConfigureAwait(false);
                        results.Add(PaissaMapping.ToLive(PaissaJson.ParseWorld(json), DateTimeOffset.UtcNow));
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                    {
                        error = ex is HttpRequestException { StatusCode: { } code }
                            ? $"PaissaDB answered {(int)code} for {name}"
                            : $"Could not reach PaissaDB ({ex.GetType().Name})";
                    }
                }

                await Plugin.Framework.RunOnFrameworkThread(() => Apply(results, error)).ConfigureAwait(false);
            },
            token);
    }

    /// <summary>Gets what the last download added to the lottery history.</summary>
    public RecordReport? LastRecord { get; private set; }

    // Keeps the projection shown for each plot once per stage of the entry period, so it can be checked later.
    private void RecordPredictions(RecordReport report, DateTimeOffset now)
    {
        var clock = plugin.Store.Clock;
        var current = clock.CycleAt(now);
        if (current.PhaseAt(now) != LotteryPhase.Entry)
        {
            return;
        }

        var projection = plugin.Store.Projection(now);
        foreach (var seen in report.Accepted.Where(o => o.Phase == ObservedPhase.Entry && o.CycleStart == current.EntryStartsAt && o.IsUsable))
        {
            var progress = EntryProjection.Progress(current, seen.ObservedAt);
            var traits = new PlotTraits(seen.World, seen.District, seen.Ward, seen.Plot, seen.Size, seen.Personal ?? false, seen.FreeCompany ?? false, seen.Price);
            if (projection.Project(seen.Entries, progress, traits) is not { } projected)
            {
                continue;
            }

            plugin.Store.History.RecordPrediction(new PredictionRecord
            {
                World = seen.World,
                District = seen.District,
                Ward = seen.Ward,
                Plot = seen.Plot,
                CycleStart = seen.CycleStart,
                MadeAt = now,
                ModelVersion = EntryProjection.ModelVersion,
                Stage = EntryProjection.Stage(progress),
                Entries = seen.Entries,
                ObservedAt = seen.ObservedAt,
                Low = projected.Low,
                Likely = projected.Likely,
                High = projected.High,
                Basis = projected.Basis,
            });
        }
    }

    private void Apply(List<LiveWorld> results, string? error)
    {
        var now = DateTimeOffset.UtcNow;
        var stored = plugin.Store.Data.LiveWorlds;
        foreach (var world in results)
        {
            var old = stored.FirstOrDefault(w => w.World.Equals(world.World, StringComparison.OrdinalIgnoreCase));
            world.LastViewedAt = old?.LastViewedAt;
            stored.RemoveAll(w => w.World.Equals(world.World, StringComparison.OrdinalIgnoreCase));
            stored.Add(world);
        }

        // Keep validated entry counts so projected odds can learn, and note what was rejected and why.
        var plots = results.SelectMany(w => w.Plots).ToList();
        if (ScheduleCheck.Suggest(plots, plugin.Store.Clock, now) is { } moved && plugin.Store.Clock.Observe(moved.Phase, moved.EndsAt))
        {
            Plugin.Log.Information($"PaissaDB shows the lottery schedule has moved; the current phase now ends {moved.EndsAt:u}.");
            plugin.Store.History.RefreshOutcomes(plugin.Store.Clock, now);
        }

        var report = plugin.Store.History.Record(plots, plugin.Store.Clock, now, plugin.Worlds.DataCenterOf);
        LastRecord = report;
        RecordPredictions(report, now);

        // Forget worlds that are no longer watched.
        stored.RemoveAll(w => !plugin.Configuration.WatchedWorlds.Contains(w.World, StringComparer.OrdinalIgnoreCase));

        LastError = error;
        backoff = error is null ? RefreshInterval : TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
        nextFetch = now + backoff;
        inFlight = false;
        if (error is not null)
        {
            Plugin.Log.Warning(error);
        }

        if (results.Count > 0)
        {
            // Saved after every download, so the history survives plugin and game restarts.
            plugin.Store.Save();
        }
    }
}
