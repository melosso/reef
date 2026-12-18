using Dapper;
using Microsoft.Data.Sqlite;
using Serilog;

namespace Reef.Core.Notifications;

/// <summary>Adds missing default notification templates and replaces untouched earlier defaults on every startup</summary>
public static class NotificationTemplateSeeder
{
    public static async Task SyncAsync(SqliteConnection connection)
    {
        try
        {
            await ApplyAsync(connection);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Error seeding notification email templates");
        }
    }

    private static async Task ApplyAsync(SqliteConnection connection)
    {
        var stored = (await connection.QueryAsync<(string TemplateType, string Subject, string HtmlBody, string? CTAButtonText)>(
                "SELECT TemplateType, Subject, HtmlBody, CTAButtonText FROM NotificationEmailTemplate"))
            .ToDictionary(r => r.TemplateType);
        var now = DateTime.UtcNow.ToString("o");

        foreach (var template in DefaultNotificationTemplates.Types.Select(t => DefaultNotificationTemplates.Get(t)!))
        {
            var type = template.TemplateType;
            if (!stored.TryGetValue(type, out var row))
            {
                await connection.ExecuteAsync(
                    """
                    INSERT INTO NotificationEmailTemplate (TemplateType, Subject, HtmlBody, IsDefault, CTAButtonText, CreatedAt, UpdatedAt)
                    VALUES (@TemplateType, @Subject, @HtmlBody, 1, @CTAButtonText, @Now, @Now)
                    """,
                    new { TemplateType = type, template.Subject, template.HtmlBody, template.CTAButtonText, Now = now });
                Log.Information("Added default notification template {TemplateType}", type);
            }
            else if (PreviousNotificationTemplates.IsPreviousBody(type, row.HtmlBody))
            {
                await connection.ExecuteAsync(
                    """
                    UPDATE NotificationEmailTemplate
                    SET Subject = @Subject, HtmlBody = @HtmlBody, IsDefault = 1, CTAButtonText = @CTAButtonText, UpdatedAt = @Now
                    WHERE TemplateType = @TemplateType
                    """,
                    new
                    {
                        TemplateType = type,
                        Subject = PreviousNotificationTemplates.IsPreviousSubject(type, row.Subject) ? template.Subject : row.Subject,
                        template.HtmlBody,
                        CTAButtonText = PreviousNotificationTemplates.IsPreviousCta(type, row.CTAButtonText) ? template.CTAButtonText : row.CTAButtonText,
                        Now = now
                    });
                Log.Information("Updated notification template {TemplateType} to the current default", type);
            }
        }
    }
}
