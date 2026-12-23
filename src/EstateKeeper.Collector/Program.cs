// EstateKeeper collector: keeps one websocket connection to PaissaDB and writes every lottery entry count it hears,
// with PaissaDB's scan time, plus when lottery plots are claimed (sold), to one CSV file per UTC day. A daily job (collector/push-data.sh) uploads finished days.
//
// Approved by PaissaDB's maintainer (one connection, reconnecting after the daily close, as long as rate limits are
// respected). It sends nothing but the websocket connection and one GET /worlds for world names at start.
//
// Usage: EstateKeeper.Collector [data folder]
//        EstateKeeper.Collector bundle <counts folder> <output folder>   (CI: builds the files shipped with the plugin)
using System.IO.Compression;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using EstateKeeper.Core.Collector;
using EstateKeeper.Core.Live;

if (args.Length > 0 && args[0] == "bundle")
{
    return Bundle(args);
}

var dataDir = Path.GetFullPath(args.Length > 0 ? args[0] : "data");
Directory.CreateDirectory(dataDir);

var version = typeof(CountRecord).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
var userAgent = $"EstateKeeper-Collector/{version} (+https://github.com/Renomaly/EstateKeeper)";
var socketUri = new Uri("wss://paissadb.zhu.codes/ws");

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.Cancel();

using var http = new HttpClient { BaseAddress = new Uri("https://paissadb.zhu.codes/"), Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);

var names = new WorldNames(Path.Combine(dataDir, "worlds.json"));
await names.LoadAsync(http, stop.Token).ConfigureAwait(false);
using var writer = new DailyWriter(dataDir);
var status = new CollectorStatus(Path.Combine(dataDir, "status.json"), version);

Log($"Collector {version} started; writing to {dataDir}");
var failures = 0;
while (!stop.IsCancellationRequested)
{
    var started = DateTimeOffset.UtcNow;
    var (end, retryAfter, received) = await RunConnection(stop.Token).ConfigureAwait(false);
    if (stop.IsCancellationRequested)
    {
        break;
    }

    status.Disconnected(DateTimeOffset.UtcNow);
    failures = end == ConnectionEnd.Planned || DateTimeOffset.UtcNow - started >= ReconnectPolicy.HealthyAfter ? 1 : failures + 1;
    var wait = ReconnectPolicy.Delay(end, failures, retryAfter, Random.Shared.NextDouble());
    Log($"Connection ended ({end}) after {(DateTimeOffset.UtcNow - started).TotalMinutes:0} min and {received} counts; reconnecting in {wait.TotalSeconds:0} s");

    // World names that were missing at start are fetched again at most once an hour, never in a rate-limit wait.
    if (end != ConnectionEnd.RateLimited)
    {
        await names.RefreshIfMissingAsync(http, stop.Token).ConfigureAwait(false);
    }

    try
    {
        await Task.Delay(wait, stop.Token).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
        break;
    }
}

writer.Flush();
status.Disconnected(DateTimeOffset.UtcNow);
status.Save(DateTimeOffset.UtcNow);
Log("Collector stopped");
return 0;

async Task<(ConnectionEnd End, TimeSpan? RetryAfter, int Received)> RunConnection(CancellationToken token)
{
    using var socket = new ClientWebSocket();
    socket.Options.CollectHttpResponseDetails = true;
    socket.Options.SetRequestHeader("User-Agent", userAgent);
    socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
    using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
    var lastMessage = DateTimeOffset.UtcNow;
    var silent = false;
    var planned = false;
    var renewAt = DateTimeOffset.MaxValue;
    var received = 0;

    // PaissaDB pings about once a minute; its README says to reconnect after more than 120 s without one.
    using var watchdog = new Timer(
        _ =>
        {
            var now = DateTimeOffset.UtcNow;
            status.Tick(now, lastMessage);
            if (now - lastMessage > TimeSpan.FromSeconds(150) && !connection.IsCancellationRequested)
            {
                silent = true;
                connection.Cancel();
            }
            else if (now >= renewAt && !connection.IsCancellationRequested)
            {
                // Our own daily reconnect, so PaissaDB's 24-hour close never lands near a lottery close.
                planned = true;
                connection.Cancel();
            }
        },
        null,
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(15));

    try
    {
        await socket.ConnectAsync(socketUri, connection.Token).ConfigureAwait(false);
        lastMessage = DateTimeOffset.UtcNow;
        renewAt = ReconnectPolicy.PlannedReconnect(lastMessage);
        status.Connected(lastMessage);
        Log($"Connected to PaissaDB; will reconnect at {renewAt:u}");

        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        var skipping = false;
        while (socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, connection.Token).ConfigureAwait(false);
            lastMessage = DateTimeOffset.UtcNow;
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return (result.CloseStatus == (WebSocketCloseStatus)1012 ? ConnectionEnd.Restarting : ConnectionEnd.Closed, null, received);
            }

            // A message too big to be a plot change is dropped whole: the rest of it isn't read as a message of its own.
            if (!skipping)
            {
                message.Write(buffer, 0, result.Count);
                if (message.Length > 1 << 20)
                {
                    message.SetLength(0);
                    skipping = true;
                }
            }

            if (!result.EndOfMessage)
            {
                continue;
            }

            if (skipping)
            {
                skipping = false;
                Log("Skipped a PaissaDB message over 1 MB.");
                continue;
            }

            if (result.MessageType == WebSocketMessageType.Text && Record(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)))
            {
                received++;
                status.Counted(DateTimeOffset.UtcNow);
            }

            message.SetLength(0);
        }

        return (ConnectionEnd.Closed, null, received);
    }
    catch (OperationCanceledException) when (!token.IsCancellationRequested)
    {
        if (planned)
        {
            try
            {
                using var bye = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "daily reconnect", bye.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or InvalidOperationException)
            {
                // The socket is dropped either way.
            }

            return (ConnectionEnd.Planned, null, received);
        }

        return (silent ? ConnectionEnd.Silent : ConnectionEnd.Failed, null, received);
    }
    catch (OperationCanceledException)
    {
        return (ConnectionEnd.Closed, null, received);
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

            return (ConnectionEnd.RateLimited, RetryAfter(retry), received);
        }

        Log($"Connection error: {ex.GetType().Name}: {ex.Message}");
        return (ConnectionEnd.Failed, null, received);
    }
}

bool Record(string json)
{
    CountRecord? record;
    try
    {
        var (type, plot) = PaissaJson.ParseMessage(json);
        record = plot is null ? null : CountRecord.From(type, plot, names.NameOf(plot.WorldId), DateTimeOffset.UtcNow);
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        // One message that can't be read never ends the connection or the process. Writing stays outside: a full disk
        // must still end the connection.
        Log($"Skipped a message PaissaDB sent that couldn't be read: {ex.GetType().Name}: {ex.Message}");
        return false;
    }

    if (record is null)
    {
        return false;
    }

    writer.Write(record);
    return true;
}

// Reads every collector file under a folder (.csv or .csv.gz) and writes the two files the plugin ships with:
// the growth counts (CountBundle) and the final counts (HistoryBundle), both limited to their own time windows.
static int Bundle(string[] args)
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("Usage: EstateKeeper.Collector bundle <counts folder> <output folder>");
        return 2;
    }

    var now = DateTimeOffset.UtcNow;
    var files = Directory.EnumerateFiles(args[1], "counts-*.csv*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
    var records = new List<CountRecord>();
    foreach (var file in files)
    {
        using var stream = File.OpenRead(file);
        using var input = file.EndsWith(".gz", StringComparison.Ordinal) ? new GZipStream(stream, CompressionMode.Decompress) : (Stream)stream;
        using var reader = new StreamReader(input, Encoding.UTF8);
        records.AddRange(CountBundle.ReadCollectorCsv(reader));
    }

    var clock = new EstateKeeper.Core.Lottery.LotteryClock();
    var data = CountBundle.Build(records, clock, now);
    var finals = EstateKeeper.Core.History.HistoryBundle.Recent(CountBundle.Finals(CountBundle.Build(records, clock, now, now.AddYears(-EstateKeeper.Core.History.HistoryBundle.YearsKept))), now).ToList();
    Directory.CreateDirectory(args[2]);
    using (var output = File.Create(Path.Combine(args[2], CountBundle.FileName)))
    {
        CountBundle.Write(output, data);
    }

    using (var output = File.Create(Path.Combine(args[2], EstateKeeper.Core.History.HistoryBundle.FileName)))
    {
        EstateKeeper.Core.History.HistoryBundle.Write(output, finals);
    }

    Console.WriteLine($"Read {records.Count} lines from {files.Count} files: shipping {data.Observations.Count} counts, {data.Claims.Count} claims and {finals.Count} final counts.");
    return 0;
}

static TimeSpan? RetryAfter(string? value) =>
    value is null ? null
        : int.TryParse(value, out var seconds) ? TimeSpan.FromSeconds(seconds)
        : DateTimeOffset.TryParse(value, out var at) ? at - DateTimeOffset.UtcNow
        : null;

static void Log(string text) => Console.WriteLine($"{DateTimeOffset.UtcNow:u} {text}");

/// <summary>World names by PaissaDB id, from <c>GET /worlds</c>, cached on disk so a restart needs no request.</summary>
internal sealed class WorldNames(string cachePath)
{
    private Dictionary<int, string> names = new();
    private DateTimeOffset lastTry = DateTimeOffset.MinValue;
    private bool missing;

    public string NameOf(int id)
    {
        if (names.TryGetValue(id, out var name))
        {
            return name;
        }

        missing = true;
        return $"#{id}";
    }

    public async Task LoadAsync(HttpClient http, CancellationToken token)
    {
        if (File.Exists(cachePath))
        {
            try
            {
                names = Parse(await File.ReadAllTextAsync(cachePath, token).ConfigureAwait(false));
            }
            catch (JsonException)
            {
                names = new();
            }
        }

        if (names.Count == 0)
        {
            await FetchAsync(http, token).ConfigureAwait(false);
        }
    }

    public async Task RefreshIfMissingAsync(HttpClient http, CancellationToken token)
    {
        if (missing && DateTimeOffset.UtcNow - lastTry > TimeSpan.FromHours(1))
        {
            await FetchAsync(http, token).ConfigureAwait(false);
        }
    }

    private async Task FetchAsync(HttpClient http, CancellationToken token)
    {
        lastTry = DateTimeOffset.UtcNow;
        try
        {
            using var response = await http.GetAsync("worlds", token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Console.WriteLine($"{DateTimeOffset.UtcNow:u} World list request answered {(int)response.StatusCode}; using world ids for now");
                return;
            }

            var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            var fetched = Parse(json);
            if (fetched.Count > 0)
            {
                names = fetched;
                missing = false;
                await File.WriteAllTextAsync(cachePath, json, token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            Console.WriteLine($"{DateTimeOffset.UtcNow:u} Couldn't load the world list ({ex.GetType().Name}); using world ids for now");
        }
    }

    private static Dictionary<int, string> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var result = new Dictionary<int, string>();
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var world in document.RootElement.EnumerateArray())
        {
            if (world.TryGetProperty("id", out var id) && id.TryGetInt32(out var number)
                && world.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } text)
            {
                result[number] = text;
            }
        }

        return result;
    }
}

/// <summary>Appends records to one CSV file per UTC day, writing the header to each new file. Every line is flushed.</summary>
internal sealed class DailyWriter(string folder) : IDisposable
{
    private StreamWriter? current;
    private string? currentName;

    public void Write(CountRecord record)
    {
        if (record.FileName != currentName)
        {
            current?.Dispose();
            var path = Path.Combine(folder, record.FileName);
            SetAsideOldFormat(path);
            var isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
            current = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            currentName = record.FileName;
            if (isNew)
            {
                current.WriteLine(CountRecord.Header);
            }
        }

        current!.WriteLine(record.ToCsv());
    }

    public void Flush() => current?.Flush();

    // A file started by an older collector has a different header; it is renamed (counts-DATE-old.csv, uploaded like
    // any finished day) so one file never mixes two formats.
    private static void SetAsideOldFormat(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
        {
            return;
        }

        string? header;
        using (var reader = new StreamReader(path))
        {
            header = reader.ReadLine();
        }

        if (header != CountRecord.Header)
        {
            var aside = Path.ChangeExtension(path, null) + "-old.csv";
            for (var n = 2; File.Exists(aside); n++)
            {
                aside = Path.ChangeExtension(path, null) + $"-old{n}.csv";
            }

            File.Move(path, aside);
        }
    }

    public void Dispose() => current?.Dispose();
}

/// <summary>
/// A small health file (status.json) the daily upload carries to the data repo, so a check there can tell when the
/// collector stops hearing PaissaDB: when it last heard anything, when it last saved a count, and per UTC day how many
/// counts it saved, how often it connected and how long it was connected. Written every five minutes.
/// </summary>
internal sealed class CollectorStatus(string path, string version)
{
    private readonly object gate = new();
    private readonly SortedDictionary<string, DayStats> days = new(StringComparer.Ordinal);
    private DateTimeOffset? connectedSince;
    private DateTimeOffset lastMessage;
    private DateTimeOffset? lastCount;
    private DateTimeOffset lastSaved = DateTimeOffset.MinValue;
    private DateTimeOffset accountedTo;

    public void Connected(DateTimeOffset now)
    {
        lock (gate)
        {
            connectedSince = now;
            accountedTo = now;
            lastMessage = now;
            Day(now).Connections++;
        }

        Save(now);
    }

    public void Disconnected(DateTimeOffset now)
    {
        lock (gate)
        {
            Account(now);
            connectedSince = null;
        }
    }

    public void Counted(DateTimeOffset now)
    {
        lock (gate)
        {
            lastCount = now;
            Day(now).Counts++;
        }
    }

    public void Tick(DateTimeOffset now, DateTimeOffset heard)
    {
        lock (gate)
        {
            lastMessage = heard;
            Account(now);
        }

        if (now - lastSaved >= TimeSpan.FromMinutes(5))
        {
            Save(now);
        }
    }

    public void Save(DateTimeOffset now)
    {
        string json;
        lock (gate)
        {
            lastSaved = now;
            while (days.Count > 7)
            {
                days.Remove(days.Keys.First());
            }

            json = JsonSerializer.Serialize(new
            {
                updated = now,
                version,
                connected = connectedSince is not null,
                connectedSince,
                lastMessage = lastMessage == default ? (DateTimeOffset?)null : lastMessage,
                lastCount,
                days = days.ToDictionary(d => d.Key, d => new { counts = d.Value.Counts, connections = d.Value.Connections, connectedMinutes = (int)(d.Value.ConnectedSeconds / 60) }),
            }, new JsonSerializerOptions { WriteIndented = true });
        }

        try
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException ex)
        {
            Console.WriteLine($"{DateTimeOffset.UtcNow:u} Couldn't write status.json: {ex.Message}");
        }
    }

    // Adds connected time up to now, split across UTC days.
    private void Account(DateTimeOffset now)
    {
        if (connectedSince is null || now <= accountedTo)
        {
            return;
        }

        var from = accountedTo;
        while (from < now)
        {
            var dayEnd = new DateTimeOffset(from.UtcDateTime.Date, TimeSpan.Zero).AddDays(1);
            var to = dayEnd < now ? dayEnd : now;
            Day(from).ConnectedSeconds += (to - from).TotalSeconds;
            from = to;
        }

        accountedTo = now;
    }

    private DayStats Day(DateTimeOffset at)
    {
        var key = at.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (!days.TryGetValue(key, out var stats))
        {
            days[key] = stats = new DayStats();
        }

        return stats;
    }

    private sealed class DayStats
    {
        public int Counts { get; set; }

        public int Connections { get; set; }

        public double ConnectedSeconds { get; set; }
    }
}
