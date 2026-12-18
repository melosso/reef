using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reef.Core.Workflows.Models;

public class WorkflowHold
{
    [JsonIgnore]
    public int Id { get; set; }
    public string Guid { get; set; } = System.Guid.NewGuid().ToString();
    public int WorkflowExecutionId { get; set; }
    public int WorkflowId { get; set; }
    public string? WorkflowName { get; set; }
    public string NodeId { get; set; } = "";
    public string StepName { get; set; } = "";
    public int RowCount { get; set; }
    [JsonIgnore]
    public string RequestJson { get; set; } = "{}";
    public ApprovalRequest Request => JsonSerializer.Deserialize<ApprovalRequest>(RequestJson, JsonSerializerOptions.Web) ?? new();
    public string Status { get; set; } = WorkflowHoldStatus.Pending;
    public DateTime CreatedAt { get; set; }
    public string? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    [JsonIgnore]
    public string Payload { get; set; } = "";
}
