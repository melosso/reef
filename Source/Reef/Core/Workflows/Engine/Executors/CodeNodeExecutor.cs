using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class CodeNodeExecutor : INodeExecutor
{
    private const int DefaultTimeout = 30;

    public IReadOnlyCollection<string> Types { get; } = ["code"];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var input = context.Input;
        var timeout = int.TryParse(NodeConfig.Text(context.Config, "TimeoutSeconds"), out var seconds) && seconds > 0 ? seconds : DefaultTimeout;
        var made = await Task.Run(() => CodeSandbox.Run(NodeConfig.Text(context.Config, "Code"), input.Items, timeout, ct), ct);
        var rows = made.Select(row => row.Source is { } source && source >= 0 && source < input.Items.Count ? context.Origins.Link(row.Values, input.Items[source]) : row.Values).ToList();
        return NodeResult.Main(input.WithRows(rows, WorkflowColumn.Infer(rows)));
    }
}
