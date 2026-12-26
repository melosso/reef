using System.Text.Json.Nodes;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class SortNodeExecutor : INodeExecutor
{
    private static readonly IComparer<string> Values = Comparer<string>.Create(RowValues.Compare);

    public IReadOnlyCollection<string> Types { get; } = ["sort"];

    public Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var rows = context.Input.Items.OrderBy(_ => 0);
        foreach (var rule in (context.Config["Columns"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var column = NodeConfig.Text(rule, "column").Trim();
            string Key(Dictionary<string, object?> row) => RowValues.Text(RowValues.Get(row, column));
            rows = NodeConfig.Flag(rule, "descending") ? rows.ThenByDescending(Key, Values) : rows.ThenBy(Key, Values);
        }
        return Task.FromResult(NodeResult.Main(context.Input.WithRows(rows)));
    }
}
