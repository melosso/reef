using Reef.Core.Workflows.Engine;

namespace Reef.Core.Workflows.Models;

public class WorkflowRunState
{
    public required WorkflowDocument Workflow { get; init; }
    public required WorkflowExecution Run { get; init; }
    public required WorkflowGraph Graph { get; init; }
    public required string TriggerNodeId { get; init; }
    public LinkedList<PendingNode> Pending { get; init; } = new();
    public List<PendingNode> Waiting { get; init; } = new();
    public Dictionary<string, Dictionary<string, WorkflowItems>> Latest { get; init; } = new();
    public Dictionary<string, Dictionary<string, object>> States { get; init; } = new();
    public Dictionary<string, int> Passes { get; init; } = new();
    public required RowOrigins Origins { get; init; }
    public List<FailedRow> Failures { get; init; } = new();
    // Saved at an earlier pause
    public List<SyncReservation> Reserved { get; init; } = [];
    // Made since the last pause
    public List<SyncReservation> Reservations { get; } = [];
}
