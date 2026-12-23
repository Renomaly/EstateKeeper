using System.Net.WebSockets;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>
/// Universalis' live feed (Renomaly approved it for Phase 2, 2026-12-14). While a Decorate project is on screen or a
/// shopping run is going, it subscribes to listings/add and listings/remove for those items only, and updates
/// <see cref="PriceService.Book"/> when a listing sells or a new one appears. Messages carry seller and retainer names;
/// they are dropped when read and never stored or logged. It only knows what other players upload, so the run still
/// checks the market board itself.
/// </summary>
internal sealed class UniversalisLive : IDisposable
{
    private const int MaxRetries = 5;
    private static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(30);

    private readonly Plugin plugin;

    // Set once the plugin unloads: a retry already waiting must not reconnect after that.
    private volatile bool disposed;
    private readonly PriceService prices;
    private readonly HashSet<uint> wanted = [];
    private readonly HashSet<uint> subscribed = [];
    private readonly SemaphoreSlim sendLock = new(1, 1);
    private ClientWebSocket? socket;
    private CancellationTokenSource? stop;
    private DateTimeOffset lastWanted = DateTimeOffset.MinValue;
    private int failures;
#if QA_BUILD
    private static int qaFeedOfflineLogged;
#endif
    private bool connecting;
    private Dictionary<uint, string> worldNames = [];
    private int receivedSinceLog;
    private int appliedSinceLog;
    private DateTimeOffset lastSummary = DateTimeOffset.UtcNow;

    public UniversalisLive(Plugin plugin, PriceService prices)
    {
        this.plugin = plugin;
        this.prices = prices;
    }

    /// <summary>Gets a value indicating whether the feed is connected.</summary>
    public bool Connected => socket?.State == WebSocketState.Open;

    /// <summary>Gets how many items the feed is subscribed to.</summary>
    public int Watching => subscribed.Count;

    /// <summary>Gets how many feed messages arrived and how many changed a price since the plugin started.</summary>
    public (int Received, int Applied) Totals { get; private set; }

    /// <summary>Gets one line on the feed's state, for /estate pricecheck.</summary>
    public string Describe() =>
        !plugin.Configuration.UniversalisLiveFeed ? "live feed off"
        : Connected ? $"live feed connected, watching {Watching} items, {Totals.Received} messages, {Totals.Applied} price changes since start"
        : $"live feed not connected (connects while a Decorate project is open; {failures} failed tries), {Totals.Received} messages, {Totals.Applied} price changes since start";

    /// <summary>
    /// Says which items are on screen or in a run. Call every frame they are shown; with nothing asked for 30
    /// seconds the feed closes. Framework thread only.
    /// </summary>
    public void Want(IEnumerable<uint> itemIds)
    {
        if (!plugin.Configuration.UniversalisLiveFeed)
        {
            return;
        }

        lastWanted = DateTimeOffset.UtcNow;
        var before = wanted.Count;
        foreach (var id in itemIds)
        {
            if (id != 0 && prices.Book.Market(id, Scope(id)) is not null)
            {
                wanted.Add(id);
            }
        }

        if (wanted.Count != before)
        {
            Refresh();
        }
    }

    /// <summary>Connects, subscribes or closes to match what is wanted. Framework thread only.</summary>
    public void Refresh()
    {
        if (disposed)
        {
            return;
        }

        if (!plugin.Configuration.UniversalisLiveFeed || DateTimeOffset.UtcNow - lastWanted > IdleAfter)
        {
            wanted.Clear();
        }

        if (wanted.Count == 0)
        {
            Close();
            return;
        }

        if (socket is null && !connecting && failures < MaxRetries)
        {
            worldNames = plugin.Worlds.Worlds.ToDictionary(w => w.Id, w => w.Name);
            Connect();
            return;
        }

        if (Connected)
        {
            var add = wanted.Except(subscribed).ToList();
            var drop = subscribed.Except(wanted).ToList();
            subscribed.UnionWith(add);
            subscribed.ExceptWith(drop);
            _ = Task.Run(() => Subscribe(add, drop));
        }
    }

    /// <summary>Called from the framework update about once a second, to close the feed when nothing is shown.</summary>
    public void Tick()
    {
        if ((socket is not null || wanted.Count > 0) && DateTimeOffset.UtcNow - lastWanted > IdleAfter)
        {
            Refresh();
        }

        // A summary a minute while messages arrive, so the log shows the feed working without a line per listing.
        if (DateTimeOffset.UtcNow - lastSummary >= TimeSpan.FromMinutes(1))
        {
            if (receivedSinceLog > 0)
            {
                Plugin.Log.Information($"[universalis] live feed: {receivedSinceLog} messages, {appliedSinceLog} price changes in the last minute, watching {Watching} items");
            }

            receivedSinceLog = 0;
            appliedSinceLog = 0;
            lastSummary = DateTimeOffset.UtcNow;
        }
    }

    public void Dispose()
    {
        disposed = true;
        Close();
        sendLock.Dispose();
    }

    private void Connect()
    {
        connecting = true;
        var cancel = new CancellationTokenSource();
        stop = cancel;
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("User-Agent", $"EstateKeeper/{typeof(UniversalisLive).Assembly.GetName().Version}");
        _ = Task.Run(async () =>
        {
            try
            {
#if QA_BUILD
                throw new WebSocketException(QA.SimulatedNetwork.FeedOffline);
#endif
#pragma warning disable CS0162 // Unreachable in QA builds only.
                await ws.ConnectAsync(new Uri(UniversalisFeed.Address), cancel.Token).ConfigureAwait(false);
#pragma warning restore CS0162
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    socket = ws;
                    connecting = false;
                    failures = 0;
                    subscribed.Clear();
                    Plugin.Log.Information($"[universalis] live feed connected, {wanted.Count} items wanted");
                    Refresh();
                }).ConfigureAwait(false);
                await Receive(ws, cancel.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException)
            {
#if QA_BUILD
                // The QA build never connects (see above); say so plainly, once, instead of a closed line per retry.
                if (Interlocked.Exchange(ref qaFeedOfflineLogged, 1) == 0)
                {
                    Plugin.Log.Information($"[universalis] live feed: {QA.SimulatedNetwork.FeedOffline}");
                }
#else
                Plugin.Log.Information($"[universalis] live feed closed: {ex.GetType().Name}");
#endif
            }
            finally
            {
                ws.Dispose();
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    if (socket == ws || socket is null)
                    {
                        socket = null;
                        subscribed.Clear();
                    }

                    connecting = false;
                    if (!cancel.IsCancellationRequested)
                    {
                        // Dropped, not closed by us: try again a few times with a growing pause, then stop.
                        failures++;
                        if (failures < MaxRetries && !disposed)
                        {
                            _ = Task.Delay(TimeSpan.FromSeconds(failures * 5)).ContinueWith(
                                _ =>
                                {
                                    if (!disposed)
                                    {
                                        Plugin.Framework.RunOnFrameworkThread(Refresh);
                                    }
                                },
                                TaskScheduler.Default);
                        }
                    }
                }).ConfigureAwait(false);
            }
        });
    }

    private async Task Subscribe(List<uint> add, List<uint> drop)
    {
        foreach (var id in add)
        {
            await Send(UniversalisFeed.Subscription("listings/add", id)).ConfigureAwait(false);
            await Send(UniversalisFeed.Subscription("listings/remove", id)).ConfigureAwait(false);
        }

        foreach (var id in drop)
        {
            await Send(UniversalisFeed.Subscription("listings/add", id, subscribe: false)).ConfigureAwait(false);
            await Send(UniversalisFeed.Subscription("listings/remove", id, subscribe: false)).ConfigureAwait(false);
        }
    }

    private async Task Send(byte[] message)
    {
        var ws = socket;
        if (ws?.State != WebSocketState.Open)
        {
            return;
        }

        await sendLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await ws.SendAsync(message, WebSocketMessageType.Binary, true, stop?.Token ?? CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            Plugin.Log.Debug($"[universalis] send failed: {ex.GetType().Name}");
        }
        finally
        {
            sendLock.Release();
        }
    }

    private async Task Receive(ClientWebSocket ws, CancellationToken cancel)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (ws.State == WebSocketState.Open && !cancel.IsCancellationRequested)
        {
            var result = await ws.ReceiveAsync(buffer, cancel).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage)
            {
                continue;
            }

            var bytes = message.ToArray();
            message.SetLength(0);
            var names = worldNames;
            if (UniversalisFeed.Parse(bytes, id => names.GetValueOrDefault(id)) is { } feed)
            {
                await Plugin.Framework.RunOnFrameworkThread(() => Apply(feed)).ConfigureAwait(false);
            }
        }
    }

    private void Apply(FeedMessage feed)
    {
        receivedSinceLog++;
        Totals = (Totals.Received + 1, Totals.Applied);
        if (!wanted.Contains(feed.ItemId) || !worldNames.TryGetValue(feed.WorldId, out var world))
        {
            return;
        }

        var scope = Scope(feed.ItemId);
        // Only worlds in the region the prices came from: the feed also carries other regions' uploads.
        if (plugin.Worlds.RegionOf(world) is not { } region || !region.Equals(scope, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;

        // A new listing joins only the cached scopes its world belongs to: the world, its data centre, its region.
        var centre = plugin.Worlds.DataCenterOf(world);
        bool Covers(string cached) => cached.Equals(world, StringComparison.OrdinalIgnoreCase)
            || (centre.Length > 0 && cached.Equals(centre, StringComparison.OrdinalIgnoreCase))
            || cached.Replace(' ', '-').Equals(region, StringComparison.OrdinalIgnoreCase);
        var changed = feed.Event switch
        {
            "listings/add" => prices.Book.ApplyLive(feed.ItemId, world, feed.Listings, new HashSet<string>(), now, Covers),
            "listings/remove" => prices.Book.ApplyLive(feed.ItemId, world, null, feed.Listings.Select(l => l.ListingId).Where(id => id.Length > 0).ToHashSet(), now, Covers),
            _ => false,
        };

        if (changed)
        {
            appliedSinceLog++;
            Totals = (Totals.Received, Totals.Applied + 1);
        }

        if (changed && prices.SaveRegionPrice(feed.ItemId, scope))
        {
            // A live price can show a frame late: rebuilding every line at once here stuttered the open tab.
            plugin.Plans.Refresh();
            plugin.Store.Save();
        }
    }

    // The region the item's prices were fetched in.
    private string Scope(uint itemId) =>
        plugin.Store.Data.Wishlist.FirstOrDefault(w => w.ItemId == itemId && w.PriceDataCentre is { Length: > 0 })?.PriceWorld is { } world
        && plugin.Worlds.RegionOf(world) is { } region
            ? region
            : string.Empty;

    private void Close()
    {
        stop?.Cancel();
        stop?.Dispose();
        stop = null;
        var ws = socket;
        socket = null;
        subscribed.Clear();
        failures = 0;
        if (ws is { State: WebSocketState.Open })
        {
            _ = ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ContinueWith(_ => ws.Dispose(), TaskScheduler.Default);
        }
    }
}
