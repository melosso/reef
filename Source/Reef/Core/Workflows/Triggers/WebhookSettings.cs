using System.Text.Json.Nodes;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;

namespace Reef.Core.Workflows.Triggers;

public static class WebhookSettings
{
    public static int MaxPerHour(JsonObject config) =>
        NodeConfig.Text(config, WorkflowNodeCatalog.MaxPerHour) is { Length: > 0 } text ? int.TryParse(text, out var number) ? number : 0 : WorkflowNodeCatalog.DefaultMaxPerHour;
}
