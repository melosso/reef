using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Services;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

// Turns a request into rows and files, for a first run and for a replay
public sealed class TriggerRequestReader(WebhookUploads uploads)
{
    public const string RawBody = "rawBody";

    public async Task<WorkflowItems> ReadAsync(HttpRequest request, JsonObject config, string folder, CancellationToken ct)
    {
        WorkflowItems items;
        if (uploads.Accepts(request))
        {
            Directory.CreateDirectory(folder);
            var files = await uploads.SaveAsync(request, folder, ct);
            items = (request.HasFormContentType ? WebhookForms.Rows(await request.ReadFormAsync(ct)) : new WorkflowItems()).WithFiles(files);
            if (items.IsEmpty)
                throw new InvalidDataException("The request has no file and no fields");
        }
        else
            items = await WebhookForms.ReadAsync(request, ct) ?? await JsonAsync(request.Body, ct);

        if (WebhookSettings.List(config, WorkflowNodeCatalog.RequiredFields).Find(path => items.Items.Count == 0 || items.Items.Exists(row => RowValues.Text(RowValues.Get(row, path)).Length == 0)) is { } missing)
            throw new InvalidDataException($"Required field {missing} is missing");
        return NodeConfig.Text(config, WorkflowNodeCatalog.Input) == WorkflowNodeCatalog.WholeRequest ? await WholeAsync(request, config, items, ct) : items;
    }

    public static Dictionary<string, string> SafeHeaders(HttpRequest request, JsonObject config) => request.Headers
        .Where(h => !SafeLogSink.IsSensitive(h.Key) && !h.Key.Equals(WebhookSignature.HeaderName(config), StringComparison.OrdinalIgnoreCase))
        .ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

    public static Dictionary<string, string> Query(HttpRequest request) => request.Query.ToDictionary(q => q.Key, q => q.Value.ToString());

    private static async Task<WorkflowItems> JsonAsync(Stream body, CancellationToken ct)
    {
        try
        {
            return await JsonItems.ReadAsync(body, ct);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The body is not valid JSON. Check line {ex.LineNumber + 1}", ex);
        }
    }

    private static async Task<WorkflowItems> WholeAsync(HttpRequest request, JsonObject config, WorkflowItems items, CancellationToken ct)
    {
        string? raw = null;
        if (items.Files.Count == 0)
        {
            request.Body.Position = 0;
            using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
            raw = await reader.ReadToEndAsync(ct);
        }
        var isList = raw?.TrimStart().StartsWith('[') == true;
        return WorkflowItems.FromRows([new()
        {
            ["body"] = isList ? items.Items.Select(object? (row) => row).ToList() : items.Items.FirstOrDefault(),
            [RawBody] = raw,
            ["headers"] = SafeHeaders(request, config).ToDictionary(h => h.Key, object? (h) => h.Value),
            ["query"] = Query(request).ToDictionary(q => q.Key, object? (q) => q.Value),
            ["contentType"] = request.ContentType
        }]).WithFiles(items.Files);
    }
}
