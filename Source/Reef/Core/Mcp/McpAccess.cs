using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using Reef.Core.PublicIds;
using Reef.Core.Services;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Reef.Core.Mcp;

public sealed class McpAccess(McpSettingsStore store, PublicIdMap ids, AuditService audit, IHttpContextAccessor accessor, IOptions<HttpJsonOptions> json)
{
    public async Task<int> SharedAsync(string workflowId, CancellationToken ct) =>
        (await store.ReadAsync(ct)).Shares(workflowId) && ids.TryToId("Workflows", workflowId, out var id)
            ? (int)id
            : throw new McpException("Workflow not found or not shared over MCP. Call list_workflows for the available ids");

    public async Task RequireDraftsAsync(CancellationToken ct)
    {
        if (!(await store.ReadAsync(ct)).AllowDrafts)
            throw new McpException("Building workflows over MCP is turned off. An administrator can turn it on in Admin, MCP");
    }

    public async Task<bool> AllowsScriptsAsync(CancellationToken ct) => (await store.ReadAsync(ct)).AllowScripts;

    // The client that builds a draft also has to test and run it
    public async Task ShareAsync(string workflowId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var settings = await store.ReadAsync(ct);
            if (await store.SaveAsync(settings with { Workflows = new(settings.Workflows) { [workflowId] = true } }, ct) is not null)
                return;
        }
        throw new McpException("The draft was saved but not shared. Share it in Admin, MCP");
    }

    public Task AuditAsync(int workflowId, string action)
    {
        var http = accessor.HttpContext!;
        return audit.LogAsync("Workflow", workflowId, action, http.User.Identity!.Name!, (string?)null, http);
    }

    // The api options write public ids
    public JsonNode Public<T>(T value) => JsonSerializer.SerializeToNode(value, json.Value.SerializerOptions)!;
}
