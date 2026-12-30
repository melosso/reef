using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Agents;

// Describes the steps on the tools output of an agent to the model
public static partial class AgentTools
{
    public const string Port = "tools";
    public static readonly string[] Types = ["query", "fetch", "code", "command", "email", "publish"];
    private const int MaxName = 64;

    public static List<WorkflowNode> Of(WorkflowDocument workflow, string agentId)
    {
        var ids = workflow.Edges.Where(e => e.From == agentId && e.FromPort == Port).Select(e => e.To).ToHashSet();
        return [.. workflow.Nodes.Where(n => ids.Contains(n.Id) && !n.Disabled)];
    }

    public static bool IsToolEdge(WorkflowEdge edge, IReadOnlyDictionary<string, WorkflowNode> nodes) =>
        edge.FromPort == Port && nodes.TryGetValue(edge.From, out var from) && from.Type == WorkflowNodeCatalog.Agent;

    public static Dictionary<string, (WorkflowNode Node, AITool Tool)> Declare(IEnumerable<WorkflowNode> nodes)
    {
        var tools = new Dictionary<string, (WorkflowNode, AITool)>();
        foreach (var node in nodes)
        {
            var definition = WorkflowNodeCatalog.Catalog.Find(node.Type)!;
            var title = string.IsNullOrWhiteSpace(node.Name) ? node.Id : node.Name;
            var name = Unsafe().Replace(title, "_");
            name = name[..Math.Min(name.Length, MaxName)];
            if (tools.ContainsKey(name))
                name = node.Id[..Math.Min(node.Id.Length, MaxName)];
            var description = string.IsNullOrWhiteSpace(node.Note) ? $"{title}. {definition.Tooltip}" : node.Note;
            tools[name] = (node, AIFunctionFactory.CreateDeclaration(name, description, Schema(definition, node.Config ?? new JsonObject())));
        }
        return tools;
    }

    // Columns that the settings of the step read are the parameters of the tool
    internal static List<string> Parameters(WorkflowNodeDefinition definition, JsonObject config)
    {
        var names = new List<string>();
        foreach (var field in definition.Fields)
        {
            var text = ConfigPath.Get(config, field.Key) is { } value ? value is JsonValue ? ConfigPath.ToText(value) : value.ToJsonString() : "";
            if (field.Format is NodeFieldFormats.Column or NodeFieldFormats.Columns)
                names.AddRange(text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            else if (definition.Type == "code" && field.Key == "Code")
                names.AddRange(Column().Matches(text).Select(m => m.Groups[1].Value));
            else
                names.AddRange(Block().Matches(text).SelectMany(b => Column().Matches(b.Value)).Select(m => m.Groups[1].Value));
        }
        return [.. names.Distinct()];
    }

    private static JsonElement Schema(WorkflowNodeDefinition definition, JsonObject config)
    {
        var names = Parameters(definition, config);
        return JsonSerializer.SerializeToElement(new { type = "object", properties = names.ToDictionary(n => n, _ => new { type = "string" }), required = names });
    }

    [GeneratedRegex("[^a-zA-Z0-9_-]+")]
    private static partial Regex Unsafe();

    [GeneratedRegex(@"\{\{.+?\}\}", RegexOptions.Singleline)]
    private static partial Regex Block();

    [GeneratedRegex(@"(?<![\w.])(?:\$json|json|\w+\.json|\$input\.item\.json)\.([A-Za-z_]\w*)")]
    private static partial Regex Column();
}
