using System.Net.Http.Headers;
using System.Text;

namespace Reef.Core.Sources;

public static class HttpRequestFactory
{
    public static string WithQuery(string url, List<HttpParameter>? query)
    {
        var pairs = (query ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Name)).Select(p => $"{Uri.EscapeDataString(p.Name!)}={Uri.EscapeDataString(p.Text)}").ToList();
        if (pairs.Count == 0)
            return url;
        var hash = url.IndexOf('#');
        var target = hash < 0 ? url : url[..hash];
        var separator = !target.Contains('?') ? "?" : target[^1] is '?' or '&' ? "" : "&";
        return target + separator + string.Join('&', pairs);
    }

    public static string SetQuery(string url, IEnumerable<(string Name, string Value)> parameters)
    {
        var uri = new UriBuilder(url);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        foreach (var (name, value) in parameters)
            query[name] = value;
        uri.Query = query.ToString();
        return uri.Uri.AbsoluteUri;
    }

    public static HttpRequestMessage Create(HttpSourceConfig config, string url, string? body)
    {
        var method = string.IsNullOrWhiteSpace(config.Method) ? HttpMethod.Get : new HttpMethod(config.Method.Trim().ToUpperInvariant());
        var token = string.IsNullOrWhiteSpace(config.AuthToken) ? null : config.AuthToken;
        var auth = token is null ? "" : config.AuthType?.ToUpperInvariant() ?? "";
        if (auth.Length > 0 && config.AllowedHost is { } host && (!Uri.TryCreate(url, UriKind.Absolute, out var target) || target.GetLeftPart(UriPartial.Authority) != host))
            throw new InvalidOperationException($"The secret of this step may only be sent to {host}");
        if (auth == "APIKEYQUERY" && !string.IsNullOrWhiteSpace(config.ApiKeyParam))
            url = SetQuery(url, [(config.ApiKeyParam, token!)]);

        var request = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(body) && method != HttpMethod.Get && method != HttpMethod.Head)
            request.Content = new StringContent(body, Encoding.UTF8, string.IsNullOrWhiteSpace(config.ContentType) ? "application/json" : config.ContentType);

        if (auth == "BEARER")
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        else if (auth == "BASIC")
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token!.Contains(':') ? Convert.ToBase64String(Encoding.UTF8.GetBytes(token)) : token);
        else if (auth == "APIKEY" && !string.IsNullOrWhiteSpace(config.ApiKeyHeader))
            request.Headers.TryAddWithoutValidation(config.ApiKeyHeader, token);

        foreach (var (name, value) in config.Headers ?? [])
            AddHeader(request, name, value);
        foreach (var header in (config.HeaderList ?? []).Where(h => !string.IsNullOrWhiteSpace(h.Name)))
            AddHeader(request, header.Name!.Trim(), header.Text);
        return request;
    }

    // Content headers such as Content-Type live on the body
    private static void AddHeader(HttpRequestMessage request, string name, string value)
    {
        if (request.Headers.TryAddWithoutValidation(name, value) || request.Content is null)
            return;
        request.Content.Headers.Remove(name);
        request.Content.Headers.TryAddWithoutValidation(name, value);
    }
}
