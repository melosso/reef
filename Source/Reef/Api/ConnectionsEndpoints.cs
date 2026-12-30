using Reef.Core.Database.Records;
using Microsoft.AspNetCore.Mvc;
using Reef.Core.Messaging;
using Reef.Core.Models;
using Reef.Core.Secrets;
using Reef.Core.Security;
using Reef.Core.Services;
using Serilog;
using Reef.Core.PublicIds;

namespace Reef.Api;

/// <summary>
/// API endpoints for connection management
/// </summary>
public static class ConnectionsEndpoints
{
    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/api/connections").RequireAuthorization();

        group.MapGet("/", GetAllConnections);
        group.MapPost("/", CreateConnection);
        group.MapPost("/test", TestConnection);
        group.MapGet("/{id:ulid(Connections)}", GetConnectionById);
        group.MapPut("/{id:ulid(Connections)}", UpdateConnection);
        group.MapDelete("/{id:ulid(Connections)}", DeleteConnection);
    }

    private static async Task<IResult> GetAllConnections([FromServices] ConnectionService service)
    {
        try
        {
            var connections = await service.GetAllAsync();
            return Results.Ok(connections.Select(Masked));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error getting all connections");
            return Results.Problem("Error retrieving connections");
        }
    }

    private static async Task<IResult> GetConnectionById(int id, [FromServices] ConnectionService service)
    {
        try
        {
            var connection = await service.GetByIdAsync(id);
            return connection != null ? Results.Ok(Masked(connection)) : Results.NotFound();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error getting connection {Id}", id);
            return Results.Problem("Error retrieving connection");
        }
    }

    private static async Task<IResult> CreateConnection(
        [FromBody] Connection connection,
        [FromServices] ConnectionService service,
        [FromServices] AuditService auditService,
        [FromServices] PublicIdMap ids,
        [FromServices] PrivilegedSettingsGuard guard,
        [FromServices] MessageBrokers brokers,
        [FromServices] ConnectionSecrets secrets,
        HttpContext context)
    {
        if (RequiredName.Check(connection.Name) is { } blank) return blank;
        if (string.IsNullOrWhiteSpace(connection.ConnectionString))
            return Results.BadRequest(new { message = "Enter a connection string", errors = new[] { new { field = "ConnectionString", message = "Enter a connection string" } } });
        guard.Check(connection, null);
        try
        {
            var username = context.User.Identity?.Name ?? "Unknown";
            var userIdClaim = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var userId = int.TryParse(userIdClaim, out var uid) ? (int?)uid : null;

            if (Invalid(connection, brokers, secrets) is { } invalid) return invalid;
            var id = await service.CreateAsync(connection, userId);

            await auditService.LogAsync("Connection", id, "Created", username, null, null);

            var ulid = ids.ToUlid("Connections", id);
            return Results.Created($"/api/connections/{ulid}", new { id = ulid });
        }
        catch (Exception ex) when (UniqueName.Violated(ex))
        {
            return UniqueName.Conflict(ex);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error creating connection");
            return Results.Problem("Error creating connection");
        }
    }

    private static async Task<IResult> UpdateConnection(
        int id,
        [FromBody] Connection connection,
        [FromServices] ConnectionService service,
        [FromServices] AuditService auditService,
        [FromServices] PrivilegedSettingsGuard guard,
        [FromServices] MessageBrokers brokers,
        [FromServices] ConnectionSecrets secrets,
        HttpContext context)
    {
        if (RequiredName.Check(connection.Name) is { } blank) return blank;
        connection.Id = id;
        var stored = await service.GetByIdAsync(id);
        if (stored is null) return Results.NotFound();
        if (string.IsNullOrEmpty(connection.ConnectionString))
        {
            if (connection.Type != stored.Type && (HasOwnFormat(connection.Type, brokers) || HasOwnFormat(stored.Type, brokers)))
                return InvalidConnectionString("Enter a new connection string when changing the type.");
            connection.ConnectionString = stored.ConnectionString;
        }
        else if (Invalid(connection, brokers, secrets) is { } invalid)
        {
            return invalid;
        }
        guard.Check(connection, stored);
        try
        {
            var success = await service.UpdateAsync(connection);

            if (success)
            {
                var username = context.User.Identity?.Name ?? "Unknown";
                await auditService.LogAsync("Connection", id, "Updated", username, null, null);

                // Retrieve and return the updated connection
                var updatedConnection = await service.GetByIdAsync(id);
                return updatedConnection is null ? Results.NotFound() : Results.Ok(Masked(updatedConnection));
            }

            return Results.NotFound();
        }
        catch (Exception ex) when (UniqueName.Violated(ex))
        {
            return UniqueName.Conflict(ex);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error updating connection {Id}", id);
            return Results.Problem("Error updating connection");
        }
    }

    private static async Task<IResult> DeleteConnection(
        int id,
        [FromServices] ConnectionService service,
        [FromServices] AuditService auditService,
        HttpContext context)
    {
        try
        {
            var success = await service.DeleteAsync(id);

            if (success)
            {
                var username = context.User.Identity?.Name ?? "Unknown";
                await auditService.LogAsync("Connection", id, "Deleted", username, (string?)null, null);
                return Results.Ok();
            }

            return Results.NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error deleting connection {Id}", id);
            return Results.Problem("Error deleting connection");
        }
    }

    private static async Task<IResult> TestConnection(
        [FromBody] TestConnectionRequest request,
        CancellationToken ct,
        [FromServices] ConnectionService service)
    {
        try
        {
            var connectionString = request.ConnectionString;
            if (IsCiphertext(connectionString)) return Results.Ok(new TestConnectionResponse { Success = false, Message = PlainText });
            if (string.IsNullOrEmpty(connectionString) && request.ConnectionId is { } storedId && await service.GetByIdAsync(storedId) is { } stored)
            {
                if (request.Type != stored.Type) return InvalidConnectionString("Enter a new connection string when changing the type.");
                connectionString = stored.ConnectionString;
            }
            var (success, message, responseTimeMs) = await service.TestConnectionAsync(request.Type, connectionString, ct);

            // If a ConnectionId is provided, update LastTestedAt and LastTestResult
            if (request.ConnectionId.HasValue)
            {
                await service.UpdateTestResultAsync(request.ConnectionId.Value, request.Type, request.ConnectionString, success, message);
            }

            return Results.Ok(new TestConnectionResponse
            {
                Success = success,
                Message = message,
                ResponseTimeMs = responseTimeMs
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error testing connection");
            // If a ConnectionId is provided, update LastTestedAt and LastTestResult as failed
            if (request.ConnectionId.HasValue)
            {
                await service.UpdateTestResultAsync(request.ConnectionId.Value, request.Type, request.ConnectionString, false, ex.Message);
            }
            return Results.Ok(new TestConnectionResponse
            {
                Success = false,
                Message = ex.Message,
                ResponseTimeMs = 0
            });
        }
    }

    private static IResult? Invalid(Connection connection, MessageBrokers brokers, ConnectionSecrets secrets)
    {
        if (IsCiphertext(connection.ConnectionString)) return InvalidConnectionString(PlainText);
        try
        {
            connection.ConnectionString = secrets.Pin(connection.ConnectionString);
            var settings = secrets.Fill(connection.Type, connection.ConnectionString);
            if (RecordConnection.Supports(connection.Type))
                RecordConnection.Parse(connection.Type, settings);
            brokers.Find(connection.Type)?.Validate(settings);
            return null;
        }
        catch (ArgumentException ex)
        {
            return InvalidConnectionString(ex.Message);
        }
    }

    // A client that sends stored ciphertext would have Reef decrypt it
    private static bool IsCiphertext(string? value) => value?.StartsWith(EncryptionService.EncryptedHeader, StringComparison.Ordinal) == true;

    private const string PlainText = "Enter the connection string as plain text";

    private static bool HasOwnFormat(string type, MessageBrokers brokers) => RecordConnection.Supports(type) || brokers.Find(type) is not null;

    private static IResult InvalidConnectionString(string message) =>
        Results.BadRequest(new { message, errors = new[] { new { field = "ConnectionString", message } } });

    // stored connection strings contain credentials, the api never returns them
    private static Connection Masked(Connection connection)
    {
        connection.ConnectionString = "";
        return connection;
    }
}
