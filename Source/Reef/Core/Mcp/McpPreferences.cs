using Reef.Core.Workflows;

namespace Reef.Core.Mcp;

public static class McpPreferences
{
    private static readonly Dictionary<string, string> Suggestions = new()
    {
        ["query"] = "Use saved Reef connections for SQL queries.",
        ["approval"] = "Add an approval step before delivering output that needs review.",
        ["destination"] = "Deliver output through an existing destination when one matches the task.",
        ["schedule"] = "Ask for the run interval before scheduling a workflow.",
        ["webhook"] = "Use a webhook trigger when an external service starts the workflow.",
        ["queue"] = "Use a queue trigger when messages arrive through RabbitMQ or Kafka.",
        ["manual"] = "Include a manual trigger so I can test the workflow from the canvas."
    };

    public static async Task<string[]> SuggestAsync(WorkflowService workflows, CancellationToken ct) =>
        (await workflows.ListAsync(ct)).SelectMany(w => w.Nodes.Select(n => n.Type).Distinct())
            .Where(Suggestions.ContainsKey).GroupBy(type => type)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key)
            .Take(3).Select(group => Suggestions[group.Key]).ToArray();
}
