using Reef.Core.Security;
using Reef.Core.Services;

namespace Reef.Core.Destinations;

// Shared client for email http providers
public static class EmailApiClient
{
    private static readonly HttpClient Http = new(LinkLocalGuard.Handler())
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> request, int timeoutSeconds, CancellationToken ct = default) =>
        await HttpRetry.Pipeline(TimeSpan.FromSeconds(Math.Max(5, timeoutSeconds))).ExecuteAsync(async token => await Http.SendAsync(request(), token), ct);
}
