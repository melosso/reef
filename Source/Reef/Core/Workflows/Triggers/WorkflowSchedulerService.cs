using Serilog;

namespace Reef.Core.Workflows.Triggers;

public class WorkflowSchedulerService(WorkflowScheduler scheduler, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = Math.Clamp(configuration.GetValue("Reef:Scheduler:CheckIntervalSeconds", 60), 10, 3600);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        var checks = new List<Task>();
        try
        {
            // Checks run without awaiting earlier checks
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                checks.RemoveAll(c => c.IsCompleted);
                checks.Add(CheckAsync(stoppingToken));
            }
        }
        finally
        {
            await Task.WhenAll(checks);
        }
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        try
        {
            await scheduler.RunDueAsync(DateTime.UtcNow, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Workflow scheduler failed");
        }
    }
}
