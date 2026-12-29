using System.Collections;
using System.Text.Json;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class SplitOutNodeExecutor : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["splitout"];

    public Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var field = NodeConfig.Text(context.Config, "Field");
        var target = NodeConfig.Text(context.Config, "DestinationField");
        var include = NodeConfig.Text(context.Config, "Include");
        var selected = NodeConfig.Text(context.Config, "IncludeFields").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var name = target.Length > 0 ? target : field.Split('.')[^1];
        var alone = include is not ("All" or "Selected");

        var found = false;
        var rows = new List<Dictionary<string, object?>>();
        foreach (var row in context.Input.Items)
        {
            if (RowValues.Get(row, field) is not { } value)
                continue;
            found = true;
            foreach (var element in Elements(value))
            {
                if (alone && target.Length == 0 && element is IDictionary<string, object?> item)
                    rows.Add(context.Origins.Link(new(item), row));
                else
                    rows.Add(context.Origins.Link(new(row.Where(c => c.Key != field && (include == "All" || include == "Selected" && selected.Contains(c.Key)))) { [name] = element }, row));
            }
        }
        var missing = !found && context.Input.Items.FirstOrDefault() is { } first
            ? $"{field} is not in any row, the first row has {string.Join(", ", first.Keys)}"
            : null;
        return Task.FromResult(new NodeResult { Outputs = { [WorkflowPorts.Main] = WorkflowItems.FromRows(rows).WithFiles(context.Input.Files) }, Warning = missing });
    }

    // Database columns hold a list as json text
    private static IEnumerable<object?> Elements(object value) => value switch
    {
        string text when text.TrimStart().StartsWith('[') && Parse(text) is { } list => list,
        IDictionary<string, object?> map => map.Values,
        IList list and not byte[] => list.Cast<object?>(),
        _ => [value]
    };

    private static List<object?>? Parse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return JsonItems.Value(document.RootElement) as List<object?>;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
