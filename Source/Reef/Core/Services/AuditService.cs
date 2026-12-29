// Source/Reef/Core/Services/AuditService.cs
// Service for tracking and logging all system changes

using Dapper;
using Microsoft.Data.Sqlite;
using Serilog;
using System.Text.Json;

namespace Reef.Core.Services;

/// <summary>
/// Service for audit logging; tracks all entity changes for compliance and security
/// </summary>
public class AuditService
{
    private readonly string _connectionString;

    public AuditService(DatabaseConfig config)
    {
        _connectionString = config.ConnectionString;
    }

    /// <summary>
    /// Log an audit event
    /// </summary>
    /// <param name="entityType">Type of entity (Connection, Profile, User, etc.)</param>
    /// <param name="entityId">ID of the entity</param>
    /// <param name="action">Action performed (Created, Updated, Deleted, Executed, etc.)</param>
    /// <param name="performedBy">Username who performed the action</param>
    /// <param name="changes">JSON string of changes made (optional)</param>
    /// <param name="context">Optional HTTP context for IP address tracking</param>
    public async Task LogAsync(
        string entityType,
        int entityId,
        string action,
        string performedBy,
        string? changes = null,
        HttpContext? context = null)
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync();

            var ipAddress = context?.Connection?.RemoteIpAddress?.ToString();

            await conn.ExecuteAsync(
                @"INSERT INTO AuditLog (EntityType, EntityId, Action, PerformedBy, Changes, IpAddress, Timestamp) 
                  VALUES (@EntityType, @EntityId, @Action, @PerformedBy, @Changes, @IpAddress, @Timestamp)",
                new
                {
                    EntityType = entityType,
                    EntityId = entityId,
                    Action = action,
                    PerformedBy = performedBy,
                    Changes = changes,
                    IpAddress = ipAddress,
                    Timestamp = DateTime.UtcNow
                });

            Log.Debug("Audit log: {EntityType} {EntityId} {Action} by {PerformedBy}",
                entityType, entityId, action, performedBy);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error logging audit event for {EntityType} {EntityId}",
                entityType, entityId);
            // Don't throw - audit logging should not break normal operations
        }
    }

    /// <summary>
    /// Log an audit event with structured changes object
    /// </summary>
    public async Task LogAsync(
        string entityType,
        int entityId,
        string action,
        string performedBy,
        object? changesObject = null,
        HttpContext? context = null)
    {
        string? changes = null;
        if (changesObject != null)
        {
            try
            {
                changes = JsonSerializer.Serialize(changesObject);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to serialize audit changes object");
            }
        }

        await LogAsync(entityType, entityId, action, performedBy, changes, context);
    }

}