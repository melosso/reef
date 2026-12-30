using System.Text.Json.Nodes;
using Reef.Core.Nodes;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.Nodes.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Workflows;

public class WorkflowService(WorkflowStore store, WorkflowSecrets secrets, WorkflowTools tools)
{
    public Task<List<WorkflowDocument>> ListAsync(CancellationToken ct = default) => store.ListAsync(ct);

    public Task<WorkflowDocument?> GetAsync(int id, CancellationToken ct = default) => store.GetAsync(id, ct);

    public Task<bool> DeleteAsync(int id, CancellationToken ct = default) => store.DeleteAsync(id, ct);

    public async Task<List<NodeError>> ValidateAsync(WorkflowDocument document, CancellationToken ct)
    {
        var errors = WorkflowValidator.Validate(WorkflowNodeCatalog.Catalog, document);
        errors.AddRange(await tools.CheckAsync(document, ct));
        return errors;
    }

    public async Task<WorkflowDocument> SaveAsync(int? id, WorkflowDocument document, int? userId, CancellationToken ct = default)
    {
        StepErrors.Upgrade(document.Nodes);
        FetchPagination.Upgrade(document.Nodes);
        var errors = await ValidateAsync(document, ct);
        if (errors.Count > 0)
            throw new NodeValidationException(errors);

        var stored = id is null ? null : await GetAsync(id.Value, ct) ?? throw new KeyNotFoundException("Workflow not found");
        if (stored is not null && document.Version != stored.Version)
            throw new WorkflowConflictException();
        foreach (var node in document.Nodes.Where(n => n.Type == WorkflowNodeCatalog.Webhook))
        {
            node.Config ??= new JsonObject();
            node.Config.Remove(WorkflowNodeCatalog.TokenHash);
            if (stored?.Nodes.FirstOrDefault(n => n.Id == node.Id && n.Type == WorkflowNodeCatalog.Webhook)?.Config?[WorkflowNodeCatalog.TokenHash]?.DeepClone() is { } hash)
                node.Config[WorkflowNodeCatalog.TokenHash] = hash;
        }

        secrets.Protect(document, stored);
        return await store.WriteAsync(id, document, userId, ct);
    }

    // Only errors on the steps that run block a draft, other steps may be unfinished
    public async Task<WorkflowDocument> PrepareDraftAsync(WorkflowDocument document, WorkflowDocument? stored, IReadOnlyCollection<string> nodeIds, CancellationToken ct)
    {
        document.Id = stored?.Id ?? 0;
        StepErrors.Upgrade(document.Nodes);
        FetchPagination.Upgrade(document.Nodes);
        var errors = (await ValidateAsync(document, ct)).Where(e => e.NodeId is { } id && nodeIds.Contains(id)).ToList();
        if (errors.Count > 0)
            throw new NodeValidationException(errors);
        secrets.Protect(document, stored);
        // Executors expect values parsed from JSON, as a saved workflow has
        foreach (var node in document.Nodes)
            node.Config = node.Config is { } config ? JsonNode.Parse(config.ToJsonString())!.AsObject() : null;
        return document;
    }

    public async Task<int?> SetActiveAsync(int id, bool active, CancellationToken ct, int? version = null)
    {
        var document = await GetAsync(id, ct);
        if (document is null)
            return null;
        if (version.HasValue && version != document.Version)
            throw new WorkflowConflictException();
        if (active && await tools.CheckAsync(document, ct) is { Count: > 0 } errors)
            throw new NodeValidationException(errors);
        document.Active = active;
        return (await store.WriteAsync(id, document, null, ct, validateReferences: active)).Version;
    }

    public async Task<int> SetWebhookTokenHashAsync(int id, string nodeId, string hash, CancellationToken ct, int? version = null)
    {
        var document = await GetAsync(id, ct) ?? throw new KeyNotFoundException("Workflow not found");
        if (version.HasValue && version != document.Version)
            throw new WorkflowConflictException();
        var node = document.Nodes.FirstOrDefault(n => n.Id == nodeId && n.Type == WorkflowNodeCatalog.Webhook) ?? throw new KeyNotFoundException("Webhook node not found");
        (node.Config ??= new JsonObject())[WorkflowNodeCatalog.TokenHash] = hash;
        return (await store.WriteAsync(id, document, null, ct, validateReferences: false)).Version;
    }

    // shortcut scans every workflow per call
    public async Task<(WorkflowDocument Workflow, WorkflowNode Node)?> FindWebhookAsync(string hash, CancellationToken ct)
    {
        foreach (var workflow in await ListAsync(ct))
        {
            if (workflow.Nodes.FirstOrDefault(n => n.Type == WorkflowNodeCatalog.Webhook && !n.Disabled && ConfigPath.ToText(n.Config?[WorkflowNodeCatalog.TokenHash]) == hash) is { } node)
                return (workflow, node);
        }
        return null;
    }
}
