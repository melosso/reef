using System.Collections;
using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class MappingNodeExecutor : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["mapping"];

    public Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var mappings = ImportRows.ParseColumnMappings(context.Config["Columns"]?.ToJsonString());
        var keepOthers = NodeConfig.Flag(context.Config, "AutoMap");
        var mapped = mappings.Select(m => m.SourceColumn).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = context.Input.Items.Select(row =>
        {
            var result = ImportRows.ApplyColumnMapping(WithPaths(row, mappings), mappings, false, false, []) ?? [];
            if (keepOthers)
                foreach (var (column, value) in row.Where(c => !mapped.Contains(c.Key)))
                    result.TryAdd(column, value);
            return result;
        }).Where(r => r.Count > 0).ToList();

        var columns = mappings.Select(m => new WorkflowColumn(m.TargetColumn, string.IsNullOrWhiteSpace(m.DataType) ? "string" : m.DataType)).DistinctBy(c => c.Name).ToList();
        if (keepOthers)
            columns.AddRange(context.Input.Columns.Where(c => !mapped.Contains(c.Name)));
        return Task.FromResult(NodeResult.Main(WorkflowItems.FromRows(rows, columns)));
    }

    // Source name.first reads a nested value
    private static Dictionary<string, object?> WithPaths(Dictionary<string, object?> row, List<ImportColumnMapping> mappings)
    {
        var paths = mappings.Where(m => m.SourceColumn.Contains('.') && !row.ContainsKey(m.SourceColumn)).ToList();
        if (paths.Count == 0)
            return row;
        var copy = new Dictionary<string, object?>(row, row.Comparer);
        foreach (var mapping in paths)
            copy[mapping.SourceColumn] = mapping.SourceColumn.Split('.').Aggregate((object?)row, Step);
        return copy;
    }

    private static object? Step(object? value, string key) => value switch
    {
        IDictionary<string, object?> map => map.TryGetValue(key, out var next) ? next : null,
        IList list when int.TryParse(key, out var index) && index >= 0 && index < list.Count => list[index],
        _ => null
    };
}
