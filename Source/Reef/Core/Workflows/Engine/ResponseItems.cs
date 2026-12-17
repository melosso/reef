using System.Text;
using System.Text.Json;
using Reef.Core.Models;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

// Response formats follow the n8n http request node, the raw file always moves on
public static class ResponseItems
{
    public const string Json = "Json";
    public const string Text = "Text";
    public const string File = "File";

    public static async Task<WorkflowItems> ReadAsync(WorkflowFile file, ImportSourceFile response, string format, bool full, CancellationToken ct)
    {
        var bytes = format == File ? [] : await System.IO.File.ReadAllBytesAsync(file.Path, ct);
        var json = format is Json or "" && bytes.Length > 0 ? TryParse(bytes) : null;
        if (format == Json && json is null && bytes.Length > 0)
            throw new NodeExecutionException("The response is not valid JSON, set Response to Text or File");
        object? body = json is { } parsed ? JsonItems.Value(parsed.RootElement)
            : bytes.Length > 0 && (format == Text || format == "" && IsText(response.ContentType)) ? Encoding.UTF8.GetString(bytes)
            : null;
        using (json)
        {
            var items = full
                ? WorkflowItems.FromRows([new() { ["body"] = body, ["headers"] = response.Headers ?? [], ["statusCode"] = response.StatusCode, ["statusMessage"] = response.StatusMessage }])
                : json is not null ? JsonItems.From(json.RootElement)
                : body is string text ? WorkflowItems.FromRows([new() { ["data"] = text }])
                : new WorkflowItems();
            return items.WithFiles([file]);
        }
    }

    private static JsonDocument? TryParse(byte[] bytes)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsText(string? contentType) => contentType is not null
        && (contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("xml", StringComparison.OrdinalIgnoreCase) || contentType.Contains("javascript", StringComparison.OrdinalIgnoreCase));
}
