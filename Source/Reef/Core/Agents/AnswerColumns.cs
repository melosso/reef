using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.Agents.Models;
using Reef.Core.Nodes;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Agents;

// Output columns of an agent: their JSON schema, and the row read from the answer
public static class AnswerColumns
{
    public const string Key = "OutputColumns";
    public const string Whole = "int";
    public const string Decimal = "decimal";
    public const string YesNo = "bool";

    public static List<AnswerColumn> Of(JsonObject config) => ConfigPath.Get(config, Key) is JsonArray rows
        ? [.. rows.OfType<JsonObject>().Select(r => new AnswerColumn(NodeConfig.Text(r, "name").Trim(), NodeConfig.Text(r, "type"), NodeConfig.Text(r, "description")))]
        : [];

    // Null stays allowed: without it, a model invents values that it does not know
    public static JsonElement Schema(List<AnswerColumn> columns) => JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = columns.ToDictionary(c => c.Name, c => new { type = new[] { JsonType(c.Type), "null" }, description = c.Description.Length > 0 ? c.Description : c.Name }),
        required = columns.Select(c => c.Name),
        additionalProperties = false
    });

    public static (Dictionary<string, object?>? Row, string Error) Read(string text, List<AnswerColumn> columns)
    {
        // Some models put the object in a code block
        var (start, end) = (text.IndexOf('{'), text.LastIndexOf('}'));
        if (start < 0 || end < start)
            return (null, "the answer is not a JSON object");
        try
        {
            using var document = JsonDocument.Parse(text[start..(end + 1)]);
            var row = new Dictionary<string, object?>();
            foreach (var column in columns)
            {
                if (!document.RootElement.TryGetProperty(column.Name, out var value))
                    return (null, $"column {column.Name} is missing");
                if (!Matches(value, column.Type))
                    return (null, $"column {column.Name} is not of type {JsonType(column.Type)}");
                row[column.Name] = JsonItems.Value(value) is long whole && column.Type == Decimal ? (decimal)whole : JsonItems.Value(value);
            }
            return (row, "");
        }
        catch (JsonException)
        {
            return (null, "the answer is not valid JSON");
        }
    }

    // An empty value has no type of its own
    public static List<WorkflowColumn> Typed(Dictionary<string, object?> row, List<AnswerColumn> columns) =>
        [.. WorkflowColumn.Infer([row]).Select(c => columns.Find(d => d.Name == c.Name) is { Type.Length: > 0 } column ? c with { Type = column.Type } : c)];

    private static bool Matches(JsonElement value, string type) => value.ValueKind == JsonValueKind.Null || type switch
    {
        Whole => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        Decimal => value.ValueKind == JsonValueKind.Number,
        YesNo => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        _ => value.ValueKind == JsonValueKind.String
    };

    private static string JsonType(string type) => type switch { Whole => "integer", Decimal => "number", YesNo => "boolean", _ => "string" };
}
