using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Reef.Core.Nodes.Exceptions;
using Reef.Core.Security;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Exceptions;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Triggers;

namespace Reef.Api;

public static class WorkflowsEndpoints
{
    private const int TestRows = 100;

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/workflows").RequireAuthorization();

        // GET /api/workflows
        group.MapGet("/", List);
        group.MapGet("/catalog", async ([FromServices] WorkflowTools tools, CancellationToken ct) => Results.Ok(await tools.CatalogAsync(ct)));
        group.MapGet("/{id:ulid(Workflows)}", Get);
        group.MapPost("/", Create);
        group.MapPut("/{id:ulid(Workflows)}", Update);
        group.MapPut("/{id:ulid(Workflows)}/active", SetActive);

        // DELETE /api/workflows/{id}
        group.MapDelete("/{id:ulid(Workflows)}", Delete);

        // POST /api/workflows/{id}
        group.MapPost("/{id:ulid(Workflows)}/run", Run);
        group.MapPost("/check", (WorkflowDocument document, [FromServices] WorkflowIds ids, [FromServices] WorkflowChecker checker, CancellationToken ct) => Check(null, document, ids, checker, ct));
        group.MapPost("/{id:ulid(Workflows)}/check", (int id, WorkflowDocument document, [FromServices] WorkflowIds ids, [FromServices] WorkflowChecker checker, CancellationToken ct) => Check(id, document, ids, checker, ct));
        group.MapPost("/{id:ulid(Workflows)}/nodes/{node}/test", Test);
        group.MapPost("/nodes/{node}/test-draft", (string node, TestDraftRequest request, HttpContext context, [FromServices] WorkflowService service, [FromServices] StepChainTester tester, [FromServices] WorkflowIds ids,
            [FromServices] AuditService audit, [FromServices] PrivilegedSettingsGuard guard, CancellationToken ct) => TestDraft(null, node, request, context, service, tester, ids, audit, guard, ct));
        group.MapPost("/{id:ulid(Workflows)}/nodes/{node}/test-draft", (int id, string node, TestDraftRequest request, HttpContext context, [FromServices] WorkflowService service, [FromServices] StepChainTester tester, [FromServices] WorkflowIds ids,
            [FromServices] AuditService audit, [FromServices] PrivilegedSettingsGuard guard, CancellationToken ct) => TestDraft(id, node, request, context, service, tester, ids, audit, guard, ct));
        
        // GET /api/workflows/{id}/executions
        group.MapGet("/{id:ulid(Workflows)}/executions", (int id, [FromServices] WorkflowRunStore runs, CancellationToken ct) => runs.ListAsync(id, 50, ct));
        app.MapGet("/api/workflow-executions", async ([FromQuery] int? workflowId, [FromQuery] string? status, [FromServices] WorkflowRunStore runs, CancellationToken ct,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 25, [FromQuery] string? sort = null, [FromQuery] bool descending = false,
            [FromQuery] string? search = null, [FromQuery] int? hours = null) =>
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 200);
            var (data, total) = await runs.PageAsync(page, pageSize, workflowId, string.IsNullOrWhiteSpace(status) ? null : status, sort, descending, search?.Trim(), hours, ct);
            return Results.Ok(new { data, totalCount = total, page, pageSize, totalPages = Math.Max(1, (total + pageSize - 1) / pageSize) });
        }).RequireAuthorization();

        // GET /api/workflow-executions/latest
        app.MapGet("/api/workflow-executions/latest", (WorkflowRunStore runs, CancellationToken ct) => runs.LatestPerWorkflowAsync(ct)).RequireAuthorization();
        app.MapGet("/api/workflow-executions/{id:ulid(WorkflowExecutions)}", async (int id, [FromServices] WorkflowRunStore runs, CancellationToken ct) =>
            await runs.GetAsync(id, ct) is { } run ? Results.Ok(run) : Results.NotFound()).RequireAuthorization();
        app.MapPost("/api/workflow-executions/{id:ulid(WorkflowExecutions)}/retry", Retry).RequireAuthorization();
        app.MapPost("/api/workflow-executions/{id:ulid(WorkflowExecutions)}/stop", Stop).RequireAuthorization();
        app.MapDelete("/api/workflow-executions/{id:ulid(WorkflowExecutions)}", DeleteRun).RequireAuthorization();
    }

    // shortcut: a retry runs the saved workflow again from the same trigger, resume from the failed step once runs keep full step data
    private static async Task<IResult> Retry(int id, HttpContext context, [FromServices] WorkflowRunStore runs, [FromServices] WorkflowService workflows,
        [FromServices] WorkflowEngine engine, [FromServices] AuditService audit, [FromServices] TriggerDeliveryStore deliveries, [FromServices] TriggerDeliveryRunner runner, CancellationToken ct)
    {
        var old = await runs.GetAsync(id, ct);
        if (old is null)
            return Results.NotFound();
        var workflow = await workflows.GetAsync(old.WorkflowId, ct);
        var trigger = workflow?.Nodes.FirstOrDefault(n => n.Id == old.TriggerNodeId);
        if (trigger is null)
            return Results.BadRequest(new { message = "The trigger of this run is no longer in the workflow" });
        if (await deliveries.GetAsync(id, ct) is { } delivery)
        {
            if (await deliveries.RestartAsync(delivery, failedOnly: false, queue: false, ct) is not { } again)
                return Results.Conflict(new { message = "This request is already running or queued" });
            var replayed = await runner.RunAsync(again, CancellationToken.None);
            await audit.LogAsync("Workflow", old.WorkflowId, "Run", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
            return Results.Ok(replayed);
        }
        if (trigger.Type == WorkflowNodeCatalog.Webhook)
            return Results.BadRequest(new { message = "This request was not saved. Turn on Save each request in the webhook step" });
        return await Run(old.WorkflowId, old.TriggerNodeId, context, engine, audit);
    }

    private static async Task<IResult> Stop(int id, HttpContext context, [FromServices] WorkflowRunStore runs, [FromServices] RunningWorkflows running, [FromServices] AuditService audit, CancellationToken ct)
    {
        if (await runs.GetAsync(id, ct) is not { } run)
            return Results.NotFound();
        if (!await running.StopAsync(id))
            return Results.Conflict(new { message = "This run is not running" });
        await audit.LogAsync("Workflow", run.WorkflowId, "StopRun", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteRun(int id, HttpContext context, [FromServices] WorkflowRunStore runs, [FromServices] AuditService audit, CancellationToken ct)
    {
        var run = await runs.GetAsync(id, ct);
        if (run is null)
            return Results.NotFound();
        if (run.Status == WorkflowRunStatus.Queued)
            return Results.Conflict(new { message = "This run has not started yet. Delete it after it ends" });
        if (run.Status is WorkflowRunStatus.Running or WorkflowRunStatus.Waiting)
            return Results.Conflict(new { message = run.Status == WorkflowRunStatus.Running ? "This run is still running" : "Approval pending in the Inbox" });
        await runs.DeleteAsync(id);
        await audit.LogAsync("Workflow", run.WorkflowId, "DeleteRun", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
        return Results.NoContent();
    }


    private static async Task<IResult> Run(int id, [FromQuery] string? trigger, HttpContext context, [FromServices] WorkflowEngine engine,
        [FromServices] AuditService audit)
    {
        try
        {
            var run = await engine.RunAsync(id, trigger, ct: CancellationToken.None);
            await audit.LogAsync("Workflow", id, "Run", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
            return Results.Ok(run);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new { message = ex.Message });
        }
    }

    private static Task<IResult> Test(int id, string node, HttpRequest request, [FromServices] NodeTester tester, CancellationToken ct) =>
        TestResult(async () => new(await tester.TestAsync(id, node, await JsonItems.ReadAsync(request.Body, ct), ct), new Dictionary<string, NodeResult>()));

    private static Task<IResult> TestDraft(int? id, string node, TestDraftRequest request, HttpContext context, WorkflowService service, StepChainTester tester,
        WorkflowIds ids, AuditService audit, PrivilegedSettingsGuard guard, CancellationToken ct) =>
        TestResult(async () =>
        {
            if (request.Workflow is not { } document)
                throw new InvalidOperationException("Workflow is required");
            var stored = id is { } saved ? await service.GetAsync(saved, ct) ?? throw new KeyNotFoundException("Workflow not found") : null;
            document = ids.ToInternal(document);
            guard.Check(document, stored);
            var rows = request.Rows is { } given ? JsonItems.From(given) : new WorkflowItems();
            var results = (request.Results ?? []).ToDictionary(r => r.Key, r => r.Value.ToDictionary(o => o.Key, o => JsonItems.From(o.Value)));
            // Rows without results are the whole input
            var plan = new StepTestPlan(document, node, request.Results is null ? document.Nodes.Select(n => n.Id) : results.Keys, request.Changed ?? []);
            var draft = await service.PrepareDraftAsync(document, stored, [node, .. plan.Runs.Where(n => !n.Disabled).Select(n => n.Id)], ct);
            await audit.LogAsync("Workflow", id ?? 0, "Step tested", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
            return await tester.TestAsync(draft, plan, results, rows, ct);
        });

    private static async Task<IResult> Check(int? id, WorkflowDocument document, WorkflowIds ids, WorkflowChecker checker, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await checker.CheckAsync(id, ids.ToInternal(document), ct));
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { message = ex.Message });
        }
    }

    private static object Outputs(NodeResult result) => result.Outputs.ToDictionary(o => o.Key, o => new
    {
        o.Value.Columns,
        Items = SampleRows.Take(o.Value.Items, TestRows),
        o.Value.Files,
        Total = o.Value.Items.Count,
        Groups = SampleRows.Groups(result, o.Key, TestRows)
    });

    private static async Task<IResult> TestResult(Func<Task<StepTest>> test)
    {
        try
        {
            var (result, before) = await test();
            return Results.Ok(new { outputs = Outputs(result), warning = result.Warning, steps = before.ToDictionary(s => s.Key, s => new { outputs = Outputs(s.Value), warning = s.Value.Warning }) });
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { message = ex.Message });
        }
        catch (NodeValidationException ex)
        {
            return Results.BadRequest(new { error = ex.Message, errors = ex.Errors });
        }
        catch (Exception ex) when (ex is InvalidOperationException or NodeExecutionException or System.Text.Json.JsonException or HttpRequestException)
        {
            return Results.BadRequest(new { message = ex.Message });
        }
    }

    private static async Task<IResult> List([FromServices] WorkflowService service, [FromServices] WorkflowIds ids, CancellationToken ct) =>
        Results.Ok((await service.ListAsync(ct)).Select(ids.ToPublic));

    private static async Task<IResult> Get(int id, [FromServices] WorkflowService service, [FromServices] WorkflowIds ids, CancellationToken ct) =>
        await service.GetAsync(id, ct) is { } workflow ? Results.Ok(ids.ToPublic(workflow)) : Results.NotFound();

    private static Task<IResult> Create(WorkflowDocument document, HttpContext context, [FromServices] WorkflowService service,
        [FromServices] WorkflowIds ids, [FromServices] AuditService audit, [FromServices] PrivilegedSettingsGuard guard, CancellationToken ct) =>
        Save(null, document, context, service, ids, audit, guard, ct);

    private static Task<IResult> Update(int id, WorkflowDocument document, HttpContext context, [FromServices] WorkflowService service,
        [FromServices] WorkflowIds ids, [FromServices] AuditService audit, [FromServices] PrivilegedSettingsGuard guard, CancellationToken ct) =>
        Save(id, document, context, service, ids, audit, guard, ct);

    private static async Task<IResult> SetActive(int id, SetWorkflowActiveRequest request, HttpContext context, [FromServices] WorkflowService service,
        [FromServices] AuditService audit, CancellationToken ct)
    {
        if (await service.SetActiveAsync(id, request.Active, ct, request.Version) is not { } version)
            return Results.NotFound();
        await audit.LogAsync("Workflow", id, request.Active ? "Activated" : "Deactivated", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
        return request.Version is null ? Results.NoContent() : Results.Ok(new { version });
    }

    private static async Task<IResult> Delete(int id, HttpContext context, [FromServices] WorkflowService service, [FromServices] AuditService audit, CancellationToken ct)
    {
        if (!await service.DeleteAsync(id, ct))
            return Results.NotFound();
        await audit.LogAsync("Workflow", id, "Deleted", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
        return Results.NoContent();
    }

    private static async Task<IResult> Save(int? id, WorkflowDocument document, HttpContext context, WorkflowService service,
        WorkflowIds ids, AuditService audit, PrivilegedSettingsGuard guard, CancellationToken ct)
    {
        var userId = int.TryParse(context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : (int?)null;
        try
        {
            document = ids.ToInternal(document);
            guard.Check(document, id is null ? null : await service.GetAsync(id.Value, ct));
            var saved = await service.SaveAsync(id, document, userId, ct);
            await audit.LogAsync("Workflow", saved.Id ?? 0, id is null ? "Created" : "Updated", context.User.Identity?.Name ?? "Unknown", (string?)null, context);
            return id is null ? Results.Created("/api/workflows", ids.ToPublic(saved)) : Results.Ok(ids.ToPublic(saved));
        }
        catch (NodeValidationException ex)
        {
            return Results.BadRequest(new { error = ex.Message, errors = ex.Errors });
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (Exception ex) when (UniqueName.Violated(ex))
        {
            return UniqueName.Conflict(ex);
        }
    }
}
