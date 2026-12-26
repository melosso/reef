using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Reef.Core.Services;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;

namespace Reef.Api;

public static class WorkflowHoldsEndpoints
{
    private const int PreviewRows = 50;

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/workflow-holds").RequireAuthorization();
        group.MapGet("/", ([FromQuery] string? status, [FromServices] WorkflowHoldStore holds, CancellationToken ct) => holds.ListAsync(status, ct));
        group.MapGet("/count", async ([FromServices] WorkflowHoldStore holds, CancellationToken ct) => Results.Ok(new { count = await holds.CountAsync(ct) }));
        group.MapGet("/{guid:guid}", Preview);
        group.MapPost("/{guid:guid}/approve", (Guid guid, HttpContext context, [FromServices] WorkflowHoldStore holds, [FromServices] WorkflowEngine engine, [FromServices] AuditService audit) =>
            DecideAsync(guid, true, context, holds, engine, audit));
        group.MapPost("/{guid:guid}/reject", (Guid guid, HttpContext context, [FromServices] WorkflowHoldStore holds, [FromServices] WorkflowEngine engine, [FromServices] AuditService audit) =>
            DecideAsync(guid, false, context, holds, engine, audit));
    }

    private static async Task<IResult> Preview(Guid guid, [FromServices] WorkflowHoldStore holds, [FromServices] WorkflowCheckpointCodec checkpoints, CancellationToken ct)
    {
        if (await holds.GetAsync(guid.ToString(), ct) is not { } hold)
            return Results.NotFound(new { message = "Approval not found" });
        if (hold.Status != WorkflowHoldStatus.Pending || hold.Request.HideRows)
            return Results.Ok(new { hold, sample = (object?)null });
        var saved = checkpoints.Read(hold.Payload);
        var input = saved.Paused.Inputs.Values.First();
        var sample = new { input.Columns, Items = SampleRows.Take(input.Items, PreviewRows, HiddenFields.Of(saved.Workflow, saved.TriggerNodeId)), Files = input.Files.Select(f => f with { Path = f.Name }), Total = input.Items.Count };
        return Results.Ok(new { hold, sample });
    }

    private static async Task<IResult> DecideAsync(Guid guid, bool approve, HttpContext context, WorkflowHoldStore holds, WorkflowEngine engine, AuditService audit)
    {
        if (await holds.GetAsync(guid.ToString(), CancellationToken.None) is not { } hold)
            return Results.NotFound(new { message = "Approval not found" });
        if (!CanDecide(hold, context.User))
            return Results.Forbid();
        if (!approve && !hold.Request.AllowReject)
            return Results.BadRequest(new { message = "This step can only be approved" });
        var user = context.User.Identity?.Name ?? "Unknown";
        if (!await holds.DecideAsync(hold.Guid, approve ? WorkflowHoldStatus.Approved : WorkflowHoldStatus.Rejected, user))
            return Results.Conflict(new { message = "Someone already decided on this approval" });
        hold.DecidedBy = user;
        var run = await engine.ResumeAsync(hold, approve, CancellationToken.None);
        await audit.LogAsync("Workflow", hold.WorkflowId, approve ? "Approve step" : "Reject step", user, hold.StepName, context);
        return Results.Ok(run);
    }

    private static bool CanDecide(WorkflowHold hold, ClaimsPrincipal user) =>
        hold.Request.ApproverRoles is not { Count: > 0 } roles || roles.Any(user.IsInRole);
}
