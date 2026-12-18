using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class ApprovalNodeExecutor : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = [WorkflowNodeCatalog.Approval];

    public Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct) =>
        Task.FromResult(new NodeResult { Hold = true, Outputs = { [WorkflowNodeCatalog.Approved] = context.Input } });
}
