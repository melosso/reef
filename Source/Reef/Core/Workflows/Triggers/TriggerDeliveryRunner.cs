using System.Text.Json;
using Reef.Core.Services;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Triggers;

// Runs a workflow for a stored delivery
public sealed class TriggerDeliveryRunner(WorkflowService workflows, WorkflowEngine engine, WorkflowRunStore runs, TriggerDeliveryStore deliveries, TriggerRequestReader reader)
{
    private static readonly TimeSpan InactiveWait = TimeSpan.FromMinutes(1);

    public async Task RunQueuedAsync(TriggerDelivery delivery, CancellationToken ct)
    {
        var workflow = await workflows.GetAsync(delivery.WorkflowId, ct);
        if (workflow is { Active: false })
            await deliveries.PostponeAsync(delivery, InactiveWait);
        else
            await RunAsync(delivery, ct);
    }

    public async Task<WorkflowExecution> RunAsync(TriggerDelivery delivery, CancellationToken ct)
    {
        var folder = WebhookUploads.NewFolder();
        try
        {
            var workflow = await workflows.GetAsync(delivery.WorkflowId, ct) ?? throw new KeyNotFoundException("Workflow not found");
            var node = workflow.Nodes.FirstOrDefault(n => n.Id == delivery.NodeId) ?? throw new KeyNotFoundException("The trigger is no longer in the workflow");
            var items = await reader.ReadAsync(deliveries.Request(delivery).ToHttpRequest(), node.Config ?? new(), folder, ct);
            return await FinishAsync(delivery, await engine.RunAsync(delivery.WorkflowId, delivery.NodeId, items, ct, delivery.Id));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or InvalidDataException or KeyNotFoundException)
        {
            // A body that cannot be read fails every time
            return await RefuseAsync(delivery, ex.Message);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    public async Task<WorkflowExecution> FinishAsync(TriggerDelivery delivery, WorkflowExecution run)
    {
        var status = await deliveries.FinishAsync(delivery.Id, run.Status == WorkflowRunStatus.Failed ? run.ErrorMessage ?? "The run failed" : null);
        if (status != TriggerDeliveryStatus.Done)
            ExecutionLogContext.Event(status == TriggerDeliveryStatus.Failed ? "Trigger.Failed" : "Trigger.Retried")
                .Warning("Delivery {DeliveryId} is {Status} after attempt {Attempt}", delivery.Id, status, delivery.Attempts);
        return run;
    }

    private async Task<WorkflowExecution> RefuseAsync(TriggerDelivery delivery, string error)
    {
        var now = DateTime.UtcNow;
        var run = new WorkflowExecution
        {
            WorkflowId = delivery.WorkflowId, TriggerNodeId = delivery.NodeId, TriggerDeliveryId = delivery.Id,
            Status = WorkflowRunStatus.Failed, StartedAt = now, CompletedAt = now, ErrorMessage = error
        };
        run.Id = await runs.StartAsync(run, CancellationToken.None);
        await runs.CompleteAsync(run);
        await deliveries.FinishAsync(delivery.Id, error, canRetry: false);
        ExecutionLogContext.Event("Trigger.Failed").Warning("Delivery {DeliveryId} cannot be read", delivery.Id);
        return run;
    }
}
