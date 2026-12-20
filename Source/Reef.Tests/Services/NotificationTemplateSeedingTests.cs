using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Core.Data;
using Reef.Core.Notifications;

namespace Reef.Tests.Services;

public class NotificationTemplateSeedingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("reef-seed").FullName;
    private string ConnectionString => $"Data Source={Path.Combine(_folder, "Reef.db")};Pooling=False";

    private async Task<Dictionary<string, (string Subject, string HtmlBody, string? CTAButtonText)>> TemplatesAsync()
    {
        await using var db = new SqliteConnection(ConnectionString);
        var rows = await db.QueryAsync<(string TemplateType, string Subject, string HtmlBody, string? CTAButtonText)>(
            "SELECT TemplateType, Subject, HtmlBody, CTAButtonText FROM NotificationEmailTemplate");
        return rows.ToDictionary(r => r.TemplateType, r => (r.Subject, r.HtmlBody, r.CTAButtonText));
    }

    private async Task ExecuteAsync(string sql, object? args = null)
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.ExecuteAsync(sql, args);
    }

    [Fact]
    public async Task NewDatabaseGetsEveryDefaultTemplate()
    {
        await new DatabaseInitializer(ConnectionString).InitializeAsync();

        var templates = await TemplatesAsync();
        foreach (var type in DefaultNotificationTemplates.Types)
            templates[type].HtmlBody.Should().Be(DefaultNotificationTemplates.Get(type)!.HtmlBody, type);
    }

    [Fact]
    public async Task UpgradeRefreshesUntouchedDefaultsKeepsEditsAndAddsMissingTypes()
    {
        await new DatabaseInitializer(ConnectionString).InitializeAsync();
        var previous = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Services", "Fixtures", "ProfileSuccess.previous.html"), TestContext.Current.CancellationToken);
        await ExecuteAsync("UPDATE NotificationEmailTemplate SET HtmlBody = @previous, Subject = @subject, CTAButtonText = 'View Execution' WHERE TemplateType = 'ProfileSuccess'",
            new { previous = previous.Replace("\n", "\r\n"), subject = "[Reef] Profile '{{ ProfileName }}' executed successfully" });
        await ExecuteAsync("UPDATE NotificationEmailTemplate SET HtmlBody = '<p>ours</p>', Subject = 'Our subject' WHERE TemplateType = 'JobFailure'");
        await ExecuteAsync("DELETE FROM NotificationEmailTemplate WHERE TemplateType = 'NewWebhook'");

        await new DatabaseInitializer(ConnectionString).InitializeAsync();

        var templates = await TemplatesAsync();
        var current = DefaultNotificationTemplates.Get("ProfileSuccess")!;
        templates["ProfileSuccess"].Should().Be((current.Subject, current.HtmlBody, current.CTAButtonText));
        templates["JobFailure"].Should().Be(("Our subject", "<p>ours</p>", DefaultNotificationTemplates.Get("JobFailure")!.CTAButtonText));
        templates["NewWebhook"].HtmlBody.Should().Be(DefaultNotificationTemplates.Get("NewWebhook")!.HtmlBody);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
