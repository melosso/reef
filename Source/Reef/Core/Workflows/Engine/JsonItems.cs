using System.Globalization;
using System.Text.Json;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

// Array becomes one item per element, nested values stay nested and numbers outside double range stay text
public static class JsonItems
{
    public static async Task<WorkflowItems> ReadAsync(Stream body, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await body.CopyToAsync(buffer, ct);
        if (buffer.Length == 0)
            return new WorkflowItems();
        buffer.Position = 0;
        using var document = await JsonDocument.ParseAsync(buffer, cancellationToken: ct);
        return From(document.RootElement);
    }

    public static WorkflowItems From(JsonElement root) => WorkflowItems.FromRows(root.ValueKind == JsonValueKind.Array
        ? root.EnumerateArray().Select(Item)
        : [Item(root)]);

    private static Dictionary<string, object?> Item(JsonElement element) => element.ValueKind == JsonValueKind.Object
        ? element.EnumerateObject().ToDictionary(p => p.Name, p => Value(p.Value))
        : new() { ["value"] = Value(element) };

    public static object? Value(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => Value(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Select(Value).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var whole) ? whole : Number(element.GetRawText()),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    // TryGetDecimal throws on large exponents, so parse the raw text
    private static object Number(string raw) =>
        decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact) ? exact
        : double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var wide) && double.IsFinite(wide) ? wide
        : raw;
}
