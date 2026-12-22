using Microsoft.AspNetCore.Mvc;
using Reef.Core.PublicIds;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;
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

    // shortcut JSON calls run synchronously until callers time out, uploads already run in the background
    private static async Task<IResult> Trigger(string token, HttpRequest request, [FromServices] IServiceScopeFactory scopes, [FromServices] IHostApplicationLifetime lifetime, CancellationToken ct)
    {
        var services = request.HttpContext.RequestServices;
        var (workflow, node, refused) = await AdmitAsync(token, services, ct);
        if (refused is not null)
            return refused;
        WebhookUploads.LimitBody(request);
        if (services.GetRequiredService<WebhookUploads>().Accepts(request))
            return await RunUploadAsync(workflow!, node!, request, scopes, lifetime, ct);

        WorkflowItems items;
        try
        {
            items = await JsonItems.ReadAsync(request.Body, ct);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return Results.BadRequest(new { error = "invalid_body", message = $"Request body is not valid JSON: {ex.Message}" });
        }
        return await RunAsync(workflow!, node!, items, services, ct);
    }

    public static async Task<IResult> RunAsync(string token, WorkflowItems items, IServiceProvider services, CancellationToken ct)
    {
        var (workflow, node, refused) = await AdmitAsync(token, services, ct);
        return refused ?? await RunAsync(workflow!, node!, items, services, ct);
    }

    private static async Task<(WorkflowDocument? Workflow, WorkflowNode? Node, IResult? Refused)> AdmitAsync(string token, IServiceProvider services, CancellationToken ct)
    {
        if (!WebhookService.IsValidTokenFormat(token) || await services.GetRequiredService<WorkflowService>().FindWebhookAsync(WebhookService.ComputeTokenHash(token), ct) is not var (workflow, node))
            return (null, null, Results.NotFound(new { error = "webhook_not_found", message = "Webhook token is invalid or does not exist" }));
        if (!workflow.Active)
            return (null, null, Results.Json(new { error = "workflow_inactive", message = "Enable the workflow to accept webhook calls" }, statusCode: StatusCodes.Status403Forbidden));
        if (!services.GetRequiredService<WebhookService>().CheckRateLimit($"workflow_{workflow.Id}_{node.Id}", MaxRequestsPerHour, 1))
            return (null, null, Results.Json(new { error = "rate_limit_exceeded", message = $"Webhook allows {MaxRequestsPerHour} calls per hour" }, statusCode: StatusCodes.Status429TooManyRequests));
        return (workflow, node, null);
    }

    private static async Task<IResult> RunAsync(WorkflowDocument workflow, WorkflowNode node, WorkflowItems items, IServiceProvider services, CancellationToken ct)
    {
        var run = await services.GetRequiredService<WorkflowEngine>().RunAsync(workflow.Id!.Value, node.Id, items, ct);
        Log.Information("Webhook started workflow {WorkflowId} run {RunId}", workflow.Id, run.Id);
        return Results.Ok(new { executionId = services.GetRequiredService<PublicIdMap>().ToUlid("WorkflowExecutions", run.Id), status = run.Status, error = run.ErrorMessage is null ? null : "The run failed" });
    }

    private static async Task<IResult> RunUploadAsync(WorkflowDocument workflow, WorkflowNode node, HttpRequest request, IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, CancellationToken ct)
    {
        var services = request.HttpContext.RequestServices;
        var uploads = services.GetRequiredService<WebhookUploads>();
        var folder = WebhookUploads.CreateFolder();
        var scope = scopes.CreateAsyncScope();
        var handedOver = false;
        try
        {
            var files = await uploads.SaveAsync(request, folder, ct);
            if (files.Count == 0)
                return Results.BadRequest(new { error = "invalid_body", message = "The request has no file" });
            var (run, finish) = await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().StartAsync(workflow.Id!.Value, node.Id, new WorkflowItems { Files = files }, ct);
            handedOver = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    await finish(lifetime.ApplicationStopping);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Webhook run {RunId} of workflow {WorkflowId} stopped", run.Id, workflow.Id);
                }
                finally
                {
                    await scope.DisposeAsync();
                    Directory.Delete(folder, recursive: true);
                }
            }, CancellationToken.None);
            Log.Information("Webhook upload started workflow {WorkflowId} run {RunId}", workflow.Id, run.Id);
            return Results.Accepted(value: new { executionId = services.GetRequiredService<PublicIdMap>().ToUlid("WorkflowExecutions", run.Id), status = run.Status });
        }
        catch (InvalidDataException ex)
        {
            return Results.BadRequest(new { error = "invalid_body", message = ex.Message });
        }
        finally
        {
            if (!handedOver)
            {
                await scope.DisposeAsync();
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
