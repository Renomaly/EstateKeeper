using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace EstateKeeper.QA;

/// <summary>One scripted answer for a simulated web request.</summary>
/// <param name="Status">HTTP status code to answer with.</param>
/// <param name="Body">Response body (usually JSON).</param>
public sealed record SimulatedResponse(int Status, string Body);

/// <summary>A request the QA build tried to make, kept so tests and reports can show it.</summary>
/// <param name="Method">HTTP method.</param>
/// <param name="Url">The full URL the plugin asked for.</param>
/// <param name="Answered">Whether a scripted answer existed (false means it was refused).</param>
public sealed record SimulatedRequest(string Method, string Url, bool Answered);

/// <summary>
/// The only network the QA build has. It derives from <see cref="HttpMessageHandler"/>, not
/// <see cref="DelegatingHandler"/>, so there is no inner handler it could pass a request on to: a request with no
/// scripted answer gets a simulated 503, never a live call.
/// </summary>
public sealed class SimulatedHttpHandler : HttpMessageHandler
{
    /// <summary>Header added to every simulated response so logs and tests can tell them apart.</summary>
    public const string Marker = "X-EstateKeeper-QA";

    private readonly ConcurrentDictionary<string, SimulatedResponse> responses = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<SimulatedRequest> requests = new();

    /// <summary>
    /// Gets or sets what answers a GET no script matches, for requests whose URL can't be known beforehand. Returning null
    /// refuses the request like any other unknown one.
    /// </summary>
    public Func<string, SimulatedResponse?>? Fallback { get; set; }

    /// <summary>Gets how many scripted answers are loaded.</summary>
    public int ScriptedCount => responses.Count;

    /// <summary>Removes every scripted answer (the request log is kept), so fixtures can be reloaded.</summary>
    public void ClearScripts() => responses.Clear();

    /// <summary>Gets every request made so far, in order.</summary>
    public IReadOnlyCollection<SimulatedRequest> Requests => requests.ToArray();

    /// <summary>Scripts the answer for a method and URL (absolute, including the query string).</summary>
    /// <param name="method">HTTP method, e.g. GET.</param>
    /// <param name="url">Absolute URL.</param>
    /// <param name="response">The answer.</param>
    public void Script(string method, string url, SimulatedResponse response) => responses[Key(method, url)] = response;

    /// <summary>Gets the scripted answer for a method and URL, if there is one.</summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="url">Absolute URL.</param>
    /// <returns>The answer, or null.</returns>
    public SimulatedResponse? Scripted(string method, string url) => responses.TryGetValue(Key(method, url), out var r) ? r : null;

    /// <summary>Removes the scripted answer for a method and URL, so the request is refused again.</summary>
    /// <param name="method">HTTP method.</param>
    /// <param name="url">Absolute URL.</param>
    public void Unscript(string method, string url) => responses.TryRemove(Key(method, url), out _);

    /// <summary>Loads scripted answers from a fixture file: a JSON array of {method, url, status, body}.</summary>
    /// <param name="path">The fixture file.</param>
    /// <returns>How many answers were loaded.</returns>
    public int LoadFixture(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var n = 0;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var body = e.GetProperty("body");
            Script(
                e.GetProperty("method").GetString() ?? "GET",
                e.GetProperty("url").GetString() ?? throw new InvalidDataException("fixture entry without url"),
                new SimulatedResponse(e.GetProperty("status").GetInt32(), body.ValueKind == JsonValueKind.String ? body.GetString()! : body.GetRawText()));
            n++;
        }

        return n;
    }

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var url = request.RequestUri?.AbsoluteUri ?? string.Empty;
        var scripted = Scripted(request.Method.Method, url) ?? (request.Method == HttpMethod.Get ? Fallback?.Invoke(url) : null);
        var found = scripted is not null;
        requests.Enqueue(new SimulatedRequest(request.Method.Method, url, found));
        var answer = scripted ?? new SimulatedResponse(503, "{\"error\":\"QA build: no simulated response for this request; nothing was sent\"}");
        var response = new HttpResponseMessage((HttpStatusCode)answer.Status)
        {
            Content = new StringContent(answer.Body, Encoding.UTF8, "application/json"),
            RequestMessage = request,
        };
        response.Headers.Add(Marker, found ? "simulated" : "refused");
        return Task.FromResult(response);
    }

    private static string Key(string method, string url) => method.ToUpperInvariant() + " " + url;
}

/// <summary>Creates the QA build's HTTP clients. Every client goes through <see cref="SimulatedHttpHandler"/>.</summary>
public static class SimulatedNetwork
{
    /// <summary>Gets the shared simulated handler. Fixtures are loaded into it when the QA build starts.</summary>
    public static SimulatedHttpHandler Handler { get; } = new();

    /// <summary>Gets what live feeds (websockets) report in the QA build: always offline, never connected.</summary>
    public const string FeedOffline = "QA build: live feeds are simulated as offline; no connection was made.";

    /// <summary>Creates an HTTP client that can only reach the simulated handler.</summary>
    /// <param name="baseAddress">The base address the real service would use (kept so URLs match fixtures).</param>
    /// <returns>A client with no route to the network.</returns>
    public static HttpClient CreateClient(Uri baseAddress) =>
        new(Handler, disposeHandler: false) { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(5) };
}
