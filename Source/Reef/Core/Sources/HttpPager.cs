using System.Text.Json;
using Reef.Core.Models;

namespace Reef.Core.Sources;

// Walks the pages of an API and collects the records of every page
public sealed class HttpPager(HttpSourceConfig config, ImportPaginationConfig paging, string? recordsPath, Func<HttpSourceConfig, string, string?, CancellationToken, Task<HttpResponseMessage>> send)
{
    private readonly List<JsonElement> _rows = [];

    public async Task<(byte[] Data, string? Warning)> ReadAsync(CancellationToken ct)
    {
        var first = HttpRequestFactory.WithQuery(config.Url!, config.Query);
        var url = first;
        var cursor = "";
        byte[]? previous = null;
        string? warning = null;
        for (var page = 0; ; page++)
        {
            if (page >= Math.Max(1, paging.MaxPages))
            {
                warning = $"Stopped after {page} pages, the API may have more. Raise Max pages to read them";
                break;
            }
            if (page > 0 && paging.DelayMs > 0)
                await Task.Delay(Math.Min(paging.DelayMs, 60_000), ct);

            var (target, body, settings) = Request(url, cursor, page);
            using var response = await send(SameHost(first, target) ? settings : settings.WithoutCredentials(), target, body, ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Page {page + 1}: {await HttpApiSource.ErrorAsync(response, ct)}");

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (Counted && previous is not null && bytes.AsSpan().SequenceEqual(previous))
            {
                warning = $"Page {page + 1} repeats page {page}, so paging stopped. Check the pagination settings when rows are missing";
                break;
            }
            previous = bytes;
            using var json = JsonDocument.Parse(bytes);
            var rows = Records(json.RootElement);
            _rows.AddRange(rows.Select(r => r.Clone()));
            if (Counted && rows.Count == 0 && paging.StopOnEmptyPage)
                break;
            if (JsonPaths.Text(json.RootElement, paging.HasMorePath) == "false")
                break;
            if (paging.Type == "Cursor")
            {
                var next = JsonPaths.Text(json.RootElement, paging.CursorPath);
                if (next.Length == 0 || next == cursor)
                    break;
                cursor = next;
            }
            else if (paging.Type == "Link")
            {
                var next = string.IsNullOrWhiteSpace(paging.NextLinkPath) ? NextLink(response) : JsonPaths.Text(json.RootElement, paging.NextLinkPath);
                if (string.IsNullOrWhiteSpace(next) || new Uri(new Uri(url), next).AbsoluteUri is var link && link == url)
                    break;
                url = link;
            }
        }
        return (JsonSerializer.SerializeToUtf8Bytes(_rows), warning);
    }

    private bool Counted => paging.Type is "Page" or "Offset";

    private (string Url, string? Body, HttpSourceConfig Config) Request(string url, string cursor, int page)
    {
        var values = new List<(string Name, string Value)>();
        // The next link already holds its own parameters
        if (!string.IsNullOrWhiteSpace(paging.LimitParam) && (paging.Type != "Link" || page == 0))
            values.Add((paging.LimitParam, paging.Limit.ToString()));
        if (Counted && !string.IsNullOrWhiteSpace(paging.PageParam))
            values.Add((paging.PageParam, (paging.Type == "Offset" ? _rows.Count : paging.StartPage + page).ToString()));
        if (paging.Type == "Cursor" && cursor.Length > 0 && !string.IsNullOrWhiteSpace(paging.CursorParam))
            values.Add((paging.CursorParam, cursor));
        if (values.Count == 0)
            return (url, config.Body, config);
        return paging.SendIn switch
        {
            "Body" => (url, JsonPaths.Set(config.Body, values), config),
            "Header" => (url, config.Body, config with { HeaderList = [.. config.HeaderList ?? [], .. values.Select(v => new HttpParameter(v.Name, JsonSerializer.SerializeToElement(v.Value)))] }),
            _ => (HttpRequestFactory.SetQuery(url, values), config.Body, config)
        };
    }

    private List<JsonElement> Records(JsonElement root)
    {
        var data = string.IsNullOrWhiteSpace(recordsPath) ? root : JsonPaths.Navigate(root, recordsPath);
        if (data.ValueKind == JsonValueKind.Object && string.IsNullOrWhiteSpace(recordsPath))
        {
            var lists = data.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array).ToList();
            if (lists.Count > 1)
                throw new InvalidOperationException($"The response has several lists ({string.Join(", ", lists.Select(l => l.Name))}). Set Records at path to the one with the records");
            if (lists.Count == 1)
                data = lists[0].Value;
        }
        return data.ValueKind switch
        {
            JsonValueKind.Array => [.. data.EnumerateArray()],
            JsonValueKind.Object => [data],
            _ => []
        };
    }

    private static bool SameHost(string first, string next)
    {
        var (from, to) = (new Uri(first), new Uri(next));
        return from.Host == to.Host && from.Port == to.Port && from.Scheme == to.Scheme;
    }

    // Reads the rel next target of an RFC 8288 Link header, as GitHub, GitLab and Forgejo send it
    private static string? NextLink(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Link", out var links)
            ? links.SelectMany(l => l.Split(','))
                .Select(l => l.Split(';'))
                .Where(p => p.Skip(1).Any(a => a.Trim().Replace(" ", "") is "rel=\"next\"" or "rel=next"))
                .Select(p => p[0].Trim().TrimStart('<').TrimEnd('>'))
                .FirstOrDefault()
            : null;
}
