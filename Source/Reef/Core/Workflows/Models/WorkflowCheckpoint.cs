namespace Reef.Core.Workflows.Models;

// Everything a paused run needs to continue after a restart
public class WorkflowCheckpoint
{
    public required WorkflowDocument Workflow { get; init; }
    public required string TriggerNodeId { get; init; }
    public required CheckpointStep Paused { get; init; }
    public List<CheckpointStep> Pending { get; init; } = [];
    public List<CheckpointStep> Waiting { get; init; } = [];
    public Dictionary<string, Dictionary<string, WorkflowItems>> Latest { get; init; } = [];
    public Dictionary<string, int> Passes { get; init; } = [];
    public Dictionary<string, Dictionary<string, object>> States { get; init; } = [];
    // Missing in a run that paused before Reef saved it
    public CheckpointRows? Rows { get; set; }
    public Dictionary<string, byte[]> Files { get; init; } = [];
}
