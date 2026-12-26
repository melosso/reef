using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

public static class WebhookForms
{
    // Senders may label JSON as form
    public static async Task<WorkflowItems?> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentType?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) != true)
            return null;
        var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        request.Body = buffer;
        var text = System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        if (!text.Contains('=') || text.TrimStart() is ['{' or '[' or '"', ..])
            return null;
        return Rows(QueryHelpers.ParseQuery(text));
    }

    public static WorkflowItems Rows(IEnumerable<KeyValuePair<string, StringValues>> fields)
    {
        var row = fields.ToDictionary(f => f.Key, f => f.Value.Count > 1 ? f.Value.Select(v => (object?)v).ToList() : (object?)f.Value.ToString());
        return row.Count == 0 ? new WorkflowItems() : WorkflowItems.FromRows([row]);
    }
}
