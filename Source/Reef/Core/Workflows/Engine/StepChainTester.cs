using System.Text.Json.Nodes;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

// Runs the planned earlier steps in memory and then the tested step
public class StepChainTester(NodeTester tester)
{
    public async Task<StepTest> TestAsync(WorkflowDocument workflow, StepTestPlan plan, Dictionary<string, Dictionary<string, WorkflowItems>> results, WorkflowItems rows, CancellationToken ct)
    {
        using var folder = new TestFolder();
        var replaced = plan.Runs.Append(plan.Target).Select(n => n.Id).ToHashSet();
        var outputs = results.Where(r => !replaced.Contains(r.Key)).ToDictionary();
        var origins = new RowOrigins(tracksSteps: true);
        foreach (var (id, known) in outputs)
            origins.Record(id, known);

        var before = new Dictionary<string, NodeResult>();
        foreach (var node in plan.Runs)
        {
            var result = await RunAsync(node);
            before[node.Id] = result;
            outputs[node.Id] = result.Outputs;
            origins.Record(node.Id, result.Outputs);
        }

        var inputs = Inputs(plan, plan.Target, outputs);
        // A step in a loop has its input rows but no matching result of the step before it
        if (plan.Runs.Count == 0 && inputs.Values.All(i => i.IsEmpty) && !rows.IsEmpty || inputs.Count == 0)
            inputs = new() { [WorkflowPorts.Main] = plan.Runs.Count == 0 ? rows : new WorkflowItems() };
        var tested = await tester.RunAsync(workflow, plan.Target, inputs, folder, ct, allowCommands: true, outputs, origins);
        return new(tested with { Warning = Warning(tested.Warning, plan.Outdated) }, before);

        async Task<NodeResult> RunAsync(WorkflowNode node)
        {
            var input = Inputs(plan, node, outputs);
            if (plan.Incoming(node.Id).Any())
            {
                // The rows went to another output
                if (input.Count == 0)
                    return new NodeResult();
                var ports = (WorkflowNodeCatalog.Catalog.Find(node.Type)?.OutputPorts(node.Config ?? new JsonObject()) ?? WorkflowPorts.Single).Where(p => p != WorkflowPorts.Error).ToArray();
                var combined = WorkflowItems.Combine(input.Values);
                if (combined.IsEmpty && WorkflowEngine.SkipsWhenEmpty(node))
                    return new NodeResult { Outputs = ports.ToDictionary(p => p, _ => combined) };
                if (node.Disabled || node.Type == "wait")
                    return new NodeResult { Outputs = { [ports.FirstOrDefault() ?? WorkflowPorts.Main] = combined } };
            }
            else
                input = new() { [WorkflowPorts.Main] = new WorkflowItems() };
            try
            {
                var result = await tester.RunAsync(workflow, node, input, folder, ct, allowCommands: false, outputs, origins);
                return result.Hold is null ? result : throw new NodeExecutionException("waits for an approval. Run the workflow first");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                throw new NodeExecutionException($"{WorkflowEngine.Title(node)}: {StepErrors.Message(ex)}");
            }
        }
    }

    private static Dictionary<string, WorkflowItems> Inputs(StepTestPlan plan, WorkflowNode node, Dictionary<string, Dictionary<string, WorkflowItems>> outputs) =>
        plan.Incoming(node.Id)
            .Select(e => (e.ToPort, Items: outputs.TryGetValue(e.From, out var from) ? from.GetValueOrDefault(e.FromPort) : plan.IsTrigger(e.From) ? new WorkflowItems() : null))
            .Where(i => i.Items is not null)
            .GroupBy(i => i.ToPort)
            .ToDictionary(g => g.Key, g => WorkflowItems.Combine(g.Select(i => i.Items!)));

    private static string? Warning(string? warning, List<WorkflowNode> outdated)
    {
        var reused = outdated.Count == 0 ? null : $"Used the earlier result of {string.Join(", ", outdated.Select(WorkflowEngine.Title))}. Run the workflow to update it";
        return string.Join(". ", new[] { warning, reused }.OfType<string>()) is { Length: > 0 } text ? text : null;
    }
}
