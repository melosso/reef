using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Models;
using Reef.Core.Services;
using Reef.Helpers;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class ApprovedEmailSenderTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "An approved email is sent once when its status cannot be saved")]
    public async Task SentOnce()
    {
        var client = await factory.CreateAdminClientAsync();
        var destination = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new { name = $"Pickup {Guid.NewGuid():N}", type = "Email", configurationJson = """{"EmailProvider":"pickup","FromAddress":"reef@example.com"}""" }, _ct));
        var guid = Guid.NewGuid().ToString();
        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");
        await db.OpenAsync(_ct);
        await db.ExecuteAsync($"""
            CREATE TRIGGER block_status BEFORE UPDATE ON PendingEmailApprovals WHEN NEW.Guid = '{guid}' AND NEW.Status IN ('Sent', 'Failed') BEGIN SELECT RAISE(ABORT, 'disk full'); END;
            INSERT INTO PendingEmailApprovals (Guid, DestinationId, Recipients, Subject, HtmlBody, Status, ApprovedAt, CreatedAt, Hash)
            VALUES ('{guid}', (SELECT Id FROM Destinations WHERE Ulid = '{destination}'), 'test@example.com', '{guid}', 'text', 'Approved', '2026-01-01', '2026-01-01', 'test');
            """);
        var sender = new ApprovedEmailSenderService(factory.Services.GetRequiredService<DatabaseConfig>(), factory.Services.GetRequiredService<IServiceScopeFactory>());

        await sender.ProcessApprovedEmailsAsync(_ct);
        await db.ExecuteAsync("DROP TRIGGER block_status");
        await sender.ProcessApprovedEmailsAsync(_ct);

        Directory.EnumerateFiles(Path.Combine(ExportRoot.Path, "mail")).Count(f => File.ReadAllText(f).Contains(guid)).Should().Be(1);
        await new JobService(factory.Services.GetRequiredService<DatabaseConfig>(), factory.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()).ResetInterruptedRunsAsync();
        (await db.ExecuteScalarAsync<string>("SELECT Status || ': ' || ErrorMessage FROM PendingEmailApprovals WHERE Guid = @guid", new { guid })).Should().Be("Failed: Reef stopped while it sent this email. Check if it arrived.");
    }
}
