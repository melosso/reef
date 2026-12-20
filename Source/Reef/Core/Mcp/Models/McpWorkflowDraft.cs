using System.ComponentModel;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Mcp.Models;

public sealed record McpWorkflowDraft(
    string Name,
    List<WorkflowNode> Nodes,
    List<WorkflowEdge> Edges,
    List<WorkflowNote>? Notes = null,
    int MaxPasses = 1000,
    [property: Description("Version returned by get_workflow. Required for an update")] int Version = 0)
{
    public WorkflowDocument ToDocument() => new() { Name = Name, Nodes = Nodes, Edges = Edges, Notes = Notes ?? [], MaxPasses = MaxPasses, Version = Version };
}
