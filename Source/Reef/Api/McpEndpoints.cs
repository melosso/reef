using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using Reef.Core.Mcp;
using Reef.Core.Mcp.Models;
using Reef.Core.PublicIds;
using Reef.Core.Security;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Helpers;

namespace Reef.Api;

public static class McpEndpoints
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<McpSettingsStore>();
        services.AddScoped<McpAccess>();
        services.AddMcpServer(McpSkillDiscovery.Configure)
            .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<McpWorkflowTools>().WithTools<McpBuildTools>().WithTools<McpExecutionTools>().WithTools<McpContextTools>().WithResources<McpContextTools>()
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => (context, ct) =>
            {
                if (context.MatchedPrimitive is McpServerTool { ProtocolTool.Annotations.ReadOnlyHint: true })
                    return next(context, ct);
                var run = context.Params?.Name == "run_workflow";
                return (run ? ApiKeyAuthenticationHandler.MayRunMcp(context.User) : ApiKeyAuthenticationHandler.MayChangeMcp(context.User))
                    ? next(context, ct)
                    : throw new McpException($"{(run ? "Run workflows" : "Change workflows")} is turned off for this client. An administrator can turn it on in Admin, MCP");
            }));
    }

    public static void Map(WebApplication app)
    {
        app.MapMcp("/mcp").RequireAuthorization(policy => policy.AddAuthenticationSchemes(ApiKeyAuthenticationHandler.SchemeName)
            .RequireClaim("reef:mcp", "true"));
        var group = app.MapGroup("/api/admin/mcp").RequireAuthorization(policy => policy.RequireRole("Admin"));
        group.MapGet("/", (McpSettingsStore store, CancellationToken ct) => store.ReadAsync(ct));
        group.MapGet("/workflows", async (WorkflowService workflows, PublicIdMap ids, CancellationToken ct) =>
            (await workflows.ListAsync(ct)).Select(w => new { id = ids.ToUlid("Workflows", w.Id!.Value), w.Name }));
        group.MapGet("/clients", async (AdminService admin, PublicIdMap ids) => (await admin.GetApiKeysAsync())
            .Where(k => ApiKeyValidator.CanUseMcp(k.Permissions)).Select(k => new { id = ids.ToUlid("ApiKeys", k.Id), k.Name, k.LastUsedAt,
                canRun = ApiKeyValidator.CanRunMcp(k.Permissions), canChange = ApiKeyValidator.CanChangeMcp(k.Permissions) }));
        group.MapPut("/clients/{id:ulid(ApiKeys)}", SaveClient);
        group.MapGet("/preference-suggestions", McpPreferences.SuggestAsync);
        group.MapGet("/skill", () => Results.Text(McpSkills.BuiltIn, "text/markdown"));
        group.MapPut("/", Save);
        group.MapPost("/skills", SaveSkill);
    }

    public static async Task Gate(HttpContext http, RequestDelegate next)
    {
        if (http.Request.Path.StartsWithSegments("/mcp"))
        {
            if (http.Request.Headers.TryGetValue("Origin", out var origin) &&
                !AllowedOrigins.Allows(http.Request, origin.ToString(), http.RequestServices.GetRequiredService<IConfiguration>().GetList(AllowedOrigins.Key)))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (!(await http.RequestServices.GetRequiredService<McpSettingsStore>().ReadAsync(http.RequestAborted)).Enabled)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
        }
        await next(http);
    }

    private static async Task<IResult> SaveClient(int id, McpClientAccess access, AdminService admin, AuditService audit, HttpContext http)
    {
        var level = ApiKeyValidator.McpLevel(access.CanRun, access.CanChange);
        if (!await admin.SetMcpLevelAsync(id, level))
            return Results.NotFound();
        await audit.LogAsync("ApiKey", id, "Updated", http.User.Identity!.Name!, $$"""{"mcp":"{{level}}"}""", http);
        return Results.NoContent();
    }

    private static async Task<IResult> SaveSkill(McpSkillUpdate update, McpSettingsStore store, CancellationToken ct)
    {
        var settings = await store.ReadAsync(ct);
        if (settings.Revision != update.Revision)
            return Changed();
        if (McpSkills.NameOf(update.Document) is not { } name)
            return Results.BadRequest(new { error = "Include a lowercase skill name, a description and instructions in SKILL.md. Choose a unique name for your skill." });
        if (name != update.OriginalName && settings.Skills.ContainsKey(name))
            return Results.Conflict(new { error = "A skill with this name already exists." });
        if (update.OriginalName is not null && !settings.Skills.Remove(update.OriginalName))
            return Results.NotFound();
        if (settings.Skills.Count >= 32)
            return Results.BadRequest(new { error = "An instance can store 32 custom skills." });
        settings.Skills[name] = update.Document;
        return await store.SaveAsync(settings, ct) is { } saved ? Results.Ok(saved) : Changed();
    }

    private static IResult Changed() => Results.Conflict(new { error = "MCP settings changed. Reload before saving." });

    private static async Task<IResult> Save(McpSettings settings, McpSettingsStore store, HttpContext http, AuditService audit, WorkflowService workflows, PublicIdMap ids, CancellationToken ct)
    {
        if (settings.Workflows is null || settings.Workflows.Keys.Any(id => !PublicIdMap.IsUlid(id) || id != id.ToUpperInvariant()))
            return Results.BadRequest(new { error = "Choose workflows with valid Reef IDs." });
        if (settings.Preferences is null || settings.Preferences.Length > 100 ||
            settings.Preferences.Any(p => string.IsNullOrWhiteSpace(p) || p.Length > 2000))
            return Results.BadRequest(new { error = "Enter up to 100 preferences of 1 to 2000 characters each." });
        if (settings.Skills is null || settings.Skills.Count > 32 || settings.Skills.Any(s => McpSkills.NameOf(s.Value) != s.Key))
            return Results.BadRequest(new { error = "Use up to 32 SKILL.md documents under 32000 characters. Include matching name and description in YAML frontmatter and instructions below." });
        var current = await store.ReadAsync(ct);
        if (settings.ShareNewWorkflows != current.ShareNewWorkflows)
        {
            foreach (var workflow in await workflows.ListAsync(ct))
            {
                var id = ids.ToUlid("Workflows", workflow.Id!.Value)!;
                settings.Workflows.TryAdd(id, current.Shares(id));
            }
        }
        var saved = await store.SaveAsync(settings, ct);
        if (saved is null)
            return Changed();
        await audit.LogAsync("MCP", 0, "Settings updated", http.User.Identity!.Name!, (string?)null, http);
        return Results.Ok(saved);
    }
}
