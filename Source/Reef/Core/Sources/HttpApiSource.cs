using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Reef.Core.Models;
using Reef.Core.Services;

namespace Reef.Core.Sources;

/// <summary>
/// Fetches data from an HTTP/HTTPS REST API.; supports all common methods, various auth types, and offset/page/cursor/link pagination.
/// </summary>
public class HttpApiSource : IImportSource
{
    private static readonly HttpClient _http = new(Security.LinkLocalGuard.Handler()) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly HttpClient _direct = new(DirectHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly HttpRequestOptionsKey<long> Duration = new("Reef.DurationMs");
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString };

    public async Task<List<ImportSourceFile>> FetchAsync(
        ImportSourceOptions options,
        CancellationToken ct = default)
    {
        var config = ParseConfig(options);
        if (string.IsNullOrWhiteSpace(config.Url))
            throw new InvalidOperationException("HTTP source URL is not configured");

        var response = options.HttpPaginationEnabled && !string.IsNullOrWhiteSpace(options.HttpPaginationConfig)
            ? await FetchPagedAsync(config, options, ct)
            : await FetchSingleAsync(config, options, ct);
        response.Identifier = config.Url!;
        return [response];
    }

    public Task<List<SourceFileInfo>> ListFilesAsync(
        ImportSourceOptions options,
        CancellationToken ct = default)
    {
        // HTTP sources don't have directory browsing; return the endpoint as a single item
        var config = ParseConfig(options);
        return Task.FromResult(new List<SourceFileInfo>
        {
            new SourceFileInfo
            {
                Name = "API Response",
                Path = config.Url ?? "(not configured)"
            }
        });
    }

    public Task<bool> ArchiveAsync(
        ImportSourceOptions options,
        string fileIdentifier,
        CancellationToken ct = default)
    {
        // HTTP sources do not support archiving
        return Task.FromResult(false);
    }

    public async Task<(bool Success, string? Message)> TestAsync(
        ImportSourceOptions options,
        CancellationToken ct = default)
    {
        var config = ParseConfig(options);
        if (string.IsNullOrWhiteSpace(config.Url))
            return (false, "No URL configured");

        try
        {
            using var request = HttpRequestFactory.Create(config, HttpRequestFactory.WithQuery(config.Url!, config.Query), null);
            request.Method = HttpMethod.Head; // try HEAD first to avoid downloading data
            using var response = await Client(config).SendAsync(request, ct);

            if (response.IsSuccessStatusCode)
                return (true, $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");

            // Fall back to GET for APIs that don't support HEAD
            using var getRequest = HttpRequestFactory.Create(config, HttpRequestFactory.WithQuery(config.Url!, config.Query), null);
            using var getResponse = await Client(config).SendAsync(getRequest, HttpCompletionOption.ResponseHeadersRead, ct);
            return (getResponse.IsSuccessStatusCode,
                $"HTTP {(int)getResponse.StatusCode} {getResponse.ReasonPhrase}");
        }
        catch (Exception ex)
        {
            return (false, $"HTTP test failed: {ex.Message}");
        }
    }

    private static async Task<ImportSourceFile> FetchSingleAsync(HttpSourceConfig config, ImportSourceOptions options, CancellationToken ct)
    {
        using var response = await SendAsync(config, HttpRequestFactory.WithQuery(config.Url!, config.Query), config.Body, ct);

        if (!response.IsSuccessStatusCode && !options.HttpNeverError)
            throw new InvalidOperationException(await ErrorAsync(response, ct));

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var contentType = response.Content.Headers.ContentType?.ToString();

        // Records path keeps only that sub element, an error body has no records
        if (response.IsSuccessStatusCode && bytes.Length > 0 && !string.IsNullOrWhiteSpace(options.HttpDataRootPath))
        {
            using var doc = JsonDocument.Parse(bytes);
            bytes = JsonSerializer.SerializeToUtf8Bytes(JsonPaths.Navigate(doc.RootElement, options.HttpDataRootPath));
            contentType = "application/json";
        }

        return Response(bytes, contentType, response);
    }

    private static async Task<ImportSourceFile> FetchPagedAsync(HttpSourceConfig config, ImportSourceOptions options, CancellationToken ct)
    {
        ImportPaginationConfig? paging;
        try
        {
            paging = JsonSerializer.Deserialize<ImportPaginationConfig>(options.HttpPaginationConfig!, ReadOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("The pagination settings are not valid", ex);
        }
        if (paging is null || paging.Type is "" or "None")
            return await FetchSingleAsync(config, options, ct);

        var (data, warning) = await new HttpPager(config, paging, options.HttpDataRootPath, SendAsync).ReadAsync(ct);
        // shortcut: paged responses carry no single status or headers, read them per page when a caller needs them
        var response = Response(data, "application/json", null);
        response.Warning = warning;
        return response;
    }

    private static ImportSourceFile Response(byte[] data, string? contentType, HttpResponseMessage? response) => new()
    {
        Identifier = "",
        Content = new MemoryStream(data),
        SizeBytes = data.Length,
        ContentType = contentType,
        StatusCode = response is null ? 200 : (int)response.StatusCode,
        StatusMessage = response is null ? "OK" : response.ReasonPhrase,
        DurationMs = response?.RequestMessage?.Options.TryGetValue(Duration, out var duration) == true ? duration : null,
        Headers = response?.Headers.Concat(response.Content.Headers).ToDictionary(h => h.Key, h => string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase)
    };

    // APIs explain a refused request in the body
    internal static async Task<string> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = (await response.Content.ReadAsStringAsync(ct)).Trim();
        var detail = body.Length == 0 ? "" : $": {(body.Length > 500 ? body[..500] + "…" : body)}";
        return $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}{HttpRetry.Hint(response)}{detail}";
    }

    private static Task<HttpResponseMessage> SendAsync(HttpSourceConfig config, string url, string? body, CancellationToken ct) =>
        HttpRetry.Pipeline(TimeSpan.FromSeconds(config.TimeoutSeconds is > 0 and var seconds ? Math.Min(seconds, 3600) : 300), Repeatable(config))
            .ExecuteAsync(async token =>
            {
                var request = HttpRequestFactory.Create(config, url, body);
                var started = Stopwatch.GetTimestamp();
                var response = await Client(config).SendAsync(request, token);
                request.Options.Set(Duration, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                if (config is { AllowedHost: not null, AuthToken: { } secret })
                    await SecretEcho.HideAsync(response, secret, token);
                return response;
            }, ct).AsTask();

    // Repeated POST can duplicate records
    private static bool Repeatable(HttpSourceConfig config) =>
        config.Method.Trim().ToUpperInvariant() is "" or "GET" or "HEAD" or "PUT"
        || (config.Headers?.Keys ?? Enumerable.Empty<string>()).Concat((config.HeaderList ?? []).Select(h => h.Name ?? ""))
            .Any(name => name.Trim().Equals("Idempotency-Key", StringComparison.OrdinalIgnoreCase));

    // A redirect would carry a key header of a saved secret to another host
    private static HttpClient Client(HttpSourceConfig config) => config.AllowedHost is null ? _http : _direct;

    private static SocketsHttpHandler DirectHandler()
    {
        var handler = Security.LinkLocalGuard.Handler();
        handler.AllowAutoRedirect = false;
        return handler;
    }

    private static HttpSourceConfig ParseConfig(ImportSourceOptions options)
    {
        HttpSourceConfig config;
        try
        {
            config = JsonSerializer.Deserialize<HttpSourceConfig>(options.SourceConfig ?? "{}", ReadOptions) ?? new HttpSourceConfig();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"The HTTP settings are not valid at {ex.Path}", ex);
        }
        // Profile-level overrides
        if (!string.IsNullOrWhiteSpace(options.HttpMethod)) config.Method = options.HttpMethod;
        if (!string.IsNullOrWhiteSpace(options.HttpBodyTemplate)) config.Body = options.HttpBodyTemplate;
        return options.HttpSecret is { } secret ? config.WithSecret(secret) : config;
    }
}
