using System.Text.Json.Nodes;
using Reef.Core.Messaging.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;

namespace Reef.Core.Workflows.Triggers;

public static class QueueSettings
{
    public const int MaxTries = 20;
    public const int MaxRetrySeconds = 3600;

    // The group stays the same if the workflow is renamed
    public static MessageSource Source(int workflowId, string nodeId, JsonObject config) => new(
        NodeConfig.Text(config, WorkflowNodeCatalog.Queue).Trim(),
        WebhookSettings.Or(config, WorkflowNodeCatalog.Group, $"reef-{workflowId}-{nodeId}"),
        NodeConfig.Text(config, WorkflowNodeCatalog.StartAt) != WorkflowNodeCatalog.NewMessages);

    public static int Tries(JsonObject config) => Number(config, WorkflowNodeCatalog.Tries, WorkflowNodeCatalog.DefaultTries);

    public static int RetrySeconds(JsonObject config) => Number(config, WorkflowNodeCatalog.RetrySeconds, WorkflowNodeCatalog.DefaultRetrySeconds);

    private static int Number(JsonObject config, string key, int fallback) =>
        NodeConfig.Text(config, key) is { Length: > 0 } text ? int.TryParse(text, out var number) ? number : -1 : fallback;
}
