using System.Text.Json.Nodes;
using Reef.Core.Nodes;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows.Engine;

// The On error setting of a step, named after the n8n setting
public static class StepErrors
{
    public const string Key = "OnError";
    public const string Rows = "Rows";
    public const string Stop = "Fail";
    public const string Continue = "Continue";
    public const string ErrorOutput = "ErrorOutput";
    private const string Legacy = "ContinueOnError";

    public static string Policy(WorkflowNodeDefinition definition, JsonObject config)
    {
        if (NodeConfig.Text(config, Key) is { Length: > 0 } chosen)
            return chosen;
        return definition.Fields.Find(f => f.Key == Key)?.Default?.ToString() ?? Stop;
    }

    public static bool HasErrorPort(WorkflowNodeDefinition definition, JsonObject config) =>
        definition.Fields.Exists(f => f.Key == Key) && Policy(definition, config) == ErrorOutput;

    public static string Message(Exception ex) => ex is NodeExecutionException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";

    // Workflows saved before On error carry a Continue on error flag
    public static void Upgrade(IEnumerable<WorkflowNode> nodes)
    {
        foreach (var config in nodes.Select(n => n.Config).OfType<JsonObject>().Where(c => c.ContainsKey(Legacy)))
        {
            if (NodeConfig.Flag(config, Legacy) && NodeConfig.Text(config, Key).Length == 0)
                config[Key] = Continue;
            config.Remove(Legacy);
        }
    }
}
