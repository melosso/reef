using Reef.Core.Agents;
using Reef.Core.Mcp;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

// Picks the earlier steps a test must run because their result is missing or out of date
public class StepTestPlan
{
    private const string ChangesData = "can change data";
    private readonly WorkflowDocument _workflow;
    private readonly WorkflowGraph _graph;
    private readonly HashSet<string> _known;
    private readonly HashSet<string> _changed;
    private readonly Dictionary<string, bool> _needed = [];

    public StepTestPlan(WorkflowDocument workflow, string nodeId, IEnumerable<string> known, IEnumerable<string> changed)
    {
        _workflow = workflow;
        _graph = new WorkflowGraph(workflow, nodeId);
        _known = [.. known];
        _changed = [.. changed];
        Target = _graph.Nodes.GetValueOrDefault(nodeId) ?? throw new KeyNotFoundException($"Step '{nodeId}' not found");
        _needed[nodeId] = false;
        foreach (var parent in Parents(nodeId))
            Collect(parent);
    }

    public WorkflowNode Target { get; }
    public List<WorkflowNode> Runs { get; } = [];
    // Results that are out of date but come from steps a test must not run
    public List<WorkflowNode> Outdated { get; } = [];

    public IEnumerable<WorkflowEdge> Incoming(string nodeId) =>
        _workflow.Edges.Where(e => e.To == nodeId && _graph.Nodes.ContainsKey(e.From) && !AgentTools.IsToolEdge(e, _graph.Nodes));

    public bool IsTrigger(string nodeId) => WorkflowNodeCatalog.Catalog.Find(_graph.Nodes[nodeId].Type)?.Group == WorkflowNodeGroups.Triggers;

    private IEnumerable<WorkflowNode> Parents(string nodeId) => Incoming(nodeId).Select(e => _graph.Nodes[e.From]).Distinct();

    private void Collect(WorkflowNode node)
    {
        if (!Needs(node) || Runs.Contains(node))
            return;
        if (Blocked(node) is { } reason)
        {
            var next = reason == ChangesData && NodeTester.Problem(_workflow, node, allowCommands: true) is null ? "Test that step first" : "Run the workflow first";
            throw new InvalidOperationException($"{WorkflowEngine.Title(node)} {reason} and has no result to reuse. {next}");
        }
        foreach (var parent in Parents(node.Id))
            Collect(parent);
        Runs.Add(node);
    }

    private bool Needs(WorkflowNode node)
    {
        if (_needed.TryGetValue(node.Id, out var needed))
            return needed;
        _needed[node.Id] = false;
        if (IsTrigger(node.Id))
            return false;
        var known = _known.Contains(node.Id);
        var outdated = _changed.Contains(node.Id) || Parents(node.Id).Any(Needs);
        if (known && outdated && Blocked(node) is not null)
        {
            Outdated.Add(node);
            return false;
        }
        return _needed[node.Id] = !known || outdated;
    }

    private string? Blocked(WorkflowNode node) =>
        node.Disabled ? null
        : node.Type == WorkflowNodeCatalog.Loop || _graph.From(node.Id).Any(e => _graph.Reaches(e.To, node.Id)) ? "is part of a loop"
        : node.Type == WorkflowNodeCatalog.Approval ? "waits for an approval"
        : (NodeTester.Problem(_workflow, node, allowCommands: false) ?? McpStepTestGuard.Problem(_workflow, node.Id)) is not null ? ChangesData
        : null;
}
