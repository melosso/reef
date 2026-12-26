using System.Globalization;
using System.Text.Json.Nodes;
using Reef.Core.Messaging;
using Reef.Core.Messaging.Exceptions;
using Reef.Core.PublicIds;
using Reef.Core.Services;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Serilog;

namespace Reef.Core.Workflows.Triggers;

// Runs a workflow for a stored delivery
public sealed class TriggerDeliveryRunner(WorkflowService workflows, WorkflowEngine engine, WorkflowRunStore runs, TriggerDeliveryStore deliveries, TriggerRequestReader reader,
    ConnectionService connections, MessageBrokers brokers, PublicIdMap ids)
{
    public const string MessageKey = "message-key";
    public const string MessageId = "message-id";
    private static readonly TimeSpan InactiveWait = TimeSpan.FromMinutes(1);

    public async Task RunQueuedAsync(TriggerDelivery delivery, CancellationToken ct)
    {
        var workflow = await workflows.GetAsync(delivery.WorkflowId, ct);
        if (workflow is { Active: false })
        {
            await deliveries.PostponeAsync(delivery, InactiveWait);
            return;
        }
        var run = await RunAsync(delivery, ct);
        if (run.Status == WorkflowRunStatus.Failed && workflow?.Nodes.FirstOrDefault(n => n.Id == delivery.NodeId) is { Type: WorkflowNodeCatalog.QueueTrigger, Config: { } config }
            && NodeConfig.Text(config, WorkflowNodeCatalog.FailedQueue).Trim() is { Length: > 0 } queue
            && await deliveries.GetAsync(delivery.Id, CancellationToken.None) is { Status: TriggerDeliveryStatus.Failed })
            await SendFailedAsync(delivery, run, config, queue);
    }

    private async Task SendFailedAsync(TriggerDelivery delivery, WorkflowExecution run, JsonObject config, string queue)
    {
        try
        {
            var request = deliveries.Request(delivery);
            var headers = new Dictionary<string, string>(request.Headers)
            {
                ["x-reef-error"] = (run.ErrorMessage ?? "").Split('\n')[0],
                ["x-reef-run"] = ids.ToUlid("WorkflowExecutions", run.Id) ?? "",
                ["x-reef-attempts"] = delivery.Attempts.ToString(CultureInfo.InvariantCulture)
            };
            headers.Remove(MessageKey, out var key);
            headers.Remove(MessageId, out var id);
            var (broker, settings) = brokers.Open(await connections.GetByIdAsync(NodeConfig.Id(config, "ConnectionId")));
            var errors = await broker.PublishAsync(settings, new(queue), [new(request.Body, request.ContentType, headers) { Id = id, Key = key }], CancellationToken.None);
            if (errors.Count > 0)
                throw new MessageBrokerException(errors.Values.First());
            ExecutionLogContext.Event("Trigger.FailedSent").Information("Delivery {DeliveryId} was sent to {Queue}", delivery.Id, queue);
        }
        catch (Exception ex)
        {
            // Reef still has the message
            await deliveries.FinishAsync(delivery.Id, $"The message was not sent to {queue}. {ex.Message}", canRetry: false);
            Log.Error(ex, "Delivery {DeliveryId} was not sent to {Queue}", delivery.Id, queue);
        }
    }

    public async Task<WorkflowExecution> RunAsync(TriggerDelivery delivery, CancellationToken ct)
    {
        var folder = WebhookUploads.NewFolder();
        try
        {
            var workflow = await workflows.GetAsync(delivery.WorkflowId, ct) ?? throw new KeyNotFoundException("Workflow not found");
            var node = workflow.Nodes.FirstOrDefault(n => n.Id == delivery.NodeId) ?? throw new KeyNotFoundException("The trigger is no longer in the workflow");
            var items = await reader.ReadAsync(deliveries.Request(delivery).ToHttpRequest(), node.Config ?? new(), folder, ct);
            return await FinishAsync(delivery, await engine.RunAsync(delivery.WorkflowId, delivery.NodeId, items, ct, delivery.Id),
                node.Type == WorkflowNodeCatalog.QueueTrigger ? QueueSettings.RetrySeconds(node.Config ?? new()) : 0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException or KeyNotFoundException)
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

    public async Task<WorkflowExecution> FinishAsync(TriggerDelivery delivery, WorkflowExecution run, int backoffSeconds = 0)
    {
        var status = await deliveries.FinishAsync(delivery.Id, run.Status == WorkflowRunStatus.Failed ? run.ErrorMessage ?? "The run failed" : null, backoffSeconds: backoffSeconds);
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
