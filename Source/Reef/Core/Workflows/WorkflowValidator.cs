using System.Text.Json.Nodes;
using NCrontab;
using Reef.Core.Agents;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine.Executors;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Models;

namespace Reef.Core.Workflows;

public static class WorkflowValidator
{
    public static List<NodeError> Validate(WorkflowCatalog catalog, WorkflowDocument document)
    {
        var errors = new List<NodeError>();
        if (string.IsNullOrWhiteSpace(document.Name))
            errors.Add(new("Workflow: Name is required", null, "Name"));
        else if (Api.RequiredName.Problem(document.Name) is { } problem)
            errors.Add(new($"Workflow: {problem}", null, "Name"));

        if (document.MaxPasses is < 1 or > 100_000)
            errors.Add(new("Workflow: Pass limit must be between 1 and 100000", null, "MaxPasses"));

        var nodes = new Dictionary<string, (WorkflowNode Node, WorkflowNodeDefinition Definition)>();
        foreach (var node in document.Nodes)
        {
            if (string.IsNullOrWhiteSpace(node.Id) || nodes.ContainsKey(node.Id))
            {
                errors.Add(new($"Node id '{node.Id}' must be unique and not empty", node.Id));
                continue;
            }
            if (catalog.Find(node.Type) is not { } definition)
            {
                errors.Add(new($"Unknown node type '{node.Type}'", node.Id));
                continue;
            }
            nodes[node.Id] = (node, definition);
            if (node.Disabled)
                continue;
            NodeFieldValidator.Validate(definition.Fields, node.Config ?? new JsonObject(), node.Id, node.Name ?? definition.Label, errors);
            RunSettings.Validate(node.Config ?? new JsonObject(), node.Id, node.Name ?? definition.Label, errors);
            if (node.Type == "schedule")
                ValidateSchedule(node, errors);
            if (node.Type == WorkflowNodeCatalog.Webhook && WebhookSettings.MaxPerHour(node.Config ?? new JsonObject()) is < 1 or > 100_000)
                errors.Add(new($"{node.Name ?? definition.Label}: Calls allowed per hour must be between 1 and 100000", node.Id, WorkflowNodeCatalog.MaxPerHour));
            if (node.Type == WorkflowNodeCatalog.QueueTrigger)
            {
                if (QueueSettings.Tries(node.Config ?? new JsonObject()) is < 1 or > QueueSettings.MaxTries)
                    errors.Add(new($"{node.Name ?? definition.Label}: Maximum attempts must be between 1 and {QueueSettings.MaxTries}", node.Id, WorkflowNodeCatalog.Tries));
                if (QueueSettings.RetrySeconds(node.Config ?? new JsonObject()) is < 1 or > QueueSettings.MaxRetrySeconds)
                    errors.Add(new($"{node.Name ?? definition.Label}: Retry delay in seconds must be between 1 and {QueueSettings.MaxRetrySeconds}", node.Id, WorkflowNodeCatalog.RetrySeconds));
            }
            if (node.Type == "wait" && WaitNodeExecutor.Duration(node.Config ?? new JsonObject()) is null)
                errors.Add(new($"{node.Name ?? definition.Label}: Wait must be above 0 and at most 1 hour", node.Id, "Amount"));
        }

        // The canvas draws notes and steps from one list
        var ids = document.Nodes.Select(n => n.Id).ToHashSet();
        foreach (var note in document.Notes.Where(n => string.IsNullOrWhiteSpace(n.Id) || !ids.Add(n.Id)))
            errors.Add(new($"Note id '{note.Id}' must be unique and not empty"));

        if (!nodes.Values.Any(n => n.Definition.Group == WorkflowNodeGroups.Triggers))
            errors.Add(new("Add a trigger node to start the workflow"));

        var valid = new List<WorkflowEdge>();
        foreach (var edge in document.Edges)
        {
            if (!nodes.TryGetValue(edge.From, out var from) || !nodes.TryGetValue(edge.To, out var to))
            {
                errors.Add(new($"Connection from '{edge.From}' to '{edge.To}': step not found",
                    nodes.ContainsKey(edge.From) ? edge.From : null));
                continue;
            }
            if (!from.Definition.OutputPorts(from.Node.Config ?? new JsonObject()).Contains(edge.FromPort))
                errors.Add(new($"{from.Definition.Label} has no output '{edge.FromPort}'", edge.From));
            else if (!to.Definition.Inputs.Contains(edge.ToPort))
                errors.Add(new($"{to.Definition.Label} has no input '{edge.ToPort}'", edge.To));
            else if (valid.Any(e => e.From == edge.From && e.FromPort == edge.FromPort && e.To == edge.To && e.ToPort == edge.ToPort))
                errors.Add(new($"Connection from '{edge.From}' to '{edge.To}' is listed twice", edge.From));
            else
                valid.Add(edge);
        }

        ValidateTools(valid, nodes, errors);
        foreach (var (node, definition) in nodes.Values.Where(n => n.Node.Type == WorkflowNodeCatalog.Agent && !n.Node.Disabled))
            ValidateAgent(node, node.Name ?? definition.Label, errors);
        return errors;
    }

    private static void ValidateAgent(WorkflowNode node, string title, List<NodeError> errors)
    {
        var config = node.Config ?? new JsonObject();
        Range("MaxIterations", "Maximum iterations", AgentNodeExecutor.MaxIterations);
        Range("TimeoutSeconds", "Timeout in seconds", AgentNodeExecutor.MaxTimeout);
        var names = AnswerColumns.Of(config).Select(c => c.Name).Where(n => n.Length > 0).ToList();
        if (NodeConfig.Flag(config, "IncludeSteps"))
            names.Add("steps");
        if (names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            errors.Add(new($"{title}: Output columns contains {twice.Key} twice", node.Id, AnswerColumns.Key));

        void Range(string key, string label, int maximum)
        {
            if (NodeConfig.Text(config, key) is { Length: > 0 } text && !(int.TryParse(text, out var value) && value >= 1 && value <= maximum))
                errors.Add(new($"{title}: {label} must be between 1 and {maximum}", node.Id, key));
        }
    }

    private static void ValidateTools(List<WorkflowEdge> edges, Dictionary<string, (WorkflowNode Node, WorkflowNodeDefinition Definition)> nodes, List<NodeError> errors)
    {
        var steps = nodes.ToDictionary(n => n.Key, n => n.Value.Node);
        foreach (var id in edges.Where(e => AgentTools.IsToolEdge(e, steps)).Select(e => e.To).Distinct())
        {
            var (node, definition) = nodes[id];
            var title = node.Name ?? definition.Label;
            if (!AgentTools.Types.Contains(node.Type))
                errors.Add(new($"{title} cannot be a tool. Use Query, Fetch, Code, Run command, Send email or Send to queue", id));
            else if (edges.Any(e => e.To == id && !AgentTools.IsToolEdge(e, steps)))
                errors.Add(new($"{title} is a tool and cannot have another input", id));
            else if (edges.Any(e => e.From == id))
                errors.Add(new($"{title} is a tool and cannot have a next step", id));
        }
    }

    private static void ValidateSchedule(WorkflowNode node, List<NodeError> errors)
    {
        var config = node.Config ?? new JsonObject();
        var label = node.Name ?? "Schedule";
        if (ConfigPath.ToText(config["Repeat"]) == "Interval")
        {
            if (!int.TryParse(ConfigPath.ToText(config["EveryMinutes"]), out var minutes) || minutes < 1)
                errors.Add(new($"{label}: Interval in minutes must be 1 or more", node.Id, "EveryMinutes"));
        }
        else if (ConfigPath.ToText(config["Cron"]) is { Length: > 0 } cron && CrontabSchedule.TryParse(cron) is null)
            errors.Add(new($"{label}: Cron expression '{cron}' is not valid", node.Id, "Cron"));
    }
}
