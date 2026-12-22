using Serilog.Events;

namespace Reef.Core.Models;

public sealed record ApplicationLogEntry(
    int Line, string? Timestamp, string? Level, LogEventLevel? Severity, string Message, string? Details,
    string? FileName = null, string? WorkflowId = null, string? ExecutionId = null, string? EventName = null, string? NodeId = null);
