namespace Reef.Core.Workflows.Models;

// Missing port skips downstream nodes
public record NodeResult
{
    public Dictionary<string, WorkflowItems> Outputs { get; init; } = new();
    public StepActivity? Activity { get; init; }
    // How the step sorted its input, shown in place of the main output
    public Dictionary<string, WorkflowItems>? Groups { get; init; }
    public string? Warning { get; init; }
    public bool RowsFailed { get; init; }
    public List<FailedRow> FailedRows { get; init; } = new();
    // Set when the whole step failed and the run continues
    public string? Error { get; init; }
    public ApprovalRequest? Hold { get; init; }
    public Func<Task>? OnRunSuccess { get; init; }
    public Func<Task>? OnRunFailure { get; init; }

    public static NodeResult Main(WorkflowItems items, StepActivity? activity = null) =>
        new() { Outputs = { [WorkflowPorts.Main] = items }, Activity = activity };
}
