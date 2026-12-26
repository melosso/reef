using System.Net.Mime;
using Microsoft.AspNetCore.Mvc;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;

namespace Reef.Api;

public static class WorkflowRequestsEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/workflow-executions/{id:ulid(WorkflowExecutions)}/request", View).RequireAuthorization();
        app.MapGet("/api/workflow-executions/{id:ulid(WorkflowExecutions)}/request/body", Download).RequireAuthorization(policy => policy.RequireRole("Admin"));
    }

    private static async Task<IResult> View(int id, [FromQuery] bool? reveal, HttpContext context, [FromServices] WorkflowRunStore runs, [FromServices] WorkflowService workflows,
        [FromServices] TriggerDeliveryStore deliveries, [FromServices] AuditService audit, CancellationToken ct)
    {
        if (reveal == true && !context.User.IsInRole("Admin"))
            return Results.Forbid();
        if (await FindAsync(id, runs, deliveries, ct) is not var (run, delivery))
            return NotSaved();
        var workflow = await workflows.GetAsync(run.WorkflowId, ct);
        var hidden = workflow is null ? HiddenFields.None : HiddenFields.Of(workflow, run.TriggerNodeId);
        if (reveal == true)
            await AuditAsync(run, context, audit);
        return Results.Ok(TriggerRequestViewer.View(delivery, deliveries.Request(delivery), reveal == true ? HiddenFields.None : hidden, hidden.Any));
    }

    private static async Task<IResult> Download(int id, HttpContext context, [FromServices] WorkflowRunStore runs, [FromServices] TriggerDeliveryStore deliveries,
        [FromServices] AuditService audit, CancellationToken ct)
    {
        if (await FindAsync(id, runs, deliveries, ct) is not var (run, delivery))
            return NotSaved();
        await AuditAsync(run, context, audit);
        // Never served as a page
        return Results.File(deliveries.Request(delivery).Body, MediaTypeNames.Application.Octet, "request-body");
    }

    private static async Task<(WorkflowExecution Run, TriggerDelivery Delivery)?> FindAsync(int id, WorkflowRunStore runs, TriggerDeliveryStore deliveries, CancellationToken ct) =>
        await runs.GetAsync(id, ct) is { TriggerDeliveryId: { } deliveryId } run && await deliveries.GetAsync(deliveryId, ct) is { } delivery ? (run, delivery) : null;

    private static Task AuditAsync(WorkflowExecution run, HttpContext context, AuditService audit) =>
        audit.LogAsync("Workflow", run.WorkflowId, "RequestRevealed", context.User.Identity?.Name ?? "Unknown", (string?)null, context);

    private static IResult NotSaved() => Results.NotFound(new { message = "This run has no saved request" });
}
