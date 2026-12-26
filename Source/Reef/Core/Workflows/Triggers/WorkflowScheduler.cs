using System.Collections.Concurrent;
using NCrontab;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Serilog;

namespace Reef.Core.Workflows.Triggers;

public sealed class WorkflowScheduler(IServiceScopeFactory scopes, WorkflowRunStore runs)
{
    private const int MaxParallel = 4;
    private readonly SemaphoreSlim _slots = new(MaxParallel);
    private readonly ConcurrentDictionary<int, bool> _busy = new();

    // Overlapping checks skip busy workflows
    public async Task<int> RunDueAsync(DateTime now, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var due = await scope.ServiceProvider.GetRequiredService<WorkflowService>().ListAsync(ct);
        return (await Task.WhenAll(due.Where(w => w is { Active: true, Id: not null }).Select(w => RunDueAsync(w, now, ct)))).Sum();
    }

    private async Task<int> RunDueAsync(WorkflowDocument workflow, DateTime now, CancellationToken ct)
    {
        var id = workflow.Id!.Value;
        if (!workflow.Nodes.Any(n => n.Type == "schedule" && !n.Disabled) || !_busy.TryAdd(id, true))
            return 0;
        var started = 0;
        try
        {
            await _slots.WaitAsync(ct);
            try
            {
                foreach (var trigger in workflow.Nodes.Where(n => n.Type == "schedule" && !n.Disabled))
                {
                    var last = await runs.LastStartedAsync(id, trigger.Id, ct) ?? workflow.UpdatedAt ?? now;
                    if (Next(trigger, last) is not { } next || next > now || await runs.IsRunningAsync(id, ct))
                        continue;
                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().RunAsync(id, trigger.Id, ct: ct);
                        started++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log.Error(ex, "Scheduled workflow {WorkflowId} could not start", id);
                    }
                }
            }
            finally
            {
                _slots.Release();
            }
        }
        finally
        {
            _busy.TryRemove(id, out _);
        }
        return started;
    }

    public async Task<List<(WorkflowDocument Workflow, DateTime Next)>> UpcomingAsync(DateTime now, DateTime until, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var upcoming = new List<(WorkflowDocument, DateTime)>();
        foreach (var workflow in (await scope.ServiceProvider.GetRequiredService<WorkflowService>().ListAsync(ct)).Where(w => w.Active && w.Id is not null))
        {
            foreach (var trigger in workflow.Nodes.Where(n => n.Type == "schedule" && !n.Disabled))
            {
                var last = await runs.LastStartedAsync(workflow.Id!.Value, trigger.Id, ct) ?? workflow.UpdatedAt ?? now;
                if (Next(trigger, last) is { } next && next <= until)
                    upcoming.Add((workflow, next < now ? now : next));
            }
        }
        return upcoming;
    }

    private static DateTime? Next(WorkflowNode trigger, DateTime last)
    {
        var config = trigger.Config ?? new();
        if (NodeConfig.Text(config, "Repeat") == "Interval")
            return int.TryParse(NodeConfig.Text(config, "EveryMinutes"), out var minutes) && minutes > 0 ? last.AddMinutes(minutes) : null;
        return CrontabSchedule.TryParse(NodeConfig.Text(config, "Cron"))?.GetNextOccurrence(last);
    }
}
