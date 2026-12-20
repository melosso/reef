using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reef.Core.PublicIds;
using Reef.Core.Workflows.Engine;

namespace Reef.Core.Mcp;

public sealed class McpExecutionTools(McpAccess access, PublicIdMap ids, WorkflowRunStore runs)
{
    private const int Recent = 20;

    [McpServerTool(Name = "list_executions", ReadOnly = true), Description("List the last 20 runs of a shared workflow, newest first.")]
    public async Task<object> ListExecutions(string workflowId, CancellationToken ct) =>
        (await runs.ListAsync(await access.SharedAsync(workflowId, ct), Recent, ct))
            .Select(r => new { executionId = ids.ToUlid("WorkflowExecutions", r.Id), r.Status, r.TriggerNodeId, r.StartedAt, r.CompletedAt, error = r.ErrorMessage }).ToArray();

    [McpServerTool(Name = "get_execution", ReadOnly = true), Description("Read a run step by step: status, row count, error, and a sample of the input and output rows of every step.")]
    public async Task<object> GetExecution(string executionId, CancellationToken ct)
    {
        var run = ids.TryToId("WorkflowExecutions", executionId, out var id) ? await runs.GetAsync((int)id, ct) : null;
        if (run is null)
            throw new McpException("Execution not found");
        await access.SharedAsync(ids.ToUlid("Workflows", run.WorkflowId) ?? "", ct);
        return new
        {
            executionId,
            run.Status,
            run.StartedAt,
            run.CompletedAt,
            error = run.ErrorMessage,
            steps = run.Nodes.Select(n => new
            {
                stepId = n.NodeId,
                n.Iteration,
                n.Status,
                n.RowCount,
                error = n.ErrorMessage,
                input = Parse(n.InputSampleJson),
                output = Parse(n.OutputSampleJson)
            })
        };
    }

    private static JsonNode? Parse(string? json) => json is null ? null : JsonNode.Parse(json);
}
