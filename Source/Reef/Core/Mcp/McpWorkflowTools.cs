using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reef.Core.PublicIds;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;

namespace Reef.Core.Mcp;

public sealed class McpWorkflowTools(McpSettingsStore store, McpAccess access, PublicIdMap ids, WorkflowService workflows, WorkflowIds workflowIds, WorkflowEngine engine)
{
    [McpServerTool(Name = "list_workflows", ReadOnly = true), Description("List the IDs, names and state of workflows shared over MCP.")]
    public async Task<object> ListWorkflows(CancellationToken ct)
    {
        var settings = await store.ReadAsync(ct);
        return (await workflows.ListAsync(ct)).Select(w => new { id = ids.ToUlid("Workflows", w.Id!.Value), w.Name, w.Active })
            .Where(w => w.id is not null && settings.Shares(w.id)).ToArray();
    }

    [McpServerTool(Name = "get_workflow", ReadOnly = true), Description("Read the steps, settings and connections of a shared workflow. Secrets are masked, leave a masked value as it is to keep the secret.")]
    public async Task<object> GetWorkflow(string workflowId, CancellationToken ct)
    {
        var id = await access.SharedAsync(workflowId, ct);
        return access.Public(workflowIds.ToPublic(await workflows.GetAsync(id, ct) ?? throw new McpException("Workflow not found")));
    }

    [McpServerTool(Name = "run_workflow"), Description("Run a shared workflow for real: it sends, writes and delivers. Returns when the run ends or waits for approval. Read the steps with get_execution.")]
    public async Task<object> RunWorkflow(string workflowId,
        [Description("Step id of the trigger to start from. Leave out to use the manual or schedule trigger")] string? triggerId = null,
        [Description("Rows the trigger passes on, an object or a list of objects. A webhook trigger receives them as its request body")] JsonElement? rows = null,
        CancellationToken ct = default)
    {
        var id = await access.SharedAsync(workflowId, ct);
        await access.AuditAsync(id, "MCP run requested");
        try
        {
            var run = await engine.RunAsync(id, triggerId, rows is { } body ? JsonItems.From(body) : null, CancellationToken.None);
            return new { executionId = ids.ToUlid("WorkflowExecutions", run.Id), run.Status, error = run.ErrorMessage };
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        {
            throw new McpException(ex.Message);
        }
    }
}
