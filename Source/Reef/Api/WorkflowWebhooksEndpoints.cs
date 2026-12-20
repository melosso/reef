using Microsoft.AspNetCore.Mvc;
using Reef.Core.PublicIds;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Serilog;

namespace Reef.Api;

public static class WorkflowWebhooksEndpoints
{
    private const int MaxRequestsPerHour = 100;

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/workflows/{id:ulid(Workflows)}/webhooks/{node}/token", CreateToken).RequireAuthorization();
        app.MapPost("/webhooks/workflows/{token}", Trigger);
    }

    private static async Task<IResult> CreateToken(int id, string node, [FromQuery] int? version, HttpContext context, [FromServices] WorkflowService workflows,
        [FromServices] AuditService audit, CancellationToken ct)
    {
        var token = WebhookService.GenerateWebhookToken();
        try
        {
            version = await workflows.SetWebhookTokenHashAsync(id, node, WebhookService.ComputeTokenHash(token), ct, version);
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { message = ex.Message });
        }
        await audit.LogAsync("Workflow", id, "WebhookTokenCreated", context.User.Identity?.Name ?? "Unknown", node, context);
        return Results.Ok(new { url = $"/webhooks/workflows/{token}", token, version });
    }

    // shortcut runs synchronously until callers time out
    private static async Task<IResult> Trigger(string token, HttpRequest request, CancellationToken ct)
    {
        WorkflowItems items;
        try
        {
            items = await JsonItems.ReadAsync(request.Body, ct);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return Results.BadRequest(new { error = "invalid_body", message = $"Request body is not valid JSON: {ex.Message}" });
        }
        return await RunAsync(token, items, request.HttpContext.RequestServices, ct);
    }

    public static async Task<IResult> RunAsync(string token, WorkflowItems items, IServiceProvider services, CancellationToken ct)
    {
        var workflows = services.GetRequiredService<WorkflowService>();
        var webhooks = services.GetRequiredService<WebhookService>();
        if (!WebhookService.IsValidTokenFormat(token) || await workflows.FindWebhookAsync(WebhookService.ComputeTokenHash(token), ct) is not var (workflow, node))
            return Results.NotFound(new { error = "webhook_not_found", message = "Webhook token is invalid or does not exist" });
        if (!workflow.Active)
            return Results.Json(new { error = "workflow_inactive", message = "Enable the workflow to accept webhook calls" }, statusCode: StatusCodes.Status403Forbidden);
        if (!webhooks.CheckRateLimit($"workflow_{workflow.Id}_{node.Id}", MaxRequestsPerHour, 1))
            return Results.Json(new { error = "rate_limit_exceeded", message = $"Webhook allows {MaxRequestsPerHour} calls per hour" }, statusCode: StatusCodes.Status429TooManyRequests);

        var run = await services.GetRequiredService<WorkflowEngine>().RunAsync(workflow.Id!.Value, node.Id, items, ct);
        Log.Information("Webhook started workflow {WorkflowId} run {RunId}", workflow.Id, run.Id);
        return Results.Ok(new { executionId = services.GetRequiredService<PublicIdMap>().ToUlid("WorkflowExecutions", run.Id), status = run.Status, error = run.ErrorMessage });
    }
}
