using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Models;
using Reef.Core.Services;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows;

// Lists what an unsaved workflow still needs before it can run on this Reef
public sealed class WorkflowChecker(DatabaseConfig config, WorkflowService workflows)
{
    public async Task<List<NodeError>> CheckAsync(int? id, WorkflowDocument document, CancellationToken ct)
    {
        var stored = id is { } known ? await workflows.GetAsync(known, ct) ?? throw new KeyNotFoundException("Workflow not found") : null;
        StepErrors.Upgrade(document.Nodes);
        FetchPagination.Upgrade(document.Nodes);
        var errors = new List<NodeError>();
        var steps = document.Nodes.Where(n => !n.Disabled && !string.IsNullOrWhiteSpace(n.Id)).DistinctBy(n => n.Id).ToDictionary(n => n.Id);

        var json = JsonSerializer.Serialize(WorkflowPayload.From(document), JsonSerializerOptions.Web);
        await using var db = new SqliteConnection(config.ConnectionString);
        await db.OpenAsync(ct);
        foreach (var (nodeId, field) in await WorkflowUse.MissingAsync(db, null, json, ct))
            Add(nodeId, field, "does not exist on this Reef, choose another");
        foreach (var (nodeId, field) in await WorkflowUse.TurnedOffAsync(db, json, ct))
            Add(nodeId, field, "is turned off");
        foreach (var node in steps.Values)
            CheckSecrets(node, stored?.Nodes.FirstOrDefault(n => n.Id == node.Id && n.Type == node.Type));

        errors.AddRange(WorkflowValidator.Validate(WorkflowNodeCatalog.Catalog, document));
        return [.. errors.DistinctBy(e => (e.NodeId, e.Field, e.Field is null ? e.Message : null))];

        void Add(string nodeId, string key, string problem)
        {
            if (steps.TryGetValue(nodeId, out var node) && WorkflowNodeCatalog.Catalog.Find(node.Type) is { } definition)
                errors.Add(new($"{node.Name ?? definition.Label}: {definition.Fields.Find(f => f.Key == key)?.Label ?? key} {problem}", nodeId, key));
        }

        void CheckSecrets(WorkflowNode node, WorkflowNode? saved)
        {
            if (node.Type == WorkflowNodeCatalog.Webhook && ConfigPath.ToText(saved?.Config?[WorkflowNodeCatalog.TokenHash]).Length == 0)
                errors.Add(new($"{node.Name ?? "Webhook"}: {(id is null ? "Save the workflow, then create a webhook URL" : "Create a webhook URL")}", node.Id, WorkflowNodeCatalog.TokenHash));
            if (WorkflowNodeCatalog.Catalog.Find(node.Type) is not { } definition)
                return;
            var settings = node.Config ?? new JsonObject();
            foreach (var field in definition.Fields.Where(WorkflowSecrets.IsSecret).Where(f => NodeConditions.Matches(f.ShowWhen, key => ConfigPath.Get(settings, key))))
            {
                var text = ConfigPath.ToText(ConfigPath.Get(settings, field.Key));
                var kept = ConfigPath.ToText(ConfigPath.Get(saved?.Config, field.Key)).Length > 0;
                if (text == WorkflowSecrets.Masked && !kept)
                    Add(node.Id, field.Key, "was not copied, enter it again");
                else if (text == WorkflowSecrets.Masked && WorkflowSecrets.Moved(settings, saved!.Config!))
                    Add(node.Id, field.Key, "must be entered again because the target changed");
                else if (text.Length == 0 && field.Expected)
                    Add(node.Id, field.Key, "is empty");
            }
        }
    }
}
