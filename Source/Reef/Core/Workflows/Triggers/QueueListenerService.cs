using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Reef.Core.Messaging;
using Reef.Core.Messaging.Models;
using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Serilog;

namespace Reef.Core.Workflows.Triggers;

// Listens to the queue of every active queue trigger
public sealed class QueueListenerService(IServiceScopeFactory scopes, WorkflowService workflows, TriggerDeliveryStore deliveries, MessageBrokers brokers) : BackgroundService
{
    private const int MaxWaiting = 100;
    private const string Json = "application/json";
    private static readonly TimeSpan Check = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestRetry = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<(int WorkflowId, string NodeId), QueueListener> _listeners = new();

    public async Task<QueueStatus> StatusAsync(int workflowId, string nodeId, CancellationToken ct)
    {
        var status = _listeners.TryGetValue((workflowId, nodeId), out var listener) ? listener.Status : new(QueueStatus.Off);
        return status with
        {
            Waiting = await deliveries.CountAsync(workflowId, nodeId, TriggerDeliveryStatus.Pending, ct),
            Failed = await deliveries.CountAsync(workflowId, nodeId, TriggerDeliveryStatus.Failed, ct)
        };
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Check);
        try
        {
            do
            {
                try
                {
                    await SyncAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Error(ex, "Queue triggers could not be read");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        finally
        {
            await Task.WhenAll(_listeners.Keys.Select(StopAsync));
        }
    }

    private async Task SyncAsync(CancellationToken ct)
    {
        var wanted = new Dictionary<(int, string), (string Settings, Connection? Connection, JsonObject Config)>();
        await using var scope = scopes.CreateAsyncScope();
        var connections = scope.ServiceProvider.GetRequiredService<ConnectionService>();
        foreach (var workflow in (await workflows.ListAsync(ct)).Where(w => w.Active))
            foreach (var node in workflow.Nodes.Where(n => n.Type == WorkflowNodeCatalog.QueueTrigger && !n.Disabled))
            {
                var config = node.Config ?? new JsonObject();
                var connection = await connections.GetByIdAsync(NodeConfig.Id(config, "ConnectionId"), ct);
                wanted[(workflow.Id!.Value, node.Id)] = ($"{config.ToJsonString()}|{connection?.Type}|{connection?.IsActive}|{connection?.ConnectionString}", connection, config);
            }

        await Task.WhenAll(_listeners.Where(l => !wanted.TryGetValue(l.Key, out var now) || now.Settings != l.Value.Settings).Select(l => StopAsync(l.Key)));
        foreach (var (key, (settings, connection, config)) in wanted)
        {
            if (_listeners.ContainsKey(key))
                continue;
            var listener = _listeners[key] = new QueueListener(settings, CancellationTokenSource.CreateLinkedTokenSource(ct));
            listener.Work = ListenAsync(key.Item1, key.Item2, listener, connection, config);
        }
    }

    private async Task StopAsync((int WorkflowId, string NodeId) key)
    {
        if (!_listeners.TryRemove(key, out var listener))
            return;
        await listener.Stop.CancelAsync();
        await listener.Work;
        listener.Stop.Dispose();
    }

    private async Task ListenAsync(int workflowId, string nodeId, QueueListener listener, Connection? connection, JsonObject config)
    {
        var ct = listener.Stop.Token;
        var failures = 0;
        var receiver = new MessageReceiver(
            () =>
            {
                failures = 0;
                listener.Status = new(QueueStatus.Listening);
            },
            async token => await deliveries.CountAsync(workflowId, nodeId, TriggerDeliveryStatus.Pending, token) < MaxWaiting,
            (message, token) => StoreAsync(workflowId, nodeId, config, message, token));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var (broker, settings) = brokers.Open(connection);
                await broker.ConsumeAsync(settings, QueueSettings.Source(workflowId, nodeId, config), receiver, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                listener.Status = new(QueueStatus.Retrying, ex.Message);
                Log.Warning(ex, "Queue trigger {NodeId} of workflow {WorkflowId} lost its connection", nodeId, workflowId);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures++), LongestRetry.TotalSeconds)), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (Exception)
            {
                // Stopping closes the connection
            }
        }
    }

    private async Task StoreAsync(int workflowId, string nodeId, JsonObject config, BrokerMessage message, CancellationToken ct)
    {
        var headers = message.Headers.Where(h => !SafeLogSink.IsSensitive(h.Key)).ToDictionary();
        if (message.Key is { } key)
            headers[TriggerDeliveryRunner.MessageKey] = key;
        if (message.Id is { } id)
            headers[TriggerDeliveryRunner.MessageId] = id;
        var request = new TriggerRequest(message.ContentType ?? Json, headers, [], message.Body);
        var (stored, isNew) = await deliveries.AddAsync(Delivery(message.Id), request, ct);
        // Senders may use one id for different messages
        if (!isNew && !(message.Redelivered && stored.BodyHash == TriggerDeliveryStore.Hash(message.Body)))
            await deliveries.AddAsync(Delivery(null), request, ct);

        TriggerDelivery Delivery(string? deliveryKey) => new()
        {
            WorkflowId = workflowId,
            NodeId = nodeId,
            DeliveryKey = deliveryKey,
            OrderKey = message.OrderKey,
            MaxAttempts = QueueSettings.Tries(config)
        };
    }
}
