using Microsoft.AspNetCore.Mvc;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Triggers;

namespace Reef.Api;

public static class WorkflowWebhooksEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/workflows/{id:ulid(Workflows)}/webhooks/{node}/token", CreateToken).RequireAuthorization();
        app.MapGet("/api/workflows/{id:ulid(Workflows)}/webhooks/{node}/rejections", (int id, string node, [FromServices] TriggerRejections rejections) => rejections.List(id, node)).RequireAuthorization();
        app.MapGet("/api/workflows/{id:ulid(Workflows)}/queues/{node}/status", (int id, string node, [FromServices] QueueListenerService listeners, CancellationToken ct) => listeners.StatusAsync(id, node, ct)).RequireAuthorization();
        app.MapPost("/webhooks/workflows/{token}", (string token, HttpRequest request, [FromServices] WebhookReceiver receiver, CancellationToken ct) => receiver.ReceiveAsync(token, request, ct));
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
}
