using System.Text.Json.Nodes;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class SetNodeExecutor : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["set"];

    public Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var fields = (context.Config["Fields"] as JsonArray ?? []).OfType<JsonObject>().Select(f => (Name: NodeConfig.Text(f, "name").Trim(), Value: NodeConfig.Text(f, "value"))).ToList();
        var keep = context.Config["KeepOtherColumns"]?.GetValueKind() != System.Text.Json.JsonValueKind.False;
        var rows = context.Input.Items.Select((row, index) =>
        {
            var scope = context.Scope with { Item = row, ItemIndex = index };
            var result = keep ? new Dictionary<string, object?>(row, row.Comparer) : [];
            foreach (var (name, value) in fields)
                result[name] = WorkflowExpressions.Value(value, name, scope);
            return context.Origins.Link(result, row);
        }).ToList();
        return Task.FromResult(NodeResult.Main(context.Input.WithRows(rows, WorkflowColumn.Infer(rows))));
    }
}
