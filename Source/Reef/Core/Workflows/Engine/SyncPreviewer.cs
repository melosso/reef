using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine.Executors;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

// Runs the steps up to Smart Sync in memory, so rows keep the types that a run hashes
public class SyncPreviewer(NodeTester tester)
{
    public async Task<SyncPreview> PreviewAsync(WorkflowDocument workflow, string nodeId, CancellationToken ct)
    {
        var rows = new WorkflowItems();
        foreach (var step in StepsBefore(workflow, nodeId).Where(n => !n.Disabled))
        {
            var result = await tester.TestAsync(workflow, step.Id, rows, ct);
            rows = result.Outputs.GetValueOrDefault(WorkflowPorts.Main) ?? new WorkflowItems();
            if (rows.Files.Count > 0)
                throw new InvalidOperationException("Steps that read files cannot be checked");
        }
        var groups = (await tester.TestAsync(workflow, nodeId, rows, ct)).Groups!;
        int Count(string name) => groups.GetValueOrDefault(name)?.Items.Count ?? 0;
        return new(Count("new"), Count("changed"), Count("unchanged"), Count(DeltaSyncNodeExecutor.NotMatched), Count(DeltaSyncNodeExecutor.Deleted));
    }

    private static List<WorkflowNode> StepsBefore(WorkflowDocument workflow, string nodeId)
    {
        var steps = new List<WorkflowNode>();
        for (var current = nodeId; ;)
        {
            var sources = workflow.Edges.Where(e => e.To == current)
                .Select(e => (Edge: e, Node: workflow.Nodes.First(n => n.Id == e.From)))
                .Where(s => WorkflowNodeCatalog.Catalog.Find(s.Node.Type)?.Group != WorkflowNodeGroups.Triggers).ToList();
            if (sources.Count == 0)
                return steps;
            if (sources.Count > 1 || sources[0].Edge.FromPort != WorkflowPorts.Main || steps.Contains(sources[0].Node))
                throw new InvalidOperationException("Smart Sync can be checked only after a single chain of steps");
            steps.Insert(0, sources[0].Node);
            current = sources[0].Node.Id;
        }
    }
}
