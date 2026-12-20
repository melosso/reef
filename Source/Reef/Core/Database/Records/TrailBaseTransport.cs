using Microsoft.AspNetCore.WebUtilities;
using TrailBase;

namespace Reef.Core.Database.Records;

internal sealed class TrailBaseTransport(HttpClient http, CancellationToken ct) : Transport
{
    public override async Task<HttpResponseMessage> Fetch(string path, TokenState tokenState, HttpContent? data,
        HttpMethod? method, Dictionary<string, string>? queryParams, HttpCompletionOption completion)
    {
        if (queryParams is not null)
            path = QueryHelpers.AddQueryString(path, queryParams.Select(p => KeyValuePair.Create<string, string?>(p.Key, p.Value)));

        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path) { Content = data };
        foreach (var header in tokenState.headers)
            request.Headers.Add(header.Key, header.Value);
        return await http.SendAsync(request, completion, ct);
    }
}
