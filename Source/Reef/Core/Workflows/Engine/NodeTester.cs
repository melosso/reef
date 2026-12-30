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

    // A person starts this test and confirms it, so the command really runs
    public async Task<NodeResult> TestWithCommandsAsync(WorkflowDocument workflow, string nodeId, WorkflowItems input, CancellationToken ct)
    {
        using var folder = new TestFolder();
        return await TestAsync(workflow, nodeId, input, folder, ct, allowCommands: true);
    }

    // Tests skip run commits. The caller keeps the folder while later steps read its files
    public async Task<NodeResult> TestAsync(WorkflowDocument workflow, string nodeId, WorkflowItems input, TestFolder folder, CancellationToken ct, bool allowCommands = false)
    {
        var node = workflow.Nodes.FirstOrDefault(n => n.Id == nodeId) ?? throw new KeyNotFoundException($"Step '{nodeId}' not found");
        Check(node, allowCommands);
        foreach (var tool in node.Type == WorkflowNodeCatalog.Agent ? AgentTools.Of(workflow, nodeId) : [])
            Check(tool, false);

        var context = new NodeContext
        {
            Workflow = workflow,
            Node = node,
            ExecutionId = 0,
            WorkFolder = folder.Path,
            Config = node.Config ?? new JsonObject(),
            Inputs = new() { [WorkflowPorts.Main] = input },
            Scope = new ExpressionScope(workflow, 0, new Dictionary<string, Dictionary<string, WorkflowItems>>(), 0)
        };
        var calls = 0;
        return await invoker.InvokeAsync(context with
        {
            RunTool = (tool, row, token) => invoker.InvokeAsync(context.ForTool(tool, new() { [WorkflowPorts.Main] = row }, calls++), token)
        }, ct);
    }

    private static void Check(WorkflowNode node, bool allowCommands)
    {
        var definition = WorkflowNodeCatalog.Catalog.Find(node.Type);
        if (definition is null || (FullRunOnly.Contains(definition.Group) && !(allowCommands && node.Type is "command" or "ssh")))
            throw new InvalidOperationException($"{definition?.Label ?? node.Type} sends or changes data and runs only in a full run");
        if (node.Type == "fetch" && node.Config is { } config && NodeConfig.Text(config, "From") == "Http" && ChangingMethods.Contains(NodeConfig.Text(config, "Method")))
            throw new InvalidOperationException($"A {NodeConfig.Text(config, "Method")} request changes data and runs only in a full run");
    }
}
