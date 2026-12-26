using System.Globalization;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Reef.Core.Services;

// Retries transient failures and rate limits that reset within a minute, honors Retry-After and x-ratelimit-reset
public static class HttpRetry
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(60);

    public static ResiliencePipeline<HttpResponseMessage> Pipeline(TimeSpan timeout, bool repeatable = true) => new ResiliencePipelineBuilder<HttpResponseMessage>()
        .AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            Delay = TimeSpan.FromSeconds(1),
            MaxDelay = MaxWait,
            ShouldHandle = args => ValueTask.FromResult(RateLimited(args.Outcome.Result) is { } wait
                ? wait <= MaxWait
                : repeatable ? HttpClientResiliencePredicates.IsTransient(args.Outcome) : NeverSent(args.Outcome.Exception)),
            DelayGenerator = args => ValueTask.FromResult(RateLimited(args.Outcome.Result))
        })
        .AddTimeout(timeout)
        .Build();

    private static bool NeverSent(Exception? error) =>
        error is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError };

    // Explains a rate limited response, empty for other failures
    public static string Hint(HttpResponseMessage response) => RateLimited(response) is { } wait
        ? $", rate limited, retry after {DateTime.UtcNow.Add(wait):HH:mm:ss} UTC"
        : "";

    private static TimeSpan? RateLimited(HttpResponseMessage? response)
    {
        if (response is null || (int)response.StatusCode is not (403 or 429))
            return null;
        if (response.Headers.RetryAfter is { } after)
            return Positive(after.Delta ?? (after.Date - DateTimeOffset.UtcNow) ?? TimeSpan.Zero);
        var limits = response.Headers;
        if (limits.TryGetValues("x-ratelimit-remaining", out var remaining) && remaining.FirstOrDefault() == "0"
            && limits.TryGetValues("x-ratelimit-reset", out var reset) && long.TryParse(reset.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var epoch))
            return Positive(DateTimeOffset.FromUnixTimeSeconds(epoch) - DateTimeOffset.UtcNow);
        return (int)response.StatusCode == 429 ? TimeSpan.FromSeconds(1) : null;
    }

    private static TimeSpan Positive(TimeSpan wait) => wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
}
