using System.Net;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PriceRetryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 4, 39, 47, TimeSpan.Zero);
    private static readonly TimeSpan Usual = TimeSpan.FromMinutes(5);

    [Theory]
    [InlineData(1, 15)]
    [InlineData(2, 30)]
    [InlineData(3, 60)]
    [InlineData(5, 240)]
    [InlineData(6, 300)]
    [InlineData(int.MaxValue, 300)]
    public void Waits_longer_after_each_failure_up_to_five_minutes(int failures, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PriceRetry.Wait(failures));

    [Fact]
    public void A_failed_fetch_is_tried_again_after_15_seconds_then_30()
    {
        var retry = new PriceRetry();
        retry.Ended(false, Now);
        Assert.False(retry.MayAsk(Now, Now.AddSeconds(14), Usual));
        Assert.True(retry.MayAsk(Now, Now.AddSeconds(15), Usual));

        var second = Now.AddSeconds(16);
        retry.Ended(false, second);
        Assert.False(retry.MayAsk(second, second.AddSeconds(29), Usual));
        Assert.True(retry.MayAsk(second, second.AddSeconds(30), Usual));
    }

    [Fact]
    public void A_fetch_that_works_brings_back_the_usual_wait_and_the_short_first_one()
    {
        var retry = new PriceRetry();
        retry.Ended(false, Now);
        retry.Ended(false, Now);
        retry.Ended(true, Now);
        Assert.Null(retry.RetryAt);
        Assert.False(retry.MayAsk(Now, Now.AddMinutes(4), Usual));
        Assert.True(retry.MayAsk(Now, Now.AddMinutes(5.1), Usual));

        retry.Ended(false, Now);
        Assert.Equal(Now.AddSeconds(15), retry.RetryAt);
    }

    [Fact]
    public void Only_the_first_failure_is_logged_until_a_fetch_works()
    {
        var retry = new PriceRetry();
        Assert.True(retry.Tell());
        Assert.False(retry.Tell()); // Another request of the same fetch.
        retry.Ended(false, Now);
        Assert.False(retry.Tell());
        retry.Ended(false, Now);
        Assert.False(retry.Tell());

        retry.Ended(true, Now);
        Assert.True(retry.Tell());
    }

    [Fact]
    public async Task A_dropped_connection_is_tried_once_more_after_a_second()
    {
        var web = new Web(null, HttpStatusCode.OK);
        Assert.Equal("prices", await web.Requests.Get("x"));
        Assert.Equal(2, web.Asked);
        Assert.InRange(Assert.Single(web.Pauses), TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task A_connection_that_stays_down_fails_after_the_second_try()
    {
        var web = new Web(null, null, HttpStatusCode.OK);
        await Assert.ThrowsAsync<HttpRequestException>(() => web.Requests.Get("x"));
        Assert.Equal(2, web.Asked);
    }

    [Fact]
    public async Task An_error_from_Universalis_is_not_tried_again_at_once()
    {
        var web = new Web(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        await Assert.ThrowsAsync<HttpRequestException>(() => web.Requests.Get("x"));
        Assert.Equal(1, web.Asked);
    }

    [Fact]
    public async Task A_busy_Universalis_is_asked_three_times_at_most()
    {
        var busy = HttpStatusCode.TooManyRequests;
        var web = new Web(busy, busy, busy, HttpStatusCode.OK);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => web.Requests.Get("x"));
        Assert.Equal(busy, error.StatusCode);
        Assert.Equal(3, web.Asked);
        Assert.All(web.Pauses, p => Assert.InRange(p, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5)));
    }

    // Answers in turn; null drops the connection. Pauses are noted, not waited for.
    private sealed class Web : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode?> answers;

        public Web(params HttpStatusCode?[] answers)
        {
            this.answers = new(answers);
            Requests = new(new HttpClient(this) { BaseAddress = new Uri("https://universalis.invalid/") }, wait =>
            {
                Pauses.Add(wait);
                return Task.CompletedTask;
            });
        }

        public UniversalisRequests Requests { get; }

        public List<TimeSpan> Pauses { get; } = [];

        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            return answers.Dequeue() is { } status
                ? Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("prices") })
                : throw new HttpRequestException("An existing connection was forcibly closed by the remote host");
        }
    }
}
