namespace Reef.Core.Workflows.Models;

// Missing port skips downstream nodes
public class NodeResult
{
    public Dictionary<string, WorkflowItems> Outputs { get; init; } = new();
    public StepActivity? Activity { get; init; }
    public string? Warning { get; init; }
    public bool RowsFailed { get; init; }
    public ApprovalRequest? Hold { get; init; }
    public Func<Task>? OnRunSuccess { get; init; }
    public Func<Task>? OnRunFailure { get; init; }

    public static NodeResult Main(WorkflowItems items, StepActivity? activity = null) =>
        new() { Outputs = { [WorkflowPorts.Main] = items }, Activity = activity };
}
