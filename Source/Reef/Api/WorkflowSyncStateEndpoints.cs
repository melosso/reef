using Microsoft.AspNetCore.Mvc;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Engine.Executors;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;

namespace Reef.Api;

public static class WorkflowSyncStateEndpoints
{
    private const long MaxImportBytes = 512L * 1024 * 1024;

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/workflows/{id:ulid(Workflows)}/nodes/{node}/sync-state").RequireAuthorization();
        group.MapGet("/", (int id, string node, [FromServices] WorkflowService workflows, [FromServices] SyncStateStore states, CancellationToken ct) =>
            Match(id, node, new SyncStateFilter(SyncStateScope.All), workflows, states, ct));
        group.MapGet("/rows", Rows);
        group.MapPost("/match", Match);
        group.MapPost("/preview", Preview);
        group.MapPost("/reset", Reset);
        group.MapGet("/export", Export);
        group.MapPost("/import", Import).WithMetadata(new RequestSizeLimitAttribute(MaxImportBytes));
    }

    private static async Task<IResult> Preview(int id, string node, [FromServices] WorkflowService workflows, [FromServices] SyncPreviewer previewer, CancellationToken ct)
    {
        if (await workflows.GetAsync(id, ct) is not { } workflow || !workflow.Nodes.Any(n => n.Id == node && n.Type == "deltasync"))
            return Results.NotFound();
        try
        {
            return Results.Ok(await previewer.PreviewAsync(workflow, node, ct));
        }
        catch (Exception ex) when (ex is InvalidOperationException or NodeExecutionException)
        {
            return Results.BadRequest(new { message = ex.Message });
        }
    }

    private static async Task<IResult> Rows(int id, string node, [FromServices] WorkflowService workflows, [FromServices] SyncStateStore states, CancellationToken ct,
        string? search = null, int page = 1, int pageSize = 25)
    {
        if (await FindAsync(id, node, workflows, ct) is not { } step)
            return Results.NotFound();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var (data, total) = await states.PageAsync(id, step, search, page, pageSize, ct);
        return Results.Ok(new { data = data.Select(r => new { id = r.Key, r.FirstSeenAt, r.LastSeenAt }), totalCount = total, page, pageSize, totalPages = Math.Max(1, (total + pageSize - 1) / pageSize) });
    }

    private static async Task<IResult> Match(int id, string node, SyncStateFilter filter, [FromServices] WorkflowService workflows, [FromServices] SyncStateStore states, CancellationToken ct)
    {
        if (await FindAsync(id, node, workflows, ct) is not { } step)
            return Results.NotFound();
        return filter.Problem() is { } problem ? Results.BadRequest(new { message = problem }) : Results.Ok(await states.MatchAsync(id, step, filter, ct));
    }

    private static async Task<IResult> Reset(int id, string node, SyncStateFilter filter, HttpContext context, [FromServices] WorkflowService workflows,
        [FromServices] SyncStateStore states, [FromServices] AuditService audit, CancellationToken ct)
    {
        if (await FindAsync(id, node, workflows, ct) is not { } step)
            return Results.NotFound();
        if (filter.Problem() is { } problem)
            return Results.BadRequest(new { message = problem });
        if (await states.ResetAsync(id, step, filter, ct) is not { } rows)
            return Results.Conflict(new { message = "This workflow is running. Reset it after the run ends" });
        await audit.LogAsync("Workflow", id, "SmartSyncReset", context.User.Identity?.Name ?? "Unknown", $"{step.Name ?? node}: {rows} rows by {filter.Scope}", context);
        return Results.Ok(new SyncState { Rows = rows });
    }

    private static async Task<IResult> Export(int id, string node, HttpContext context, [FromServices] WorkflowService workflows, [FromServices] SyncStateStore states, CancellationToken ct)
    {
        if (await FindAsync(id, node, workflows, ct) is not { } step)
            return Results.NotFound();
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"smart-sync-{DateTime.UtcNow:yyyy-MM-dd}.json\"";
        return Results.Ok(new
        {
            format = SyncStateFile.FormatName,
            version = SyncStateFile.CurrentVersion,
            settings = SyncStateSettings.From(DeltaSyncNodeExecutor.Settings(step.Config ?? new())),
            rows = states.ExportAsync(id, step, ct)
        });
    }

    private static async Task<IResult> Import(int id, string node, string? mode, SyncStateFile file, HttpContext context, [FromServices] WorkflowService workflows,
        [FromServices] SyncStateStore states, [FromServices] AuditService audit, CancellationToken ct)
    {
        if (await FindAsync(id, node, workflows, ct) is not { } step)
            return Results.NotFound();
        if (mode is not (SyncStateImportMode.Merge or SyncStateImportMode.Replace))
            return Results.BadRequest(new { message = "Choose merge or replace" });
        var settings = DeltaSyncNodeExecutor.Settings(step.Config ?? new());
        if (file.Problem(SyncStateSettings.From(settings), settings.KeyColumns.Length) is { } problem)
            return Results.BadRequest(new { message = problem });
        if (await states.ImportAsync(id, step, file.Rows!, mode == SyncStateImportMode.Merge, ct) is not { } rows)
            return Results.Conflict(new { message = "This workflow is running. Try again after the run ends" });
        await audit.LogAsync("Workflow", id, "SmartSyncImported", context.User.Identity?.Name ?? "Unknown", $"{step.Name ?? node}: {rows} rows by {mode}", context);
        return Results.Ok(new SyncState { Rows = rows });
    }

    private static async Task<WorkflowNode?> FindAsync(int id, string node, WorkflowService workflows, CancellationToken ct) =>
        (await workflows.GetAsync(id, ct))?.Nodes.FirstOrDefault(n => n.Id == node && n.Type == "deltasync");
}
