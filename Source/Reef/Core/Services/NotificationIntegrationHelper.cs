// Source/Reef/Core/Services/NotificationIntegrationHelper.cs
// Helper extension methods and utilities for integrating notifications throughout the codebase
// This provides a unified API for sending notifications with best practices built-in

using Reef.Legacy.Models;

namespace Reef.Core.Services;

/// <summary>
/// Extension methods for NotificationService to simplify integration across the application
/// </summary>
public static class NotificationIntegrationHelper
{
    private static Serilog.ILogger Log => Serilog.Log.ForContext<NotificationService>();

    /// <summary>
    /// Send user creation notification (called from AdminService.CreateUserAsync); place this call after user creation succeeds
    /// </summary>
    /// <example>
    /// In AdminService.CreateUserAsync():
    /// var userId = await service.CreateUserAsync(username, password, role);
    /// _notificationService.NotifyUserCreationAsync(username, email);
    /// </example>
    public static void NotifyUserCreationAsync(
        this NotificationService service,
        string username,
        string? email = null)
    {
        try
        {
            // Fire and forget - don't block the response
            _ = Task.Run(async () =>
            {
                try
                {
                    await service.SendNewUserNotificationAsync(username, email ?? $"{username}@local");
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to send user creation notification");
                }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error in NotifyUserCreationAsync");
        }
    }

    /// <summary>
    /// Send API key creation notification (called from AdminService.CreateApiKeyAsync); place this call after API key creation succeeds
    /// </summary>
    /// <example>
    /// In AdminService.CreateApiKeyAsync():
    /// var (keyId, apiKeyValue) = await service.CreateApiKeyAsync(name, permissions, expiresAt);
    /// _notificationService.NotifyApiKeyCreationAsync(name);
    /// </example>
    public static void NotifyApiKeyCreationAsync(
        this NotificationService service,
        string keyName)
    {
        try
        {
            // Fire and forget - don't block the response
            _ = Task.Run(async () =>
            {
                try
                {
                    await service.SendNewApiKeyNotificationAsync(keyName);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to send API key creation notification");
                }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error in NotifyApiKeyCreationAsync");
        }
    }

    /// <summary>
    /// Check database size and send notification if threshold exceeded; called from a background task (recommended: run every 10-60 minutes)
    /// </summary>
    /// <example>
    /// In a hosted background service:
    /// var dbSize = new FileInfo(dbPath).Length;
    /// await _notificationService.SendDatabaseSizeNotificationAsync(dbSize);
    /// </example>
    public static async Task NotifyDatabaseSizeAsync(
        this NotificationService service,
        long currentSizeBytes)
    {
        try
        {
            // This is OK to await - database size check is infrequent and important
            await service.SendDatabaseSizeNotificationAsync(currentSizeBytes);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error in NotifyDatabaseSizeAsync");
        }
    }
}
