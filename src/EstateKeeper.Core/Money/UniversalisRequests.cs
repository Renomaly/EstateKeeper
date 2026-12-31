using System.Net;

namespace EstateKeeper.Core.Money;

/// <summary>
/// Asks Universalis for one thing at a time, at most 4 a second. On 429 it waits as told (else 5 s) and tries again, up
/// to 3 times. A connection that drops is tried once more after a second: they're often over at once.
/// </summary>
/// <param name="http">Where requests go. The caller keeps it.</param>
/// <param name="pause">How to wait; null for real time.</param>
public sealed class UniversalisRequests(HttpClient http, Func<TimeSpan, Task>? pause = null) : IDisposable
{
    private static readonly TimeSpan MinGap = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan AfterDrop = TimeSpan.FromSeconds(1);

    private readonly Func<TimeSpan, Task> pause = pause ?? Task.Delay;
    private readonly SemaphoreSlim gate = new(1, 1);
    private DateTimeOffset nextRequest = DateTimeOffset.MinValue;

    /// <summary>Gets an answer's text.</summary>
    /// <param name="path">The path under <c>/api/v2/</c>.</param>
    /// <returns>The text.</returns>
    public async Task<string> Get(string path)
    {
        var dropped = false;
        for (var attempt = 0; ; attempt++)
        {
            await gate.WaitAsync().ConfigureAwait(false);
            HttpResponseMessage response;
            try
            {
                var wait = nextRequest - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await pause(wait).ConfigureAwait(false);
                }

                response = await http.GetAsync(path).ConfigureAwait(false);
                nextRequest = DateTimeOffset.UtcNow + MinGap;
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5);
                    nextRequest = DateTimeOffset.UtcNow + retry;
                    response.Dispose();
                    if (attempt >= 2)
                    {
                        throw new HttpRequestException("Universalis is busy (429)", null, HttpStatusCode.TooManyRequests);
                    }

                    continue;
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null && !dropped)
            {
                dropped = true;
                nextRequest = DateTimeOffset.UtcNow + AfterDrop;
                continue;
            }
            finally
            {
                gate.Release();
            }

            using (response)
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => gate.Dispose();
}
