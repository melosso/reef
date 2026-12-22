namespace Reef.Core.Models;

public sealed record ApplicationLogFilter(int? Hours, string? WorkflowId, string? ExecutionId);
