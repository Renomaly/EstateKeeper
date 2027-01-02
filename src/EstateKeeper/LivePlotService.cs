using EstateKeeper.Core.Evaluation;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;

namespace EstateKeeper;

/// <summary>
/// Live open-plot data from PaissaDB, the service behind PaissaHouse. Off by default; nothing is ever uploaded.
/// Follows the PaissaDB maintainer's guidance and the PaissaDB website's own client: connect to the websocket,
/// load each watched world once, then apply the plot_open, plot_update and plot_sold events PaissaDB pushes.
/// No polling. Final lottery counts from other worlds on the watched worlds' data centres, which arrive over the
/// same connection anyway, are kept for learning too. Reconnects like the website does (up to 5 quick tries), and once by itself after
/// PaissaDB's daily close; each watched world is then loaded once more, for what was missed (agreed with the maintainer,
/// 2027-01-02; the rules are in <see cref="LiveReconnect"/>). After that, opening EstateKeeper or Reconnect in Settings tries again.
/// </summary>
internal sealed class LivePlotService : IDisposable
{
    private static readonly Uri SocketUri = new("wss://paissadb.zhu.codes/ws");
    private const int MaxMessageBytes = 1 << 20;

    // When to connect again, and which worlds to load again after it. Never while connected: PaissaDB pushes every change.
    private readonly LiveReconnect reconnect = new();

    // Set when the player reconnects by hand (like reloading the PaissaDB website), so the reload doesn't wait.
    private bool reloadRequested;

    // The connection LoadWorldsAsNeeded last saw, to notice a new one.
    private int seenConnection;

    // What LastError says about the connection, cleared once it's back.
    private string? connectionError;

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
    private DateTimeOffset? nextAttempt = DateTimeOffset.MinValue;
    private DateTimeOffset lastFlush = DateTimeOffset.MinValue;
    private DateTimeOffset lastSkipLogged = DateTimeOffset.MinValue;
    private int skippedMessages;
    private bool gaveUp;

    // When This cycle says live data is paused.
    private readonly LivePause pause = new();

    // PaissaDB sends {"type": "ping"} every minute or so; its README says a client that hears no ping for over 120 s
    // should reconnect. A little slack is allowed, then the silent connection is dropped and reconnected like any other
    // unexpected disconnect (sleep, network change).
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(150);

    private long lastMessageTicks;

    // PaissaDB's maintainer allows reconnects and reloads "as long as your app respects the ratelimits". When PaissaDB
    // answers 429 Too Many Requests, nothing is sent until its Retry-After has passed (5 minutes if it gives none).
    private static readonly TimeSpan DefaultBackOff = TimeSpan.FromMinutes(5);
    private long rateLimitedUntilTicks;

    private bool RateLimited(DateTimeOffset now) => now.UtcTicks < Interlocked.Read(ref rateLimitedUntilTicks);

    private DateTimeOffset RateLimitEnds => new(Interlocked.Read(ref rateLimitedUntilTicks), TimeSpan.Zero);

    private void BackOff(TimeSpan? retryAfter)
    {
        var wait = retryAfter is { } r && r > TimeSpan.Zero ? (r < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : r) : DefaultBackOff;
        Interlocked.Exchange(ref rateLimitedUntilTicks, (DateTimeOffset.UtcNow + wait).UtcTicks);
        Plugin.Log.Warning($"PaissaDB asked EstateKeeper to slow down; waiting {wait.TotalMinutes:0} min before sending anything.");
    }

    private static TimeSpan? RetryAfter(string? value) =>
        value is null ? null
            : int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? TimeSpan.FromSeconds(seconds)
            : DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at - DateTimeOffset.UtcNow
            : null;

#if QA_BUILD
    private static int qaFeedOfflineLogged;

#endif
    public LivePlotService(Plugin plugin)
    {
        this.plugin = plugin;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0";
        userAgent = $"EstateKeeper/{version} (+https://github.com/Renomaly/Renomaly-Plugins)";
#if QA_BUILD
        http = QA.SimulatedNetwork.CreateClient(new Uri("https://paissadb.zhu.codes/"));
#else
        http = new HttpClient { BaseAddress = new Uri("https://paissadb.zhu.codes/"), Timeout = TimeSpan.FromSeconds(20) };
#endif
        http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        plugin.Placards.PlacardRead += OnPlacardRead;
    }

    // A placard opened in the game shows the current entry count. PaissaDB only pushes a change after PaissaHouse's
    // submission is processed, and nothing at all when the count is unchanged, so the placard's own count is applied to
    // the local copy straight away (Renomaly, 2026-12-16: a viewed plot didn't update). Nothing is uploaded.
    private void OnPlacardRead(SeenPlacard seen, System.Numerics.Vector2 _)
    {
        // A placard with a count means entries are open, even when PaissaDB still has the plot's phase from before.
        var state = plugin.Store.Clock.StateAt(seen.SeenAt);
        DateTimeOffset? closes = state.Phase == LotteryPhase.Entry ? state.Cycle.ResultsStartAt : null;
        if (PaissaFeed.ApplyPlacard(plugin.Store.Data.LiveWorlds, seen.World, seen.Info, seen.SeenAt, closes) is { } plot)
        {
            pending.Add(plot);
            Plugin.Log.Debug($"Placard count applied: {plot.Label} on {plot.World}, {plot.Entries} entries.");
        }
    }

    /// <summary>Gets the last error, or null while all is well.</summary>
    public string? LastError { get; private set; }

    /// <summary>Gets a value indicating whether it is connecting or loading a world.</summary>
    public bool IsFetching => socketState == 1 || loading.Count > 0;

    /// <summary>Gets a value indicating whether the websocket is connected.</summary>
    public bool IsConnected => socketState == 2;

    /// <summary>Gets when live data stopped, for the notice on This cycle, or null when it is running or about to be.</summary>
    public DateTimeOffset? PausedSince(DateTimeOffset now) =>
        plugin.Configuration.LivePlotData && plugin.Configuration.WatchedWorlds.Count > 0 && !IsConnected ? pause.Since(now) : null;

    /// <summary>
    /// Gets a value indicating whether the notice's Reconnect button would do anything: only once reconnecting by
    /// itself has stopped. Until then a try is under way or due.
    /// </summary>
    public bool CanReconnect => gaveUp && socketState == 0;

    /// <summary>Gets a value indicating whether PaissaDB asked for a pause, so the next try has to wait.</summary>
    public bool MustWait(DateTimeOffset now) => RateLimited(now);

    /// <summary>Gets how the connection stands, in the words every page has for it.</summary>
    public StatusText Status => socketState switch
    {
        2 => new("Connected", Tone.Good),
        1 => new("Connecting", Tone.Plain),
        _ => new("Not connected", Tone.Attention),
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

        reconnect.Reset();
        gaveUp = false;
        nextAttempt = RateLimited(now) ? RateLimitEnds : now;

        // Like reloading the PaissaDB website: the plot lists are downloaded again, since changes were missed.
        reloadRequested = true;
    }

    /// <summary>
    /// Called when the player opens EstateKeeper. After PaissaDB closed the connection or reconnecting gave up, this
    /// reconnects, the way reopening the PaissaDB website does.
    /// </summary>
    public void Resume(DateTimeOffset now)
    {
        if (gaveUp)
        {
            pause.Opened(now);
            RefreshNow(now);
        }
    }

#if DEV_BUILD
    /// <summary>
    /// "/estatedev dailyclose": ends the connection as if PaissaDB had just closed it after 24 hours, so what follows can be
    /// checked without waiting a day. It costs PaissaDB one connection and one load of each watched world, like Reconnect.
    /// </summary>
    /// <returns>What to say in chat.</returns>
    public string TestDailyClose(DateTimeOffset now)
    {
        if (socketState != 2 || session is null)
        {
            return "PaissaDB isn't connected, so there's nothing to close.";
        }

        reconnect.Connected(now - TimeSpan.FromHours(24));
        closedCleanly = true;
        session.Cancel();
        return "Closed the PaissaDB connection as its daily close does. It reconnects by itself within a minute.";
    }
#endif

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
            if (result.Error is { } failed && failed.StartsWith("PaissaDB answered 429", StringComparison.Ordinal))
            {
                // Rate limited: load this world again once the wait is over.
                loadedAt.Remove(result.Name);
            }
            else if (result.World is null)
            {
                // The download failed or was cut off (a reconnect cancels it): try this world again shortly, gently,
                // instead of leaving it "waiting for PaissaDB" for the rest of the session.
                loadedAt.Remove(result.Name);
                var tries = failedLoads.GetValueOrDefault(result.Name) + 1;
                failedLoads[result.Name] = tries;
                retryLoadAt[result.Name] = now + TimeSpan.FromSeconds(Math.Min(300, 15 * tries));
                Plugin.Log.Information($"Loading {result.Name} from PaissaDB didn't finish{(result.Error is { } e ? $" ({e})" : string.Empty)}; trying again.");
            }
            else
            {
                failedLoads.Remove(result.Name);
                retryLoadAt.Remove(result.Name);
            }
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

            // The history has a save of its own, and counts are downloaded anew after a crash. Saving each time was a save
            // every two minutes for as long as entries came in.
            plugin.Store.SaveRoutinely(now);
        }
    }

    public void Dispose()
    {
        plugin.Placards.PlacardRead -= OnPlacardRead;
        if (pending.Count > 0)
        {
            Flush(DateTimeOffset.UtcNow);
            plugin.Store.Save();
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
        pause.Connected();

        // Turning live data back on connects straight away.
        reconnect.Reset();
        gaveUp = false;
        nextAttempt = DateTimeOffset.MinValue;
    }

    // Tries again when LiveReconnect says so, or stops until the player comes back.
    private void OnDisconnected(DateTimeOffset now)
    {
        if (session is not null)
        {
            // The connection just ended.
            session.Dispose();
            session = null;
            pause.Lost(now);
            nextAttempt = reconnect.Ended(now, closedCleanly, RateLimited(now) ? RateLimitEnds : null, Random.Shared.NextDouble());
            if (nextAttempt is not { } next)
            {
                gaveUp = true;
                pause.Stopped();
                LastError = connectionError = closedCleanly
                    ? "PaissaDB closed the connection. Open EstateKeeper again or press Reconnect to reconnect."
                    : "Couldn't stay connected to PaissaDB. Press Reconnect to try again.";
                return;
            }

            if (closedCleanly)
            {
                Plugin.Log.Information($"PaissaDB closed the connection, as it does once a day; reconnecting in {(next - now).TotalSeconds:0} s.");
            }

            if (RateLimited(now))
            {
                // Told to slow down: one try once the wait is over.
                LastError = connectionError = "PaissaDB asked EstateKeeper to slow down. It will reconnect after a short wait.";
            }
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
        using var socket = new ClientWebSocket();
        try
        {
            socket.Options.CollectHttpResponseDetails = true;
            socket.Options.SetRequestHeader("User-Agent", userAgent);
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
#if QA_BUILD
            throw new WebSocketException(QA.SimulatedNetwork.FeedOffline);
#endif
#pragma warning disable CS0162 // Unreachable in QA builds only.
            await socket.ConnectAsync(SocketUri, token).ConfigureAwait(false);
#pragma warning restore CS0162
            if (mine == Volatile.Read(ref generation))
            {
                Interlocked.Exchange(ref lastMessageTicks, DateTimeOffset.UtcNow.UtcTicks);
                socketState = 2;
            }

            var buffer = new byte[16 * 1024];
            using var message = new MemoryStream();
            var skipping = false;
            while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
                Interlocked.Exchange(ref lastMessageTicks, DateTimeOffset.UtcNow.UtcTicks);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    // 1012 means the server is restarting: reconnect. After any other clean close, LiveReconnect tells
                    // PaissaDB's daily close of anonymous connections (one reconnect) from one on purpose (stop until the
                    // player opens EstateKeeper or presses Reconnect).
                    closedCleanly = result.CloseStatus is { } status && status != (WebSocketCloseStatus)1012;
                    break;
                }

                // A message too big to be a plot change is dropped whole: the rest of it isn't read as a message of its own.
                if (!skipping)
                {
                    message.Write(buffer, 0, result.Count);
                    if (message.Length > MaxMessageBytes)
                    {
                        message.SetLength(0);
                        skipping = true;
                    }
                }

                if (result.EndOfMessage)
                {
                    if (skipping)
                    {
                        skipping = false;
                    }
                    else if (result.MessageType == WebSocketMessageType.Text)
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
            if (socket.HttpStatusCode == HttpStatusCode.TooManyRequests)
            {
                string? retry = null;
                if (socket.HttpResponseHeaders?.TryGetValue("Retry-After", out var values) == true)
                {
                    retry = values.FirstOrDefault();
                }

                BackOff(RetryAfter(retry));
            }

#if QA_BUILD
            // The QA build never connects (see RunSocket); say so plainly, once, instead of a reconnect warning every few seconds.
            if (Interlocked.Exchange(ref qaFeedOfflineLogged, 1) == 0)
            {
                Plugin.Log.Information($"PaissaDB live feed: {QA.SimulatedNetwork.FeedOffline}");
            }
#else
            Plugin.Log.Warning($"PaissaDB connection ended: {ex.GetType().Name}");
#endif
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
            try
            {
                Drain(json);
            }
            catch (Exception ex)
            {
                // One message PaissaDB sent that can't be used never stops the ones after it, or the game's frame.
                skippedMessages++;
                if (now - lastSkipLogged >= TimeSpan.FromMinutes(1))
                {
                    Plugin.Log.Warning($"Skipped {skippedMessages} PaissaDB message(s) that couldn't be used ({ex.GetType().Name}).");
                    lastSkipLogged = now;
                    skippedMessages = 0;
                }
            }
        }

        void Drain(string json)
        {
            if (PaissaFeed.Apply(stored, json, WatchedWorldName, now) is { } change)
            {
                if (!change.Sold)
                {
                    pending.Add(change.Plot);
                }

                return;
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

    // Worlds whose download failed, how many times, and when to try again.
    private readonly Dictionary<string, int> failedLoads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> retryLoadAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> unknownWorlds = new(StringComparer.OrdinalIgnoreCase);

    private void LoadWorldsAsNeeded(DateTimeOffset now)
    {
        var stored = plugin.Store.Data.LiveWorlds;
        stored.RemoveAll(w => !plugin.Configuration.WatchedWorlds.Contains(w.World, StringComparer.OrdinalIgnoreCase));

        // Each world is loaded once, then kept up to date by events. After a reconnect, whatever changed in between was
        // missed, so each world loaded before is loaded once more.
        var connection = Volatile.Read(ref generation);
        if (connection != seenConnection)
        {
            seenConnection = connection;
            pause.Connected();
            reconnect.Connected(now);
            reconnect.OweReload(loadedAt.Keys, reloadRequested);
            reloadRequested = false;
            if (connectionError is not null && LastError == connectionError)
            {
                LastError = null;
            }

            connectionError = null;
            Plugin.Log.Information(loadedAt.Count > 0 ? "PaissaDB connected again; each watched world is loaded once more." : "PaissaDB connected.");
        }

        foreach (var name in plugin.Configuration.WatchedWorlds)
        {
            if (RateLimited(now))
            {
                // Waiting out a 429: worlds load (or reload) once the wait is over.
                break;
            }

            var again = loadedAt.TryGetValue(name, out var before);
            if ((again && !reconnect.ReloadDue(name, before, now)) || loading.Contains(name) || (retryLoadAt.TryGetValue(name, out var retry) && now < retry))
            {
                continue;
            }

            if (plugin.Worlds.IdOf(name) is not { } id)
            {
                if (unknownWorlds.Add(name))
                {
                    Plugin.Log.Warning($"Can't load {name} from PaissaDB: the game doesn't list a world by that name.");
                }

                continue;
            }

            loading.Add(name);
            loadedAt[name] = now;
            reconnect.Loading(name);
            Plugin.Log.Information($"Loading {name} from PaissaDB{(again ? " again, for what changed while disconnected" : string.Empty)}.");
            var token = session?.Token ?? CancellationToken.None;
            _ = Task.Run(
                async () =>
                {
                    try
                    {
                        using var response = await http.GetAsync($"worlds/{id}", token).ConfigureAwait(false);
                        if (response.StatusCode == HttpStatusCode.TooManyRequests)
                        {
                            BackOff(response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow));
                        }

                        response.EnsureSuccessStatusCode();
                        var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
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
                    catch (Exception ex)
                    {
                        // Anything else (an unexpected answer) must still end the load, or the world waits forever.
                        Plugin.Log.Warning(ex, $"Loading {name} from PaissaDB failed.");
                        loaded.Enqueue((name, null, $"Could not read {name} from PaissaDB ({ex.GetType().Name})"));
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
        PaissaFeed.KeepNewer(world, old);
        stored.RemoveAll(w => w.World.Equals(world.World, StringComparison.OrdinalIgnoreCase));
        stored.Add(world);
        if (socketState == 2 && failedLoads.Count == 0)
        {
            // Nothing is wrong any more, so an earlier failed load isn't named either.
            LastError = null;
        }

        if (ScheduleCheck.Suggest(world.Plots, plugin.Store.Clock, now) is { } moved && plugin.Store.ObserveSchedule(moved.Phase, moved.EndsAt, now))
        {
            Plugin.Log.Information($"PaissaDB shows the lottery schedule has moved; the current phase now ends {moved.EndsAt:u}.");
        }

        // A full download shows every lottery plot open on the world this period: the period's housing supply.
        if (SupplyCensus.From(world.World, plugin.Worlds.DataCenterOf(world.World), world.Plots, plugin.Store.Clock, now) is { } census)
        {
            plugin.Store.History.RecordCensus(census);
        }

        pending.AddRange(world.Plots);
        Flush(now);
        plugin.Store.Save();
    }

    // Keeps validated entry counts so projected odds can learn. Whoever calls this saves.
    private void Flush(DateTimeOffset now)
    {
        lastFlush = now;
        var plots = pending.ToList();
        pending.Clear();
        var report = plugin.Store.History.Record(plots, plugin.Store.Clock, now, plugin.Worlds.DataCenterOf);
        LastRecord = report;
        RecordPredictions(report, now);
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
