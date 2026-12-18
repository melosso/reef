using System.Text.Json;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class ApprovalNodeExecutor : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = [WorkflowNodeCatalog.Approval];

    public Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var request = new ApprovalRequest
        {
            Title = Or(NodeConfig.Text(config, "Title"), context.Node.Name ?? "Approval"),
            Message = NodeConfig.Text(config, "Message") is { Length: > 0 } message ? message : null,
            ApproveLabel = Or(NodeConfig.Text(config, "ApproveLabel"), "Approve"),
            RejectLabel = Or(NodeConfig.Text(config, "RejectLabel"), "Reject"),
            AllowReject = NodeConfig.Text(config, "Decision") != WorkflowNodeCatalog.ApproveOnly,
            HideRows = NodeConfig.Flag(config, "HideRows"),
            ApproverRoles = Roles(NodeConfig.Text(config, "ApproverRoles"))
        };
        return Task.FromResult(new NodeResult { Hold = request, Outputs = { [WorkflowNodeCatalog.Approved] = context.Input } });
    }

    private static string Or(string text, string fallback) => text.Trim() is { Length: > 0 } value ? value : fallback;

    private static List<string> Roles(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            throw new NodeExecutionException("Approver roles must be a JSON list of role names, like [\"Admin\"]");
        }
    }
}
