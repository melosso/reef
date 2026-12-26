using System.Text.Json;
using System.Text.Json.Nodes;
using Reef.Core.PublicIds;
using Reef.Core.Services;
using Reef.Core.Workflows.Catalogs;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using Serilog;

namespace Reef.Core.Workflows.Triggers;

public sealed class WebhookReceiver(WorkflowService workflows, WebhookService limits, WorkflowSecrets secrets, WebhookUploads uploads, TriggerRequestReader reader, TriggerDeliveryStore deliveries,
    TriggerDeliveryRunner runner, TriggerRejections rejections, WorkflowEngine engine, PublicIdMap ids, IServiceScopeFactory scopes, IHostApplicationLifetime lifetime)
{
    public async Task<IResult> ReceiveAsync(string token, HttpRequest request, CancellationToken ct)
    {
        var (found, refused) = await FindAsync(token, ct);
        if (found is not var (workflow, node))
            return refused!;
        var config = node.Config ?? new JsonObject();
        try
        {
            WebhookUploads.LimitBody(request);
            request.EnableBuffering();
            var saves = WebhookSettings.KeepsRequest(config);
            var signed = WebhookSettings.IsSigned(config);
            var body = saves || signed ? await BodyAsync(request, ct) : [];
            if (signed && !WebhookSignature.Matches(config, Secret(config), request.Headers, body, DateTimeOffset.UtcNow))
                return Refuse(workflow, node, StatusCodes.Status401Unauthorized, "invalid_signature", "The signature is missing, wrong or expired");
            if (Limited(workflow, node, config) is { } limited)
                return limited;
            return saves && body.Length <= WebhookSettings.MaxSavedBytes || WebhookSettings.AnswersImmediately(config)
                ? await SaveAndRunAsync(workflow, node, config, request, body, ct)
                : await RunUnsavedAsync(workflow, node, config, request, ct);
        }
        catch (BadHttpRequestException ex)
        {
            return Refuse(workflow, node, ex.StatusCode, "invalid_body", ex.Message);
        }
        catch (JsonException ex)
        {
            return Refuse(workflow, node, StatusCodes.Status400BadRequest, "invalid_body", $"The body is not valid JSON. Check line {ex.LineNumber + 1}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return Refuse(workflow, node, StatusCodes.Status400BadRequest, "invalid_body", ex.Message);
        }
    }

    // The older route parses the body before the checks
    public async Task<IResult> ReceiveRowsAsync(string token, WorkflowItems items, CancellationToken ct)
    {
        var (found, refused) = await FindAsync(token, ct);
        if (found is not var (workflow, node))
            return refused!;
        var config = node.Config ?? new JsonObject();
        if (WebhookSettings.IsSigned(config) || WebhookSettings.KeepsRequest(config) || WebhookSettings.List(config, WorkflowNodeCatalog.RequiredFields).Count > 0)
            return Refuse(workflow, node, StatusCodes.Status400BadRequest, "wrong_url", "Send this request to /webhooks/workflows/ followed by the token");
        return Limited(workflow, node, config) ?? Answer(await engine.RunAsync(workflow.Id!.Value, node.Id, items, lifetime.ApplicationStopping));
    }

    private async Task<((WorkflowDocument Workflow, WorkflowNode Node)? Found, IResult? Refused)> FindAsync(string token, CancellationToken ct)
    {
        if (!WebhookService.IsValidTokenFormat(token) || await workflows.FindWebhookAsync(WebhookService.ComputeTokenHash(token), ct) is not var (workflow, node))
            return (null, Error(StatusCodes.Status404NotFound, "webhook_not_found", "Webhook token is invalid or does not exist"));
        return workflow.Active
            ? ((workflow, node), null)
            : (null, Refuse(workflow, node, StatusCodes.Status403Forbidden, "workflow_inactive", "Enable the workflow to accept webhook calls"));
    }

    private IResult? Limited(WorkflowDocument workflow, WorkflowNode node, JsonObject config)
    {
        var limit = WebhookSettings.MaxPerHour(config);
        return limits.CheckRateLimit($"workflow_{workflow.Id}_{node.Id}", limit, 1)
            ? null
            : Refuse(workflow, node, StatusCodes.Status429TooManyRequests, "rate_limit_exceeded", $"Webhook allows {limit} calls per hour");
    }

    private async Task<IResult> SaveAndRunAsync(WorkflowDocument workflow, WorkflowNode node, JsonObject config, HttpRequest request, byte[] body, CancellationToken ct)
    {
        if (body.Length > WebhookSettings.MaxSavedBytes)
            return Refuse(workflow, node, StatusCodes.Status413PayloadTooLarge, "too_large_to_save", $"Saved requests are limited to {WebhookSettings.MaxSavedBytes / 1024 / 1024} MB");
        var folder = WebhookUploads.NewFolder();
        try
        {
            var items = await reader.ReadAsync(request, config, folder, ct);
            var queued = WebhookSettings.AnswersImmediately(config) || uploads.Accepts(request);
            var key = request.Headers[WebhookSettings.Or(config, WorkflowNodeCatalog.KeyHeader, WorkflowNodeCatalog.DefaultKeyHeader)].ToString();
            var (delivery, isNew) = await deliveries.AddAsync(new TriggerDelivery
            {
                WorkflowId = workflow.Id!.Value,
                NodeId = node.Id,
                DeliveryKey = key.Length == 0 ? null : key,
                Status = queued ? TriggerDeliveryStatus.Pending : TriggerDeliveryStatus.Running,
                Attempts = queued ? 0 : 1
            }, new TriggerRequest(request.ContentType, TriggerRequestReader.SafeHeaders(request, config), TriggerRequestReader.Query(request), body), ct);

            if (!isNew)
            {
                if (delivery.BodyHash != TriggerDeliveryStore.Hash(body))
                    return Refuse(workflow, node, StatusCodes.Status409Conflict, "key_reused", "This key was sent before with a different body");
                if (!await deliveries.RestartAsync(delivery, failedOnly: true, queued, ct))
                    return await RepeatedAsync(delivery, ct);
            }
            ExecutionLogContext.Event("Trigger.Received").Information("Webhook saved delivery {DeliveryId} for workflow {WorkflowId}, {Size} bytes", delivery.Id, workflow.Id, delivery.Size);
            if (queued)
                return Results.Accepted(value: new { deliveryId = ids.ToUlid("TriggerDeliveries", delivery.Id), status = TriggerDeliveryStatus.Pending });
            return Answer(await RunSavedAsync(delivery, items));
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private async Task<WorkflowExecution> RunSavedAsync(TriggerDelivery delivery, WorkflowItems items)
    {
        try
        {
            return await runner.FinishAsync(delivery, await engine.RunAsync(delivery.WorkflowId, delivery.NodeId, items, lifetime.ApplicationStopping, delivery.Id));
        }
        catch (Exception ex)
        {
            await deliveries.FinishAsync(delivery.Id, ex.Message);
            throw;
        }
    }

    private async Task<IResult> RepeatedAsync(TriggerDelivery delivery, CancellationToken ct)
    {
        ExecutionLogContext.Event("Trigger.Duplicate").Information("Delivery {DeliveryId} was sent again", delivery.Id);
        return await deliveries.LatestRunAsync(delivery.Id, ct) is var (runId, status)
            ? Answer(runId, status)
            : Results.Accepted(value: new { deliveryId = ids.ToUlid("TriggerDeliveries", delivery.Id), status = delivery.Status });
    }

    private async Task<IResult> RunUnsavedAsync(WorkflowDocument workflow, WorkflowNode node, JsonObject config, HttpRequest request, CancellationToken ct)
    {
        var folder = WebhookUploads.NewFolder();
        var scope = scopes.CreateAsyncScope();
        var handedOver = false;
        try
        {
            var items = await reader.ReadAsync(request, config, folder, ct);
            if (!uploads.Accepts(request))
                return Answer(await engine.RunAsync(workflow.Id!.Value, node.Id, items, lifetime.ApplicationStopping));
            var (run, finish) = await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().StartAsync(workflow.Id!.Value, node.Id, items, ct);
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
                    await CleanAsync();
                }
            }, CancellationToken.None);
            return Results.Accepted(value: new { executionId = ids.ToUlid("WorkflowExecutions", run.Id), status = run.Status });
        }
        finally
        {
            if (!handedOver)
                await CleanAsync();
        }

        async Task CleanAsync()
        {
            await scope.DisposeAsync();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private string Secret(JsonObject config) =>
        NodeConfig.Text(secrets.Reveal(WorkflowNodeCatalog.Catalog.Find(WorkflowNodeCatalog.Webhook)!, config), WorkflowNodeCatalog.SignatureSecret);

    private static async Task<byte[]> BodyAsync(HttpRequest request, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, ct);
        request.Body.Position = 0;
        return buffer.ToArray();
    }

    private IResult Answer(WorkflowExecution run) => Answer(run.Id, run.Status);

    private IResult Answer(int runId, string status) => Results.Json(new
    {
        executionId = ids.ToUlid("WorkflowExecutions", runId),
        status,
        error = status == WorkflowRunStatus.Failed ? "The run failed" : null
    }, statusCode: status switch
    {
        WorkflowRunStatus.Failed => StatusCodes.Status500InternalServerError,
        WorkflowRunStatus.Waiting or WorkflowRunStatus.Running => StatusCodes.Status202Accepted,
        _ => StatusCodes.Status200OK
    });

    private IResult Refuse(WorkflowDocument workflow, WorkflowNode node, int status, string error, string message)
    {
        rejections.Add(workflow.Id!.Value, node.Id, status, message);
        ExecutionLogContext.Event("Trigger.Rejected").Warning("Webhook of workflow {WorkflowId} refused a request with status {Status}", workflow.Id, status);
        return Error(status, error, message);
    }

    private static IResult Error(int status, string error, string message) => Results.Json(new { error, message }, statusCode: status);
}
