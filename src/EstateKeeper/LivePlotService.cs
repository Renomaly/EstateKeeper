using EstateKeeper.Core.Evaluation;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper;

/// <summary>
/// Live open-plot data from PaissaDB, the service behind PaissaHouse. Off by default; nothing is ever uploaded.
/// Follows the PaissaDB maintainer's guidance and the PaissaDB website's own client: connect to the websocket,
/// load each watched world once, then apply the plot_open, plot_update and plot_sold events PaissaDB pushes.
/// No polling. Final lottery counts from other worlds on the watched worlds' data centres, which arrive over the
/// same connection anyway, are kept for learning too. Reconnects like the website does (up to 5 quick tries, and not after a clean close unless the
/// server is restarting); after that, "Reconnect" in Settings tries again.
/// </summary>
internal sealed class LivePlotService : IDisposable
{
    private static readonly Uri SocketUri = new("wss://paissadb.zhu.codes/ws");
    private const int MaxReconnects = 5;
    private const int MaxMessageBytes = 1 << 20;

    // A world is only loaded again after a long disconnect, when events were missed, and never more often than this.
    private static readonly TimeSpan ReloadAfterGap = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan MinReloadSpacing = TimeSpan.FromHours(6);

    // A manual Refresh reloads the watched worlds' plot lists, like reloading the PaissaDB website: at most once per
    // 15 minutes, so the button can't hammer PaissaDB. Live updates keep arriving over the websocket in between.
    private static readonly TimeSpan ManualReloadSpacing = TimeSpan.FromMinutes(15);
    private DateTimeOffset? lastManualReload;
    private bool reloadRequested;

    // Events are collected and written to the lottery history (and disk) in batches.
    private static readonly TimeSpan FlushEvery = TimeSpan.FromMinutes(2);

    private readonly Plugin plugin;
    private readonly HttpClient http;
    private readonly string userAgent;
    private readonly ConcurrentQueue<string> inbox = new();
    private readonly ConcurrentQueue<(string Name, LiveWorld? World, string? Error)> loaded = new();
    private readonly Dictionary<string, DateTimeOffset> loadedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<LivePlot> pending = [];
    private CancellationTokenSource? session;
    private volatile int socketState; // 0 idle, 1 connecting, 2 connected
    private int generation;
    private volatile bool closedCleanly;
    private int attempts;
    private DateTimeOffset? nextAttempt = DateTimeOffset.MinValue;
    private DateTimeOffset? disconnectedAt;
    private DateTimeOffset lastFlush = DateTimeOffset.MinValue;
    private bool gaveUp;

    // PaissaDB sends {"type": "ping"} every minute or so; its README says a client that hears no ping for over 120 s
    // should reconnect. A little slack is allowed, then the silent connection is dropped and reconnected like any other
    // unexpected disconnect (sleep, network change).
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(150);

    private long lastMessageTicks;

    public LivePlotService(Plugin plugin)
    {
        this.plugin = plugin;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0";
        userAgent = $"EstateKeeper/{version} (+https://github.com/Renomaly/Renomaly-Plugins)";
        http = new HttpClient { BaseAddress = new Uri("https://paissadb.zhu.codes/"), Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    }

    /// <summary>Gets the last error, or null while all is well.</summary>
    public string? LastError { get; private set; }

    /// <summary>Gets a value indicating whether it is connecting or loading a world.</summary>
    public bool IsFetching => socketState == 1 || loading.Count > 0;

    /// <summary>Gets a value indicating whether the websocket is connected.</summary>
    public bool IsConnected => socketState == 2;

    /// <summary>Gets a short status for Settings.</summary>
    public string Status => socketState switch
    {
        2 => "Connected: updates arrive as PaissaDB receives them",
        1 => "Connecting…",
        _ => gaveUp ? "Disconnected" : "Not connected",
    };

    /// <summary>Gets what the last batch added to the lottery history.</summary>
    public RecordReport? LastRecord { get; private set; }

    /// <summary>Gets a value indicating whether "Reconnect" may be used.</summary>
    public bool CanRefreshNow(DateTimeOffset now) => plugin.Configuration.LivePlotData && socketState == 0;

    /// <summary>Connects now (after the player turns live data on, or presses Reconnect).</summary>
    public void RefreshNow(DateTimeOffset now)
    {
        if (!plugin.Configuration.LivePlotData || socketState != 0)
        {
            return;
        }

        attempts = 0;
        gaveUp = false;
        nextAttempt = now;

        // Like reloading the PaissaDB website: the plot lists are downloaded again, since changes were missed.
        reloadRequested = true;
    }

    /// <summary>
    /// Called when the player opens EstateKeeper. After PaissaDB closed the connection (it closes anonymous ones daily)
    /// or reconnecting gave up, this reconnects, the way reopening the PaissaDB website does.
    /// </summary>
    public void Resume(DateTimeOffset now)
    {
        if (gaveUp)
        {
            RefreshNow(now);
        }
    }

    /// <summary>Gets how long until Refresh may reload the plot lists again, or null when it may now.</summary>
    public TimeSpan? RefreshWait(DateTimeOffset now) =>
        lastManualReload is { } at && now - at < ManualReloadSpacing ? ManualReloadSpacing - (now - at) : null;

    /// <summary>
    /// The Plots tab's Refresh: reconnects when disconnected, otherwise reloads the watched worlds' plot lists once
    /// (at most every 15 minutes).
    /// </summary>
    public void RefreshPlots(DateTimeOffset now)
    {
        if (!plugin.Configuration.LivePlotData)
        {
            return;
        }

        if (socketState == 0)
        {
            RefreshNow(now);
            return;
        }

        if (RefreshWait(now) is not null || loading.Count > 0)
        {
            return;
        }

        lastManualReload = now;
        reloadRequested = true;
    }

    /// <summary>Called every frame on the framework thread.</summary>
    public void Tick(DateTimeOffset now, bool windowOpen)
    {
        if (!plugin.Configuration.LivePlotData)
        {
            Disconnect();
            return;
        }

        if (socketState == 0)
        {
            OnDisconnected(now);
        }

        while (loaded.TryDequeue(out var result))
        {
            loading.Remove(result.Name);
            ApplyLoaded(result.World, result.Error, now);
        }

        DrainEvents(now);

        if (socketState == 2 && now.UtcTicks - Interlocked.Read(ref lastMessageTicks) > SilenceLimit.Ticks)
        {
            // No ping for minutes: the connection is dead. Dropping it counts as an unexpected disconnect.
            Plugin.Log.Warning("PaissaDB connection went silent; reconnecting.");
            Interlocked.Exchange(ref lastMessageTicks, now.UtcTicks);
            session?.Cancel();
        }

        if (socketState == 2)
        {
            LoadWorldsAsNeeded(now);
        }

        if (pending.Count > 0 && now - lastFlush >= FlushEvery)
        {
            Flush(now);
        }
    }

    public void Dispose()
    {
        if (pending.Count > 0)
        {
            Flush(DateTimeOffset.UtcNow);
        }

        Disconnect();
        http.Dispose();
    }

    private void Disconnect()
    {
        if (session is null)
        {
            return;
        }

        Interlocked.Increment(ref generation);
        session.Cancel();
        session.Dispose();
        session = null;
        socketState = 0;

        // Turning live data back on connects straight away.
        attempts = 0;
        gaveUp = false;
        nextAttempt = DateTimeOffset.MinValue;
    }

    // Decides whether and when to try again, the way the PaissaDB website does.
    private void OnDisconnected(DateTimeOffset now)
    {
        if (session is not null)
        {
            // The connection just ended.
            session.Dispose();
            session = null;
            disconnectedAt ??= now;
            if (closedCleanly)
            {
                // PaissaDB closed the connection on purpose (other than a restart): don't hammer it.
                gaveUp = true;
                nextAttempt = null;
                LastError = "PaissaDB closed the connection. Open EstateKeeper or press Refresh to reconnect.";
                return;
            }

            attempts++;
            if (attempts > MaxReconnects)
            {
                gaveUp = true;
                nextAttempt = null;
                LastError = "Couldn't stay connected to PaissaDB. Press Reconnect to try again.";
                return;
            }

            nextAttempt = now + TimeSpan.FromMilliseconds((attempts * 1000) + Random.Shared.Next(0, 1000));
        }

        if (nextAttempt is { } at && now >= at)
        {
            nextAttempt = null;
            Connect();
        }
    }

    private void Connect()
    {
        session = new CancellationTokenSource();
        var token = session.Token;
        var mine = Interlocked.Increment(ref generation);
        socketState = 1;
        closedCleanly = false;
        _ = Task.Run(() => RunSocket(mine, token), token);
    }

    private async Task RunSocket(int mine, CancellationToken token)
    {
        try
        {
            using var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("User-Agent", userAgent);
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
            await socket.ConnectAsync(SocketUri, token).ConfigureAwait(false);
            if (mine == Volatile.Read(ref generation))
            {
                Interlocked.Exchange(ref lastMessageTicks, DateTimeOffset.UtcNow.UtcTicks);
                socketState = 2;
            }

            var buffer = new byte[16 * 1024];
            using var message = new MemoryStream();
            while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
                Interlocked.Exchange(ref lastMessageTicks, DateTimeOffset.UtcNow.UtcTicks);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    // 1012 means the server is restarting: reconnect. Any other clean close (including PaissaDB's daily
                    // close of anonymous connections after 24 hours): stop, like the PaissaDB website, until the player
                    // comes back (opens EstateKeeper, presses Refresh or Reconnect).
                    closedCleanly = result.CloseStatus is { } status && status != (WebSocketCloseStatus)1012;
                    break;
                }

                message.Write(buffer, 0, result.Count);
                if (message.Length > MaxMessageBytes)
                {
                    message.SetLength(0);
                    continue;
                }

                if (result.EndOfMessage)
                {
                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        inbox.Enqueue(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                    }

                    message.SetLength(0);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException)
        {
            Plugin.Log.Warning($"PaissaDB connection ended: {ex.GetType().Name}");
        }
        finally
        {
            // Only the current connection may say it has ended.
            if (mine == Volatile.Read(ref generation))
            {
                socketState = 0;
            }
        }
    }

    private void DrainEvents(DateTimeOffset now)
    {
        var stored = plugin.Store.Data.LiveWorlds;
        HashSet<string>? neighbourCentres = null;
        while (inbox.TryDequeue(out var json))
        {
            if (PaissaFeed.Apply(stored, json, WatchedWorldName, now) is { } change)
            {
                if (!change.Sold)
                {
                    pending.Add(change.Plot);
                }

                continue;
            }

            // Every install already receives every world's changes. Counts from other worlds on the same data centres
            // are kept too (running counts during entries, for learning how bidding grows, and final counts during
            // results), so the odds learn from far more plots without asking PaissaDB for anything more.
            if (PaissaFeed.Read(json, id => plugin.Worlds.NameOf((uint)id)) is { Sold: false, Plot: { IsLottery: true, Phase: LottoPhase.Entry or LottoPhase.Results, Entries: not null } plot })
            {
                neighbourCentres ??= plugin.Configuration.WatchedWorlds.Select(plugin.Worlds.DataCenterOf).Where(d => d.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (neighbourCentres.Contains(plugin.Worlds.DataCenterOf(plot.World)))
                {
                    pending.Add(plot);
                }
            }
        }
    }

    // The watched world with this PaissaDB id (the game's world id), or null.
    private string? WatchedWorldName(int id) =>
        plugin.Configuration.WatchedWorlds.FirstOrDefault(name => plugin.Worlds.IdOf(name) == (uint)id);

    private void LoadWorldsAsNeeded(DateTimeOffset now)
    {
        var stored = plugin.Store.Data.LiveWorlds;
        stored.RemoveAll(w => !plugin.Configuration.WatchedWorlds.Contains(w.World, StringComparer.OrdinalIgnoreCase));

        // Back after a long gap: events were missed, so worlds may be loaded again (rarely).
        var gap = disconnectedAt is { } since ? now - since : TimeSpan.Zero;
        disconnectedAt = null;
        var forced = reloadRequested;
        reloadRequested = false;
        attempts = 0;
        if (LastError is not null && LastError.StartsWith("Couldn't stay", StringComparison.Ordinal))
        {
            LastError = null;
        }

        foreach (var name in plugin.Configuration.WatchedWorlds)
        {
            var known = loadedAt.TryGetValue(name, out var at);
            var stale = known && (forced || (gap >= ReloadAfterGap && now - at >= MinReloadSpacing));
            if ((known && !stale) || loading.Contains(name) || plugin.Worlds.IdOf(name) is not { } id)
            {
                continue;
            }

            loading.Add(name);
            loadedAt[name] = now;
            var token = session?.Token ?? CancellationToken.None;
            _ = Task.Run(
                async () =>
                {
                    try
                    {
                        var json = await http.GetStringAsync($"worlds/{id}", token).ConfigureAwait(false);
                        loaded.Enqueue((name, PaissaMapping.ToLive(PaissaJson.ParseWorld(json), DateTimeOffset.UtcNow), null));
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        loaded.Enqueue((name, null, null));
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                    {
                        loaded.Enqueue((name, null, ex is HttpRequestException { StatusCode: { } code }
                            ? $"PaissaDB answered {(int)code} for {name}"
                            : $"Could not load {name} from PaissaDB ({ex.GetType().Name})"));
                    }
                },
                token);
        }
    }

    private void ApplyLoaded(LiveWorld? world, string? error, DateTimeOffset now)
    {
        if (error is not null)
        {
            LastError = error;
            Plugin.Log.Warning(error);
            return;
        }

        if (world is null)
        {
            return;
        }

        var stored = plugin.Store.Data.LiveWorlds;
        var old = stored.FirstOrDefault(w => w.World.Equals(world.World, StringComparison.OrdinalIgnoreCase));
        world.LastViewedAt = old?.LastViewedAt;
        stored.RemoveAll(w => w.World.Equals(world.World, StringComparison.OrdinalIgnoreCase));
        stored.Add(world);

        if (ScheduleCheck.Suggest(world.Plots, plugin.Store.Clock, now) is { } moved && plugin.Store.Clock.Observe(moved.Phase, moved.EndsAt))
        {
            Plugin.Log.Information($"PaissaDB shows the lottery schedule has moved; the current phase now ends {moved.EndsAt:u}.");
            plugin.Store.History.RefreshOutcomes(plugin.Store.Clock, now);
        }

        // A full download shows every lottery plot open on the world this period: the period's housing supply.
        if (SupplyCensus.From(world.World, plugin.Worlds.DataCenterOf(world.World), world.Plots, plugin.Store.Clock, now) is { } census)
        {
            plugin.Store.History.RecordCensus(census);
        }

        pending.AddRange(world.Plots);
        Flush(now);
    }

    // Keeps validated entry counts so projected odds can learn, and saves, so the history survives restarts.
    private void Flush(DateTimeOffset now)
    {
        lastFlush = now;
        var plots = pending.ToList();
        pending.Clear();
        var report = plugin.Store.History.Record(plots, plugin.Store.Clock, now, plugin.Worlds.DataCenterOf);
        LastRecord = report;
        RecordPredictions(report, now);
        plugin.Store.Save();
    }

    // Keeps the projection shown for each plot once per stage of the entry period, so it can be checked later.
    private void RecordPredictions(RecordReport report, DateTimeOffset now)
    {
        var clock = plugin.Store.Clock;
        var current = clock.CycleAt(now);
        if (current.PhaseAt(now) != LotteryPhase.Entry)
        {
            return;
        }

        if (plugin.Store.Projection(now) is not { } projection)
        {
            return; // Still building the first projection: nothing to record yet.
        }

        // Only plots on watched worlds: other worlds' counts train the model but aren't shown, so nothing to check later.
        var watched = plugin.Configuration.WatchedWorlds;
        foreach (var seen in report.Accepted.Where(o => o.Phase == ObservedPhase.Entry && o.CycleStart == current.EntryStartsAt && o.IsUsable
            && watched.Contains(o.World, StringComparer.OrdinalIgnoreCase)))
        {
            var progress = EntryProjection.Progress(current, seen.ObservedAt);
            var traits = new PlotTraits(seen.World, seen.District, seen.Ward, seen.Plot, seen.Size, seen.Personal ?? false, seen.FreeCompany ?? false, seen.Price);
            if (projection.Project(seen.Entries, EntryProjection.Progress(current, now), traits, progress) is not { } projected)
            {
                continue;
            }

            var hoursLeft = (current.ResultsStartAt - now).TotalHours;
            var demand = projection.HistoryOf(traits);
            var popularity = projection.PopularityOf(traits);
            var growth = projection.Growth.At((current.ResultsStartAt - seen.ObservedAt).TotalHours, traits, popularity);
            plugin.Store.History.RecordPrediction(new PredictionRecord
            {
                HoursLeft = Math.Round(hoursLeft, 2),
                Checkpoint = Checkpoints.Bucket(hoursLeft),
                CountAgeHours = Math.Round(Math.Max(0, (now - seen.ObservedAt).TotalHours), 2),
                Size = seen.Size,
                Personal = seen.Personal,
                FreeCompany = seen.FreeCompany,
                Popularity = popularity.ToString(),
                PlotLotteries = demand?.History?.Lotteries ?? 0,
                HistoryConfidence = demand is null ? null : Math.Round(demand.Confidence, 3),
                GrowthEvidence = Math.Round(growth.Evidence.Sum(), 2),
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
}
