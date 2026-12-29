using System.Text.Json.Serialization;

namespace Reef.Core.Workflows.Models;

public class WorkflowExecution
{
    public int Id { get; set; }
    public int WorkflowId { get; set; }
    public int WorkflowVersion { get; set; }
    public string TriggerNodeId { get; set; } = "";
    [JsonIgnore]
    public string? TriggerJson { get; set; }
    public bool HasRequest => TriggerJson is not null;
    public string Status { get; set; } = WorkflowRunStatus.Running;
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ErrorMessage { get; set; }
    // A person stopped this run
    [JsonIgnore]
    public bool Stopped { get; set; }
    public string? WorkflowName { get; set; }
    public List<NodeRun> Nodes { get; set; } = new();
}
