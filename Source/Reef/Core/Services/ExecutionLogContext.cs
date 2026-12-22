using System.Diagnostics;
using Reef.Core.PublicIds;
using Reef.Core.Workflows.Models;
using Serilog;
using Serilog.Context;
using Serilog.Core.Enrichers;

namespace Reef.Core.Services;

public sealed class ExecutionLogContext(PublicIdMap ids)
{
    public IDisposable Run(WorkflowExecution run)
    {
        var workflow = ids.ToUlid("Workflows", run.WorkflowId);
        var execution = ids.ToUlid("WorkflowExecutions", run.Id);
        return LogContext.Push(
            new PropertyEnricher("TraceId", (Activity.Current?.TraceId ?? ActivityTraceId.CreateRandom()).ToString()),
            new PropertyEnricher("WorkflowId", workflow),
            new PropertyEnricher("ExecutionId", execution),
            new PropertyEnricher("RunTag", $"[Run {execution}] "));
    }

    public static IDisposable Node(WorkflowNode node, int pass) => LogContext.Push(
        new PropertyEnricher("NodeId", node.Id),
        new PropertyEnricher("NodeType", node.Type),
        new PropertyEnricher("Pass", pass),
        new PropertyEnricher("NodeTag", $"[{node.Id}] "));

    public static Serilog.ILogger Event(string name) => Log.ForContext("EventName", name);
}
