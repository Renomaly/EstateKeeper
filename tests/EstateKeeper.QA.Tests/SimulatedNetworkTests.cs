using System.Net;
using System.Net.Sockets;
using System.Reflection;
using EstateKeeper.QA;

namespace EstateKeeper.QA.Tests;

public class SimulatedNetworkTests
{
    [Fact]
    public void Handler_has_no_inner_handler_to_fall_back_to()
    {
        Assert.False(typeof(DelegatingHandler).IsAssignableFrom(typeof(SimulatedHttpHandler)));
        var fields = typeof(SimulatedHttpHandler).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.DoesNotContain(fields, f => typeof(HttpMessageHandler).IsAssignableFrom(f.FieldType) || f.FieldType == typeof(HttpClient));
    }

    [Fact]
    public async Task Unscripted_request_is_refused_without_touching_the_network()
    {
        // A real listener: if the QA client made any connection, it would be accepted here.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = SimulatedNetwork.CreateClient(new Uri($"http://127.0.0.1:{port}/"));
        using var response = await client.GetAsync("api/v2/anything");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("refused", response.Headers.GetValues(SimulatedHttpHandler.Marker).Single());
        await Task.Delay(100);
        Assert.False(listener.Pending(), "the QA client opened a real connection");
    }

    [Fact]
    public async Task Scripted_answers_are_served_and_recorded()
    {
        var handler = new SimulatedHttpHandler();
        handler.Script("GET", "https://universalis.app/api/v2/Phoenix/5057", new SimulatedResponse(200, "{\"itemID\":5057}"));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://universalis.app/api/v2/") };

        var body = await client.GetStringAsync("Phoenix/5057");

        Assert.Equal("{\"itemID\":5057}", body);
        Assert.Contains(handler.Requests, r => r.Answered && r.Url.EndsWith("/Phoenix/5057", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fallback_only_answers_get_requests_no_script_matches()
    {
        var handler = new SimulatedHttpHandler { Fallback = url => url.EndsWith("/known", StringComparison.Ordinal) ? new SimulatedResponse(200, "fallback") : null };
        handler.Script("GET", "https://example.invalid/a/known", new SimulatedResponse(200, "script"));
        using var client = new HttpClient(handler);

        Assert.Equal("script", await client.GetStringAsync(new Uri("https://example.invalid/a/known")));
        Assert.Equal("fallback", await client.GetStringAsync(new Uri("https://example.invalid/b/known")));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(new Uri("https://example.invalid/b/other"))).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsync(new Uri("https://example.invalid/b/known"), null)).StatusCode);
    }

    [Fact]
    public void Fixtures_load_from_file()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """[{"method":"GET","url":"https://paissadb.zhu.codes/worlds/1","status":200,"body":{"id":1}},{"method":"GET","url":"https://x/y","status":500,"body":"boom"}]""");
        var handler = new SimulatedHttpHandler();
        Assert.Equal(2, handler.LoadFixture(path));
    }

    [Fact]
    public void Every_action_is_refused_with_a_qa_message()
    {
        Assert.StartsWith("QA build:", ActionGate.Shopping, StringComparison.Ordinal);
        Assert.StartsWith("QA build:", ActionGate.Travel, StringComparison.Ordinal);
        Assert.StartsWith("QA build:", ActionGate.Refuse("anything"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cleared_scripts_are_refused_again_and_the_log_is_kept()
    {
        var handler = new SimulatedHttpHandler();
        handler.Script("GET", "https://example.invalid/a", new SimulatedResponse(200, "{}"));
        Assert.Equal(1, handler.ScriptedCount);
        using var client = new HttpClient(handler, disposeHandler: false);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("https://example.invalid/a"))).StatusCode);

        handler.ClearScripts();
        Assert.Equal(0, handler.ScriptedCount);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(new Uri("https://example.invalid/a"))).StatusCode);
        Assert.Equal(new[] { true, false }, handler.Requests.Select(r => r.Answered));
    }
}
