using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Services;
using Reef.Core.Workflows;
using Reef.Core.Workflows.Engine;
using Reef.Legacy.Import;
using Reef.Tests.Database;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public sealed class MigratedDatabaseApiTests(ReefApiFactory factory) : IAsyncDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reef-migrated");
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private string Source => Path.Combine(_folder.FullName, "old.db");
    private string Target => Path.Combine(_folder.FullName, "new.db");
    private string Shop => Path.Combine(_folder.FullName, "shop.db");

    private Serilog.ILogger? _sharedLog;

    private static SqliteConnection Open(string path) => new($"Data Source={path};Pooling=False");

    // Row hash as v0.5.2 stored it
    private static string Hash(int id, string email) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"REEFID:{id}|Email={email};reef_id={id};")));

    [Fact(DisplayName = "Mail sent by v0.5.2 is not queued again after migration, a changed row is")]
    public async Task SentMailIsNotQueuedAgain()
    {
        await CreateSourceAsync();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var keys = factory.Services.GetRequiredService<EncryptionService>().KeyDirectory;

        (await MigrationCli.RunAsync(["--from", Source, "--to", Target, "--keys", keys], output, error, _ct)).Should().Be(0, error.ToString());

        await using var host = await StartOnTargetAsync();
        await using var scope = host.Services.CreateAsyncScope();
        var workflow = (await scope.ServiceProvider.GetRequiredService<WorkflowService>().ListAsync(_ct)).Should().ContainSingle().Subject;
        workflow.Active.Should().BeFalse();
        var preview = scope.ServiceProvider.GetRequiredService<SyncPreviewer>();
        var engine = scope.ServiceProvider.GetRequiredService<WorkflowEngine>();

        (await preview.PreviewAsync(workflow, "deltasync", _ct)).Should().BeEquivalentTo(new { New = 0, Changed = 0, Unchanged = 2 });
        (await engine.RunAsync(workflow.Id!.Value, null, ct: _ct)).Status.Should().Be("Success");
        (await StatusesAsync()).Should().Equal("Sent");

        await using (var shop = Open(Shop))
            await shop.ExecuteAsync("UPDATE Customers SET Email = 'changed@example.com' WHERE Id = 2");
        (await preview.PreviewAsync(workflow, "deltasync", _ct)).Should().BeEquivalentTo(new { New = 0, Changed = 1, Unchanged = 1 });
        (await engine.RunAsync(workflow.Id!.Value, null, ct: _ct)).Status.Should().Be("Success");
        (await StatusesAsync()).Should().Equal("Sent", "Pending");
    }

    private async Task<IEnumerable<string>> StatusesAsync()
    {
        await using var db = Open(Target);
        return await db.QueryAsync<string>("SELECT Status FROM PendingEmailApprovals ORDER BY Id");
    }

    private async Task CreateSourceAsync()
    {
        await using (var shop = Open(Shop))
            await shop.ExecuteAsync("CREATE TABLE Customers (Id INTEGER PRIMARY KEY, Email TEXT); INSERT INTO Customers VALUES (1, 'a@example.com'), (2, 'b@example.com')");
        await using var db = Open(Source);
        await db.ExecuteAsync(await LegacyDatabase.SchemaAsync(LegacyLayout.UpgradedApprovals, _ct));
        await db.ExecuteAsync("""
            INSERT INTO Connections (Name, Type, ConnectionString, CreatedAt, Hash) VALUES ('Shop', 'Sqlite', @shop, datetime('now'), '');
            INSERT INTO Destinations (Name, Type, ConfigurationJson, CreatedAt, Hash) VALUES ('Mail', 10, @smtp, datetime('now'), '');
            INSERT INTO QueryTemplates (Name, Type, Template, OutputFormat, CreatedAt, Hash) VALUES ('Mail', @scriban, '<p>{{ rows[0].Email }}</p>', 'HTML', datetime('now'), '');
            INSERT INTO Profiles (Name, ConnectionId, Query, OutputDestinationId, IsEmailExport, EmailTemplateId, EmailRecipientsColumn, UseHardcodedSubject, EmailSubjectHardcoded,
                EmailApprovalRequired, DeltaSyncEnabled, DeltaSyncReefIdColumn, IsEnabled, CreatedAt, Hash)
            VALUES ('Welcome', 1, 'SELECT Id AS reef_id, Email FROM Customers', 1, 1, 1, 'Email', 1, 'Hi', 1, 1, 'reef_id', 1, datetime('now'), '');
            INSERT INTO Jobs (Name, Type, ProfileId, ScheduleType, IntervalMinutes, CreatedAt, Hash) VALUES ('Welcome', 1, 1, 2, 1, datetime('now'), '');
            INSERT INTO ProfileExecutions (ProfileId, StartedAt, Status) VALUES (1, datetime('now'), 'Success');
            INSERT INTO DeltaSyncState (ProfileId, ReefId, RowHash, LastSeenExecutionId) VALUES (1, '1', @first, 1), (1, '2', @second, 1);
            INSERT INTO PendingEmailApprovals (Guid, ProfileId, ProfileExecutionId, Recipients, Subject, HtmlBody, Status, SentAt, CreatedAt, Hash)
            VALUES ('sent', 1, 1, '[REDACTED]', 'Hi', '[REDACTED]', 'Sent', datetime('now'), datetime('now'), '');
            """, new
        {
            shop = $"Data Source={Shop}",
            smtp = JsonSerializer.Serialize(EmailProfiles.Smtp(9)),
            scriban = (int)Core.Models.QueryTemplateType.ScribanTemplate,
            first = Hash(1, "a@example.com"),
            second = Hash(2, "b@example.com")
        });
    }

    // The shared host reads these variables only while it starts
    private async Task<ReefApiFactory> StartOnTargetAsync()
    {
        await factory.SeededAdminAsync();
        _sharedLog = Serilog.Log.Logger;
        string[] names = ["DATABASE_PATH", "Serilog__WriteTo__0__Args__path"];
        var before = names.Select(Environment.GetEnvironmentVariable).ToArray();
        var host = new ReefApiFactory();
        try
        {
            Environment.SetEnvironmentVariable("DATABASE_PATH", Target);
            _ = host.Services;
            return host;
        }
        finally
        {
            for (var i = 0; i < names.Length; i++)
                Environment.SetEnvironmentVariable(names[i], before[i]);
        }
    }

    public async ValueTask DisposeAsync()
    {
        // The second host replaces the shared logger and closes it when it stops
        if (_sharedLog is not null)
        {
            for (var i = 0; i < 1000 && Serilog.Log.Logger != Serilog.Core.Logger.None; i++)
                await Task.Delay(10, CancellationToken.None);
            Serilog.Log.Logger = _sharedLog;
        }

        SqliteConnection.ClearAllPools();
        _folder.Delete(true);
    }
}
