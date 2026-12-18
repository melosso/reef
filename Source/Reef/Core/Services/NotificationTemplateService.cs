using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using Reef.Core.Notifications;
using Serilog;
using System.Text.Json;

namespace Reef.Core.Services;

/// <summary>
/// Service for managing email templates stored in database
/// Supports CRUD operations, seeding defaults, and template retrieval
/// </summary>
public class NotificationTemplateService
{
    private readonly string _connectionString;

    public NotificationTemplateService(string connectionString)
    {
        _connectionString = connectionString;
    }

    /// <summary>
    /// Get all email templates
    /// </summary>
    public async Task<List<NotificationEmailTemplate>> GetAllAsync()
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT Id, TemplateType, Subject, HtmlBody, IsDefault, CTAButtonText, CTAUrlOverride, CreatedAt, UpdatedAt
                FROM NotificationEmailTemplate
                ORDER BY TemplateType";

            var templates = (await connection.QueryAsync<NotificationEmailTemplate>(sql)).ToList();
            return templates;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error retrieving all email templates");
            return new List<NotificationEmailTemplate>();
        }
    }

    /// <summary>
    /// Get template by type
    /// </summary>
    public async Task<NotificationEmailTemplate?> GetByTypeAsync(string templateType)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                SELECT Id, TemplateType, Subject, HtmlBody, IsDefault, CTAButtonText, CTAUrlOverride, CreatedAt, UpdatedAt
                FROM NotificationEmailTemplate
                WHERE TemplateType = @TemplateType";

            var template = await connection.QueryFirstOrDefaultAsync<NotificationEmailTemplate>(
                sql,
                new { TemplateType = templateType });

            return template;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error retrieving email template for type {TemplateType}", templateType);
            return null;
        }
    }

    /// <summary>
    /// Create a new email template
    /// </summary>
    public async Task<int> CreateAsync(NotificationEmailTemplate template)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                INSERT INTO NotificationEmailTemplate (TemplateType, Subject, HtmlBody, IsDefault, CreatedAt, UpdatedAt)
                VALUES (@TemplateType, @Subject, @HtmlBody, @IsDefault, @CreatedAt, @UpdatedAt);
                SELECT last_insert_rowid();";

            var id = await connection.ExecuteScalarAsync<int>(sql, new
            {
                template.TemplateType,
                template.Subject,
                template.HtmlBody,
                template.IsDefault,
                template.CreatedAt,
                template.UpdatedAt
            });

            Log.Debug("Created email template: {TemplateType} (ID: {Id})", template.TemplateType, id);
            return id;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error creating email template for type {TemplateType}", template.TemplateType);
            throw;
        }
    }

    /// <summary>
    /// Update an existing email template
    /// </summary>
    public async Task<bool> UpdateAsync(NotificationEmailTemplate template)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = @"
                UPDATE NotificationEmailTemplate
                SET Subject = @Subject, HtmlBody = @HtmlBody, IsDefault = @IsDefault,
                    CTAButtonText = @CTAButtonText, CTAUrlOverride = @CTAUrlOverride, UpdatedAt = @UpdatedAt
                WHERE TemplateType = @TemplateType";

            var rowsAffected = await connection.ExecuteAsync(sql, new
            {
                template.TemplateType,
                template.Subject,
                template.HtmlBody,
                template.IsDefault,
                template.CTAButtonText,
                template.CTAUrlOverride,
                template.UpdatedAt
            });

            if (rowsAffected > 0)
            {
                Log.Information("Updated email template: {TemplateType}", template.TemplateType);
            }

            return rowsAffected > 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error updating email template for type {TemplateType}", template.TemplateType);
            throw;
        }
    }

    /// <summary>
    /// Delete an email template
    /// </summary>
    public async Task<bool> DeleteAsync(string templateType)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync();

            const string sql = "DELETE FROM NotificationEmailTemplate WHERE TemplateType = @TemplateType";

            var rowsAffected = await connection.ExecuteAsync(sql, new { TemplateType = templateType });

            if (rowsAffected > 0)
            {
                Log.Information("Deleted email template: {TemplateType}", templateType);
            }

            return rowsAffected > 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error deleting email template for type {TemplateType}", templateType);
            throw;
        }
    }

    /// <summary>
    /// Reset a template to its default version
    /// </summary>
    public async Task<bool> ResetToDefaultAsync(string templateType)
    {
        try
        {
            var defaultTemplate = DefaultNotificationTemplates.Get(templateType);
            if (defaultTemplate == null)
            {
                Log.Warning("No default template found for type {TemplateType}", templateType);
                return false;
            }

            defaultTemplate.UpdatedAt = DateTime.UtcNow;
            return await UpdateAsync(defaultTemplate);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error resetting email template to default for type {TemplateType}", templateType);
            return false;
        }
    }

    /// <summary>
    /// Seed default templates if the table is empty
    /// NOTE: Template seeding is now handled by DatabaseInitializer.SeedNotificationEmailTemplatesAsync()
    /// This method is kept for backward compatibility but delegates to DatabaseInitializer
    /// </summary>
    [Obsolete("Template seeding is now handled by DatabaseInitializer. This method is kept for backward compatibility.")]
    public async Task SeedDefaultTemplatesAsync()
    {
        Log.Debug("NotificationTemplateService.SeedDefaultTemplatesAsync() is deprecated. Templates are now seeded by DatabaseInitializer.");
        await Task.CompletedTask;
    }
}
