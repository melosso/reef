using Microsoft.AspNetCore.Mvc;
using Reef.Core.PublicIds;
using Reef.Core.Secrets;
using Reef.Core.Secrets.Models;
using Reef.Core.Services;

namespace Reef.Api;

public static class SecretsEndpoints
{
    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/secrets").RequireAuthorization();

        group.MapGet("/", (SecretService secrets, CancellationToken ct) => secrets.ListAsync(ct));
        group.MapGet("/{id:ulid(Secrets)}", async (int id, [FromServices] SecretService secrets, CancellationToken ct) =>
            await secrets.GetAsync(id, ct) is { } secret ? Results.Ok(secret) : Results.NotFound());
        group.MapPost("/", Create);
        group.MapPut("/{id:ulid(Secrets)}", Update);
        group.MapDelete("/{id:ulid(Secrets)}", Delete);
    }

    private static async Task<IResult> Create([FromBody] Secret secret, HttpContext context, [FromServices] SecretService secrets, [FromServices] AuditService audit,
        [FromServices] PublicIdMap ids, CancellationToken ct)
    {
        try
        {
            var id = await secrets.CreateAsync(secret, ct);
            await audit.LogAsync("Secret", id, "Created", User(context), (string?)null, context);
            var ulid = ids.ToUlid("Secrets", id);
            return Results.Created($"/api/secrets/{ulid}", new { id = ulid });
        }
        catch (Exception ex) when (UniqueName.Violated(ex))
        {
            return UniqueName.Conflict(ex);
        }
    }

    private static async Task<IResult> Update(int id, [FromBody] Secret secret, HttpContext context, [FromServices] SecretService secrets, [FromServices] AuditService audit, CancellationToken ct)
    {
        try
        {
            if (await secrets.UpdateAsync(id, secret, ct) is not { } saved)
                return Results.NotFound();
            await audit.LogAsync("Secret", id, "Updated", User(context), (string?)null, context);
            return Results.Ok(saved);
        }
        catch (Exception ex) when (UniqueName.Violated(ex))
        {
            return UniqueName.Conflict(ex);
        }
    }

    private static async Task<IResult> Delete(int id, HttpContext context, [FromServices] SecretService secrets, [FromServices] AuditService audit, CancellationToken ct)
    {
        try
        {
            if (!await secrets.DeleteAsync(id, ct))
                return Results.NotFound();
            await audit.LogAsync("Secret", id, "Deleted", User(context), (string?)null, context);
            return Results.Ok();
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new { message = ex.Message });
        }
    }

    private static string User(HttpContext context) => context.User.Identity?.Name ?? "Unknown";
}
