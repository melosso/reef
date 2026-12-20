using System.Text.Json.Serialization;

namespace Reef.Core.Workflows.Models;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record WorkflowPayload(
    List<WorkflowNode> Nodes,
    List<WorkflowEdge> Edges,
    List<WorkflowNote> Notes,
    int MaxPasses,
    bool Active)
{
    internal const int CurrentSchema = 1;

    public int SchemaVersion { get; init; } = CurrentSchema;

    public static WorkflowPayload From(WorkflowDocument document) =>
        new(document.Nodes, document.Edges, document.Notes, document.MaxPasses, document.Active);
}
