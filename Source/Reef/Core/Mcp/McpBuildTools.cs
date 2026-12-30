using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reef.Core.Exceptions;
using Reef.Core.Mcp.Models;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.PublicIds;
using Reef.Core.Secrets;
using Reef.Core.Security;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Core.Mcp;

public sealed class McpBuildTools(McpAccess access, PublicIdMap ids, WorkflowService workflows, WorkflowIds workflowIds, PrivilegedSettingsGuard guard,
    NodeTester tester, ConnectionService connections, DestinationService destinations, QueryTemplateService templates, SecretService secrets, WorkflowTools tools)
{
    private const int TestRows = 20;

    [McpServerTool(Name = "get_node_catalog", ReadOnly = true), Description("Get every step type with its inputs, outputs and settings. A field with showWhen only counts when the named setting has one of those values.")]
    public Task<WorkflowCatalog> GetNodeCatalog(CancellationToken ct) => tools.CatalogAsync(ct);

    [McpServerTool(Name = "list_resources", ReadOnly = true), Description("List the saved connections, destinations, templates and secrets that steps select by id. Returns no credentials.")]
    public async Task<object> ListResources(CancellationToken ct)
    {
        await access.RequireDraftsAsync(ct);
        return new
        {
            connections = (await connections.GetAllAsync(ct)).Select(c => new { id = ids.ToUlid("Connections", c.Id), c.Name, c.Type, c.IsActive }),
            destinations = (await destinations.GetAllAsync(ct: ct)).Select(d => new { id = ids.ToUlid("Destinations", d.Id), d.Name, type = d.Type.ToString(), d.IsActive }),
            secrets = (await secrets.ListAsync(ct)).Select(s => new { id = ids.ToUlid("Secrets", s.Id), s.Name, s.Type, s.Host }),
            templates = (await templates.GetAllAsync()).Select(t => new { id = ids.ToUlid("QueryTemplates", t.Id), t.Name, type = t.Type.ToString(), t.OutputFormat, t.IsActive })
        };
    }

    [McpServerTool(Name = "validate_workflow", ReadOnly = true), Description("Check a workflow without saving it. Returns every problem with its step and setting.")]
    public async Task<object> ValidateWorkflow(McpWorkflowDraft draft, CancellationToken ct)
    {
        await access.RequireDraftsAsync(ct);
        var errors = await workflows.ValidateAsync(workflowIds.ToInternal(draft.ToDocument()), ct);
        return new { valid = errors.Count == 0, errors };
    }

    [McpServerTool(Name = "create_workflow_draft"), Description("Save a new workflow, turned off and shared with MCP clients, for review in the Reef canvas.")]
    public async Task<object> CreateWorkflowDraft(McpWorkflowDraft draft, CancellationToken ct)
    {
        await access.RequireDraftsAsync(ct);
        var saved = await SaveAsync(null, draft.ToDocument(), null, ct);
        var id = ids.ToUlid("Workflows", saved.Id!.Value)!;
        await access.ShareAsync(id, ct);
        await access.AuditAsync(saved.Id.Value, "MCP draft created");
        return new { id, saved.Name, saved.Version };
    }

    [McpServerTool(Name = "update_workflow"), Description("Replace the steps and connections of a shared workflow that is turned off. Read it with get_workflow first and send the whole workflow back with its version.")]
    public async Task<object> UpdateWorkflow(string workflowId, McpWorkflowDraft draft, CancellationToken ct)
    {
        await access.RequireDraftsAsync(ct);
        var id = await access.SharedAsync(workflowId, ct);
        var stored = await workflows.GetAsync(id, ct) ?? throw new McpException("Workflow not found");
        if (stored.Active)
            throw new McpException("This workflow is turned on. Ask the user to turn it off in Reef before changing it");
        var saved = await SaveAsync(id, draft.ToDocument(), stored, ct);
        await access.AuditAsync(id, "MCP updated");
        return new { id = workflowId, saved.Name, saved.Version };
    }

    [McpServerTool(Name = "test_step"), Description("Run one saved step with sample rows and return its output. Steps that deliver, write or run commands, queries other than a single SELECT, and requests other than GET or HEAD are refused and need run_workflow.")]
    public async Task<object> TestStep(string workflowId, string stepId,
        [Description("Input rows, an object or a list of objects. Leave out for a step that needs no input")] JsonElement? rows = null, CancellationToken ct = default)
    {
        await access.RequireDraftsAsync(ct);
        var workflow = await workflows.GetAsync(await access.SharedAsync(workflowId, ct), ct) ?? throw new McpException("Workflow not found");
        McpStepTestGuard.Check(workflow, stepId);
        try
        {
            var result = await tester.TestAsync(workflow, stepId, rows is { } input ? JsonItems.From(input) : new WorkflowItems(), ct);
            return new
            {
                outputs = result.Outputs.ToDictionary(o => o.Key, o => new
                {
                    o.Value.Columns,
                    items = SampleRows.Take(o.Value.Items, TestRows),
                    files = o.Value.Files.Select(f => new { f.Name, f.Size }),
                    total = o.Value.Items.Count
                }),
                warning = result.Warning
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new McpException(StepErrors.Message(ex));
        }
    }

    private async Task<WorkflowDocument> SaveAsync(int? id, WorkflowDocument document, WorkflowDocument? stored, CancellationToken ct)
    {
        try
        {
            document = workflowIds.ToInternal(document);
            guard.Check(document, stored, await access.AllowsCodeAsync(ct));
            return await workflows.SaveAsync(id, document, null, ct);
        }
        catch (NodeValidationException ex)
        {
            throw new McpException(string.Join("\n", ex.Errors.Select(e => e.Message)));
        }
        catch (WorkflowConflictException)
        {
            throw new McpException("The workflow changed since you read it. Call get_workflow again and repeat your change on that version");
        }
        catch (PrivilegedSettingsException ex)
        {
            throw new McpException(ex.Message);
        }
        catch (Exception ex) when (Api.UniqueName.Violated(ex))
        {
            throw new McpException("This name already exists. Choose another name");
        }
    }
}
