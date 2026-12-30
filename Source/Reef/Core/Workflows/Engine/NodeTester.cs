using System.Text.Json.Nodes;
using Reef.Core.Agents;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

public class NodeTester(WorkflowService workflows, NodeInvoker invoker)
{
    private static readonly string[] FullRunOnly = [WorkflowNodeGroups.Deliver, WorkflowNodeGroups.Hooks];
    // POST stays allowed, many APIs search with it
    private static readonly string[] ChangingMethods = ["PUT", "PATCH", "DELETE"];

    public async Task<NodeResult> TestAsync(int workflowId, string nodeId, WorkflowItems input, CancellationToken ct) =>
        await TestAsync(await workflows.GetAsync(workflowId, ct) ?? throw new KeyNotFoundException("Workflow not found"), nodeId, input, ct);

    public async Task<NodeResult> TestAsync(WorkflowDocument workflow, string nodeId, WorkflowItems input, CancellationToken ct)
    {
        using var folder = new TestFolder();
        return await TestAsync(workflow, nodeId, input, folder, ct);
    }

    // Tests skip run commits. The caller keeps the folder while later steps read its files
    public async Task<NodeResult> TestAsync(WorkflowDocument workflow, string nodeId, WorkflowItems input, TestFolder folder, CancellationToken ct)
    {
        var node = workflow.Nodes.FirstOrDefault(n => n.Id == nodeId) ?? throw new KeyNotFoundException($"Step '{nodeId}' not found");
        return await RunAsync(workflow, node, new() { [WorkflowPorts.Main] = input }, folder, ct, allowCommands: false);
    }

    // Commands run only for a person who confirmed the test
    public async Task<NodeResult> RunAsync(WorkflowDocument workflow, WorkflowNode node, Dictionary<string, WorkflowItems> inputs, TestFolder folder, CancellationToken ct, bool allowCommands,
        Dictionary<string, Dictionary<string, WorkflowItems>>? outputs = null, RowOrigins? origins = null)
    {
        if (Problem(workflow, node, allowCommands) is { } problem)
            throw new InvalidOperationException(problem);

        origins ??= new RowOrigins();
        var context = new NodeContext
        {
            Workflow = workflow,
            Node = node,
            ExecutionId = 0,
            WorkFolder = folder.Path,
            Config = node.Config ?? new JsonObject(),
            Inputs = inputs,
            Origins = origins,
            Scope = new ExpressionScope(workflow, 0, outputs ?? [], 0, Origins: origins)
        };
        var calls = 0;
        return await invoker.InvokeAsync(context with
        {
            RunTool = (tool, row, token) => invoker.InvokeAsync(context.ForTool(tool, new() { [WorkflowPorts.Main] = row }, calls++), token)
        }, ct);
    }

    // The reason a test must not run this step
    public static string? Problem(WorkflowDocument workflow, WorkflowNode node, bool allowCommands) =>
        Problem(node, allowCommands) ?? (node.Type == WorkflowNodeCatalog.Agent ? AgentTools.Of(workflow, node.Id) : []).Select(tool => Problem(tool, false)).FirstOrDefault(p => p is not null);

    private static string? Problem(WorkflowNode node, bool allowCommands)
    {
        var definition = WorkflowNodeCatalog.Catalog.Find(node.Type);
        if (definition is null || (FullRunOnly.Contains(definition.Group) && !(allowCommands && node.Type is "command" or "ssh")))
            return $"{definition?.Label ?? node.Type} sends or changes data and runs only in a full run";
        if (node.Type == "fetch" && node.Config is { } config && NodeConfig.Text(config, "From") == "Http" && ChangingMethods.Contains(NodeConfig.Text(config, "Method")))
            return $"A {NodeConfig.Text(config, "Method")} request changes data and runs only in a full run";
        return null;
    }
}
