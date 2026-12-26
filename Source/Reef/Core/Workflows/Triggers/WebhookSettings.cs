using System.Text.Json.Nodes;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;

namespace Reef.Core.Workflows.Triggers;

public static class WebhookSettings
{
    public const int MaxSavedBytes = 5 * 1024 * 1024;

    public static int MaxPerHour(JsonObject config) =>
        NodeConfig.Text(config, WorkflowNodeCatalog.MaxPerHour) is { Length: > 0 } text ? int.TryParse(text, out var number) ? number : 0 : WorkflowNodeCatalog.DefaultMaxPerHour;

    public static List<string> List(JsonObject config, string key) =>
        [.. NodeConfig.Text(config, key).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public static bool KeepsRequest(JsonObject config) => NodeConfig.Flag(config, WorkflowNodeCatalog.KeepRequest);

    public static bool AnswersImmediately(JsonObject config) => KeepsRequest(config) && NodeConfig.Text(config, WorkflowNodeCatalog.Respond) == WorkflowNodeCatalog.Immediately;

    public static bool IsSigned(JsonObject config) => NodeConfig.Text(config, WorkflowNodeCatalog.Signature).Length > 0;

    public static string Or(JsonObject config, string key, string fallback) => NodeConfig.Text(config, key).Trim() is { Length: > 0 } text ? text : fallback;
}
