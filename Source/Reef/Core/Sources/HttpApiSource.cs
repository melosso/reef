using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Reef.Core.Models;
using Reef.Core.Services;
using Serilog;

namespace Reef.Core.Sources;

/// <summary>
/// Fetches data from an HTTP/HTTPS REST API.
/// Supports GET/POST, various auth types, and offset/page/cursor/link pagination.
/// </summary>
public class HttpApiSource : IImportSource
{
    private static readonly HttpClient _http = new(Security.LinkLocalGuard.Handler()) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly Polly.ResiliencePipeline<HttpResponseMessage> Retry = HttpRetry.Pipeline(TimeSpan.FromSeconds(300));

    public async Task<List<ImportSourceFile>> FetchAsync(
        ImportSourceOptions options,
        CancellationToken ct = default)
    {
        var config = ParseConfig(options);
        if (string.IsNullOrWhiteSpace(config.Url))
            throw new InvalidOperationException("HTTP source URL is not configured");

        var response = options.HttpPaginationEnabled && !string.IsNullOrWhiteSpace(options.HttpPaginationConfig)
            ? await FetchPaginatedAsync(config, options, ct)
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
            using var request = BuildRequest(config, config.Url!, null);
            request.Method = HttpMethod.Head; // try HEAD first to avoid downloading data
            using var response = await _http.SendAsync(request, ct);

            if (response.IsSuccessStatusCode)
                return (true, $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");

            // Fall back to GET for APIs that don't support HEAD
            using var getRequest = BuildRequest(config, config.Url!, null);
            using var getResponse = await _http.SendAsync(getRequest, HttpCompletionOption.ResponseHeadersRead, ct);
            return (getResponse.IsSuccessStatusCode,
                $"HTTP {(int)getResponse.StatusCode} {getResponse.ReasonPhrase}");
        }
        catch (Exception ex)
        {
            return (false, $"HTTP test failed: {ex.Message}");
        }
    }

    // Private

    private async Task<ImportSourceFile> FetchSingleAsync(HttpConfig config, ImportSourceOptions options, CancellationToken ct)
    {
        using var response = await SendAsync(config, config.Url!, ct);

        if (!response.IsSuccessStatusCode && !options.HttpNeverError)
            throw new InvalidOperationException($"HTTP {(int)response.StatusCode}: {response.ReasonPhrase}{HttpRetry.Hint(response)}");

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var contentType = response.Content.Headers.ContentType?.ToString();

        // Records path keeps only that sub element, an error body has no records
        if (response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(options.HttpDataRootPath))
        {
            using var doc = JsonDocument.Parse(bytes);
            bytes = JsonSerializer.SerializeToUtf8Bytes(NavigatePath(doc.RootElement, options.HttpDataRootPath));
            contentType = "application/json";
        }

        return Response(bytes, contentType, response);
    }

    private static ImportSourceFile Response(byte[] data, string? contentType, HttpResponseMessage? response) => new()
    {
        Identifier = "",
        Content = new MemoryStream(data),
        SizeBytes = data.Length,
        ContentType = contentType,
        StatusCode = response is null ? 200 : (int)response.StatusCode,
        StatusMessage = response is null ? "OK" : response.ReasonPhrase,
        Headers = response?.Headers.Concat(response.Content.Headers).ToDictionary(h => h.Key, h => string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase)
    };

    private async Task<ImportSourceFile> FetchPaginatedAsync(HttpConfig config, ImportSourceOptions options, CancellationToken ct)
    {
        ImportPaginationConfig? pagCfg;
        try
        {
            pagCfg = JsonSerializer.Deserialize<ImportPaginationConfig>(options.HttpPaginationConfig!, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch
        {
            pagCfg = null;
        }

        if (pagCfg == null || pagCfg.Type == "None")
            return await FetchSingleAsync(config, options, ct);

        var allRows = new List<object>();
        int page = 0;

        while (page < pagCfg.MaxPages)
        {
            ct.ThrowIfCancellationRequested();

            var url = BuildPagedUrl(config.Url!, pagCfg, page);
            using var response = await SendAsync(config, url, ct);

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"HTTP pagination page {page}: {(int)response.StatusCode}{HttpRetry.Hint(response)}");

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            // Determine effective root path: prefer HttpDataRootPath, fall back to FormatConfig.DataRootPath
            var effectiveRootPath = options.HttpDataRootPath;
            if (string.IsNullOrWhiteSpace(effectiveRootPath) && !string.IsNullOrWhiteSpace(options.FormatConfig))
            {
                try
                {
                    using var fDoc = JsonDocument.Parse(options.FormatConfig);
                    if (fDoc.RootElement.TryGetProperty("DataRootPath", out var drpEl)
                        && drpEl.ValueKind == JsonValueKind.String)
                    {
                        effectiveRootPath = drpEl.GetString();
                    }
                }
                catch { /* ignore malformed FormatConfig */ }
            }

            // Extract data array from response
            var dataElement = doc.RootElement;
            if (!string.IsNullOrWhiteSpace(effectiveRootPath))
            {
                dataElement = NavigatePath(dataElement, effectiveRootPath);
            }

            if (dataElement.ValueKind == JsonValueKind.Array)
            {
                var rows = dataElement.EnumerateArray().ToList();
                if (rows.Count == 0 && pagCfg.StopOnEmptyPage)
                {
                    Log.Debug("HttpApiSource: empty page at {Page}, stopping pagination", page);
                    break;
                }

                allRows.AddRange(rows.Select(r => (object)r.Clone()));
            }
            else if (dataElement.ValueKind == JsonValueKind.Object && string.IsNullOrWhiteSpace(effectiveRootPath))
            {
                // No root path configured, scan for a single array property to use automatically
                var arrayProps = dataElement.EnumerateObject()
                    .Where(p => p.Value.ValueKind == JsonValueKind.Array)
                    .ToList();

                if (arrayProps.Count == 1)
                {
                    Log.Warning("HttpApiSource: paginated response is a JSON object; auto-detected data array at " +
                        "'{Key}'. Set HttpDataRootPath='{Key}' on the profile to avoid this scan.",
                        arrayProps[0].Name, arrayProps[0].Name);
                    var rows = arrayProps[0].Value.EnumerateArray().ToList();
                    if (rows.Count == 0 && pagCfg.StopOnEmptyPage)
                    {
                        Log.Debug("HttpApiSource: auto-detected array is empty at page {Page}, stopping", page);
                        break;
                    }
                    allRows.AddRange(rows.Select(r => (object)r.Clone()));
                }
                else if (arrayProps.Count > 1)
                {
                    var names = string.Join(", ", arrayProps.Select(p => $"'{p.Name}'"));
                    throw new InvalidOperationException(
                        $"Paginated HTTP response is a JSON object with multiple array properties ({names}). " +
                        "Set HttpDataRootPath on the profile to specify which array contains the data.");
                }
                else
                {
                    Log.Warning("HttpApiSource: paginated response page {Page} is a JSON object with no array " +
                        "properties. Treating entire object as a single row.", page);
                    allRows.Add(dataElement.Clone());
                }
            }
            else if (dataElement.ValueKind == JsonValueKind.Object)
            {
                // Root path was set but resolved to an object rather than an array, likely a wrong path
                Log.Warning("HttpApiSource: HttpDataRootPath '{Path}' resolved to a JSON object, not an array. " +
                    "Check your HttpDataRootPath configuration.", effectiveRootPath);
                allRows.Add(dataElement.Clone());
            }

            // Handle cursor/link pagination
            if (pagCfg.Type == "Cursor" && !string.IsNullOrWhiteSpace(pagCfg.NextLinkPath))
            {
                var next = GetStringFromPath(doc.RootElement, pagCfg.NextLinkPath);
                if (string.IsNullOrWhiteSpace(next)) break;
                config = config with { Url = next }; // follow next URL
            }
            else if (pagCfg.Type == "Link")
            {
                var next = string.IsNullOrWhiteSpace(pagCfg.NextLinkPath) ? NextLink(response) : GetStringFromPath(doc.RootElement, pagCfg.NextLinkPath);
                if (string.IsNullOrWhiteSpace(next)) break;
                config = config with { Url = next };
            }

            page++;
        }

        // shortcut: paged responses carry no single status or headers, read them per page when a caller needs them
        return Response(JsonSerializer.SerializeToUtf8Bytes(allRows), "application/json", null);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpConfig config, string url, CancellationToken ct) =>
        Retry.ExecuteAsync(async token => await _http.SendAsync(BuildRequest(config, url, config.Body), token), ct).AsTask();

    // Reads the rel next target of an RFC 8288 Link header, as GitHub, GitLab and Forgejo send it
    private static string? NextLink(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Link", out var links)
            ? links.SelectMany(l => l.Split(','))
                .Select(l => l.Split(';'))
                .Where(p => p.Skip(1).Any(a => a.Trim().Replace(" ", "") is "rel=\"next\"" or "rel=next"))
                .Select(p => p[0].Trim().TrimStart('<').TrimEnd('>'))
                .FirstOrDefault()
            : null;

    private static string BuildPagedUrl(string baseUrl, ImportPaginationConfig cfg, int page)
    {
        var uri = new UriBuilder(baseUrl);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);

        if (cfg.Type is "Offset" or "Page")
        {
            if (!string.IsNullOrWhiteSpace(cfg.LimitParam))
                query[cfg.LimitParam] = cfg.Limit.ToString();

            if (!string.IsNullOrWhiteSpace(cfg.PageParam))
            {
                var offset = cfg.Type == "Offset" ? page * cfg.Limit : page;
                query[cfg.PageParam] = offset.ToString();
            }
        }

        uri.Query = query.ToString();
        return uri.ToString();
    }

    private static string? GetStringFromPath(JsonElement root, string path)
    {
        try
        {
            var el = NavigatePath(root, path);
            return el.GetString();
        }
        catch
        {
            return null;
        }
    }

    private static JsonElement NavigatePath(JsonElement root, string path)
    {
        if (path.StartsWith("$.")) path = path[2..];
        else if (path.StartsWith("$")) path = path[1..];

        var current = root;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!current.TryGetProperty(segment, out current))
                throw new KeyNotFoundException($"Path segment '{segment}' not found");
        }

        return current;
    }

    private static HttpRequestMessage BuildRequest(HttpConfig config, string url, string? body)
    {
        var method = config.Method?.ToUpperInvariant() switch
        {
            "POST" => HttpMethod.Post,
            "PUT" => HttpMethod.Put,
            "PATCH" => HttpMethod.Patch,
            _ => HttpMethod.Get
        };

        var req = new HttpRequestMessage(method, url);

        // Authentication
        if (config.AuthType?.Equals("Bearer", StringComparison.OrdinalIgnoreCase) == true
            && !string.IsNullOrWhiteSpace(config.AuthToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.AuthToken);
        }
        else if (config.AuthType?.Equals("Basic", StringComparison.OrdinalIgnoreCase) == true
                 && !string.IsNullOrWhiteSpace(config.AuthToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic", config.AuthToken);
        }
        else if (config.AuthType?.Equals("ApiKey", StringComparison.OrdinalIgnoreCase) == true
                 && !string.IsNullOrWhiteSpace(config.ApiKeyHeader)
                 && !string.IsNullOrWhiteSpace(config.AuthToken))
        {
            req.Headers.TryAddWithoutValidation(config.ApiKeyHeader, config.AuthToken);
        }

        // Custom headers
        if (config.Headers != null)
        {
            foreach (var (k, v) in config.Headers)
                req.Headers.TryAddWithoutValidation(k, v);
        }

        // Body
        if (!string.IsNullOrWhiteSpace(body) && method != HttpMethod.Get)
        {
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return req;
    }

    private HttpConfig ParseConfig(ImportSourceOptions options)
    {
        var json = options.SourceConfig ?? "{}";
        try
        {
            var cfg = JsonSerializer.Deserialize<HttpConfig>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new HttpConfig();
            // Profile-level overrides
            if (!string.IsNullOrWhiteSpace(options.HttpMethod)) cfg.Method = options.HttpMethod;
            if (!string.IsNullOrWhiteSpace(options.HttpBodyTemplate)) cfg.Body = options.HttpBodyTemplate;
            return cfg;
        }
        catch
        {
            return new HttpConfig { Method = options.HttpMethod ?? "GET" };
        }
    }

    private sealed record HttpConfig
    {
        public string? Url { get; init; }
        public string Method { get; set; } = "GET";
        public string? AuthType { get; init; }
        public string? AuthToken { get; init; }
        public string? ApiKeyHeader { get; init; }
        public Dictionary<string, string>? Headers { get; init; }
        public string? Body { get; set; }
    }
}
