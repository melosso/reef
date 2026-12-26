namespace Reef.Core.Workflows.Models;

public static class WorkflowRunStatus
{
    public const string Queued = "Queued";
    public const string Running = "Running";
    public const string Success = "Success";
    // Only on a step, the run it belongs to ends as Success with a message
    public const string Warning = "Warning";
    public const string Failed = "Failed";
    public const string Skipped = "Skipped";
    public const string Waiting = "Waiting";
}
