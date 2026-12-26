using System.Text.Json;
using Reef.Core.Messaging;
using Reef.Core.Messaging.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine.Executors;

public class PublishNodeExecutor(ConnectionService connections, MessageBrokers brokers) : INodeExecutor
{
    public IReadOnlyCollection<string> Types { get; } = ["publish"];

    public async Task<NodeResult> ExecuteAsync(NodeContext context, CancellationToken ct)
    {
        var config = context.Config;
        var (broker, settings) = brokers.Open(await connections.GetByIdAsync(NodeConfig.Id(config, "ConnectionId"), ct));
        var input = context.Input;
        var isList = NodeConfig.Text(config, "Send") == "List";
        var keyColumn = NodeConfig.Text(config, "KeyColumn").Trim();
        var messages = isList
            ? [Message(input.Items, null)]
            : input.Items.ConvertAll(row => Message(row, keyColumn.Length > 0 && RowValues.Text(RowValues.Get(row, keyColumn)) is { Length: > 0 } key ? key : null));
        var errors = await broker.PublishAsync(settings, new(NodeConfig.Text(config, "Queue").Trim(), NodeConfig.Text(config, "Exchange").Trim()), messages, ct);
        return new NodeResult
        {
            Outputs = { [WorkflowPorts.Main] = input },
            Activity = new("sent", messages.Count - errors.Count),
            Warning = errors.Count == 0 ? null : $"{errors.Count} of {messages.Count} messages were not sent, first: {errors.Values.First()}",
            RowsFailed = errors.Count > 0,
            FailedRows = [.. errors.SelectMany(e => isList ? input.Items.Select(row => new FailedRow(row, e.Value)) : [new FailedRow(input.Items[e.Key], e.Value)])]
        };
    }

    private static BrokerMessage Message(object body, string? key) =>
        new(JsonSerializer.SerializeToUtf8Bytes(body), "application/json", []) { Id = Guid.NewGuid().ToString(), Key = key };
}
