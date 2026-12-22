using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Core.Database;
using Reef.Core.Services;
using Reef.Legacy.Import;

namespace Reef.Tests.Database;

public sealed class MigrationCliTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reef-import");
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private string Source => Path.Combine(_folder.FullName, "old database.db");
    private string Target => Path.Combine(_folder.FullName, "new database.db");
    private string[] Arguments => ["--from", Source, "--to", Target, "--dry-run"];
    private SqliteConnection OpenSource() => new(new SqliteConnectionStringBuilder { DataSource = Source, Pooling = false }.ToString());

    private string[] Publish => ["--from", Source, "--to", Target];

    private async Task CreateSourceAsync(LegacyLayout layout = LegacyLayout.Tagged)
    {
        var schema = await LegacyDatabase.SchemaAsync(layout, _ct);

        await using var db = OpenSource();
        await db.ExecuteAsync(schema);
        await db.ExecuteAsync("""
            INSERT INTO Connections (Name, Type, ConnectionString, CreatedAt, Hash)
            VALUES ('sensitive', 'Sqlite', 'Data Source=must-never-open.db', datetime('now'), '');
            INSERT INTO Destinations (Name, Type, ConfigurationJson, CreatedAt, Hash)
            VALUES ('sensitive', 1, '{"path":"sensitive"}', datetime('now'), '');
            INSERT INTO Profiles (Name, ConnectionId, Query, OutputDestinationId, CreatedAt, Hash)
            VALUES ('sensitive', 1, 'SELECT * FROM sensitive', 1, datetime('now'), '');
            INSERT INTO ImportProfiles (Name, SourceFilePath, TargetConnectionId, TargetTable, UpsertKeyColumns)
            VALUES ('sensitive import', 'never-read.csv', 1, 'Orders', 'OrderId');
            INSERT INTO Jobs (Name, Type, ProfileId, ScheduleType, IntervalMinutes, CreatedAt, Hash)
            VALUES ('sensitive', 1, 1, 2, 15, datetime('now'), '');
            """);
        if (layout != LegacyLayout.BeforeUlids)
            await db.ExecuteAsync("UPDATE Connections SET Ulid = '01M83Z8BJ9DNZEM1YX9JQVB47W'");
    }

    private async Task<string> RunAsync(int expected, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var result = await MigrationCli.RunAsync(args.Length == 0 ? Arguments : args, output, error, _ct);
        result.Should().Be(expected, error.ToString());
        var report = output.ToString() + error;
        report.Should().NotContain("sensitive").And.NotContain("PWENC:").And.NotContain(_folder.FullName);
        return report;
    }

    [Theory]
    [InlineData(LegacyLayout.Tagged, 4)]
    [InlineData(LegacyLayout.UpgradedApprovals, 4)]
    [InlineData(LegacyLayout.BeforeUlids, 5)]
    public async Task ValidatesKnownLayoutsWithoutPublishing(LegacyLayout layout, int generated)
    {
        await CreateSourceAsync(layout);
        var before = File.ReadAllBytes(Source);
        var report = await RunAsync(0);

        report.Should().Contain("Profiles 1").And.Contain("ImportProfiles 1")
            .And.Contain($"Provisional IDs assigned {generated}").And.Contain("Workflow previews validated 2");
        File.ReadAllBytes(Source).Should().Equal(before);
        _folder.GetFileSystemInfos().Should().ContainSingle().Which.FullName.Should().Be(Source);
    }

    [Theory]
    [InlineData("CREATE TABLE Workflows (Id INTEGER PRIMARY KEY)", "mixed schema")]
    [InlineData("ALTER TABLE Jobs DROP COLUMN Ulid", "mixed schema")]
    [InlineData("UPDATE Jobs SET Ulid = '81M83Z8BJ9DNZEM1YX9JQVB47W'", "Invalid or duplicate")]
    [InlineData("UPDATE Jobs SET Ulid = lower((SELECT Ulid FROM Connections))", "Invalid or duplicate")]
    [InlineData("UPDATE Profiles SET EmailTemplateId = 99", "unresolved reference")]
    [InlineData("PRAGMA foreign_keys=OFF; UPDATE Profiles SET ConnectionId = 99", "foreign key")]
    [InlineData("UPDATE ImportProfiles SET ColumnMappingsJson = 'sensitive'", "Invalid provider or profile JSON")]
    [InlineData("UPDATE Connections SET ConnectionString = 'PWENC:sensitive'", "Credential verification failed")]
    [InlineData("UPDATE Destinations SET ConfigurationJson = '{\"key\":\"PWENC:sensitive\"}'", "Credential verification failed")]
    [InlineData("INSERT INTO ProfileParameters (ProfileId, Name, Type) VALUES (1, 'sensitive', 'text')", "manual review")]
    [InlineData("UPDATE ImportProfiles SET ScheduleType = 'Interval'", "legacy schedule")]
    [InlineData("UPDATE Jobs SET ScheduleType = 8", "could not be converted")]
    [InlineData("UPDATE Jobs SET ProfileId = NULL", "profile ownership")]
    [InlineData("UPDATE Jobs SET ImportProfileId = 1", "profile ownership")]
    [InlineData("UPDATE Jobs SET Type = 6", "profile ownership")]
    [InlineData("UPDATE Jobs SET ScheduleType = 0, DependsOnJobIds = '12'", "job dependencies")]
    [InlineData("INSERT INTO WebhookTriggers (JobId, Token, CreatedAt) VALUES (1, 'sensitive', datetime('now'))", "profile ownership")]
    [InlineData("INSERT INTO WebhookTriggers (ProfileId, ImportProfileId, Token, CreatedAt) VALUES (1, 1, 'sensitive', datetime('now'))", "profile ownership")]
    [InlineData("UPDATE Profiles SET Query = ''", "invalid workflow")]
    [InlineData("UPDATE Profiles SET OutputDestinationId = NULL", "manual review")]
    public async Task BlocksUnresolvedSourcesWithoutWritingOrDisclosingData(string sql, string reason)
    {
        await CreateSourceAsync();
        await using (var db = OpenSource())
            await db.ExecuteAsync(sql);
        var before = File.ReadAllBytes(Source);

        (await RunAsync(1)).Should().Contain(reason);

        File.ReadAllBytes(Source).Should().Equal(before);
        _folder.GetFileSystemInfos().Should().ContainSingle().Which.FullName.Should().Be(Source);
    }

    [Fact]
    public async Task RejectsOverlappingPathsAndExistingTargetFiles()
    {
        await CreateSourceAsync();
        var before = File.ReadAllBytes(Source);
        (await RunAsync(1, "--from", Source, "--to", Source, "--dry-run")).Should().Contain("separate target");
        (await RunAsync(1, "--from", Source, "--to", Source + "-wal", "--dry-run")).Should().Contain("separate target");
        (await RunAsync(1, [.. Arguments, "--from", Target])).Should().Contain("Usage");
        foreach (var suffix in new[] { "-wal", "-shm", "-journal", "" })
        {
            await File.WriteAllTextAsync(Target + suffix, "existing", _ct);
            (await RunAsync(1)).Should().Contain("separate target");
            File.ReadAllText(Target + suffix).Should().Be("existing");
            File.Delete(Target + suffix);
        }
        File.ReadAllBytes(Source).Should().Equal(before);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Approved")]
    [InlineData("Skipped")]
    public async Task UnfinishedApprovalsBlockMigration(string status)
    {
        await CreateSourceAsync();
        await using (var db = OpenSource())
            await db.ExecuteAsync("""
                INSERT INTO ProfileExecutions (ProfileId, StartedAt, Status) VALUES (1, datetime('now'), 'Success');
                INSERT INTO PendingEmailApprovals (Guid, ProfileId, ProfileExecutionId, Recipients, Subject, HtmlBody, Status, CreatedAt, Hash)
                VALUES ('a', 1, 1, 'sensitive', 'sensitive', 'sensitive', @status, datetime('now'), '');
                """, new { status });

        (await RunAsync(1, Publish)).Should().Contain("1 email approvals are unfinished");

        File.Exists(Target).Should().BeFalse();
    }

    [Theory]
    [InlineData(LegacyLayout.Tagged)]
    [InlineData(LegacyLayout.UpgradedApprovals)]
    [InlineData(LegacyLayout.BeforeUlids)]
    public async Task PublishesInactiveWorkflowsAndLeavesTheSourceAlone(LegacyLayout layout)
    {
        await CreateSourceAsync(layout);
        var encryption = new EncryptionService(_folder.FullName, exactRoot: true);
        await using (var source = OpenSource())
            await source.ExecuteAsync("UPDATE ImportProfiles SET SourceType = 'Http', SourceConfig = @config",
                new { config = encryption.Encrypt("""{"url":"https://api.example.com/orders"}""") });
        var before = File.ReadAllBytes(Source);

        await RunAsync(0, Publish);

        File.ReadAllBytes(Source).Should().Equal(before);
        _folder.GetFiles().Select(f => f.FullName).Should().BeEquivalentTo(Source, Target);
        await DatabaseStartup.EnsureSupportedAsync($"Data Source={Target};Pooling=False");
        await using var target = new SqliteConnection($"Data Source={Target};Pooling=False");
        var documents = (await target.QueryAsync<string>("SELECT DocumentJson FROM Workflows")).Select(d => JsonNode.Parse(d)!).ToList();
        documents.Should().HaveCount(2).And.OnlyContain(d => !d["active"]!.GetValue<bool>());
        documents.Should().ContainSingle(d => d.ToJsonString().Contains("https://api.example.com/orders"));
    }

    [Fact]
    public async Task MissingKeysPublishNothing()
    {
        await CreateSourceAsync();

        (await RunAsync(1, Publish)).Should().Contain("original .core directory");

        _folder.GetFileSystemInfos().Should().ContainSingle().Which.FullName.Should().Be(Source);
    }

    [Fact]
    public async Task ReadsCommittedWalRecordsAndLeavesSourceSidecarsAlone()
    {
        await CreateSourceAsync();
        await using var db = OpenSource();
        await db.OpenAsync(_ct);
        await db.ExecuteAsync("PRAGMA journal_mode=WAL; INSERT INTO ImportProfiles (Name, SourceFilePath, TargetConnectionId, TargetTable, UpsertKeyColumns) VALUES ('more', 'orders.csv', 1, 'Orders', 'OrderId')");
        var wal = File.ReadAllBytes(Source + "-wal");
        var main = File.ReadAllBytes(Source);
        await db.CloseAsync();
        File.WriteAllBytes(Source, main);
        File.WriteAllBytes(Source + "-wal", wal);
        var before = _folder.GetFiles().ToDictionary(f => f.FullName, f => File.ReadAllBytes(f.FullName));

        (await RunAsync(0)).Should().Contain("Workflow previews validated 3");

        _folder.GetFiles().Select(f => f.FullName).Should().BeEquivalentTo(before.Keys);
        foreach (var (file, bytes) in before)
            File.ReadAllBytes(file).Should().Equal(bytes);
    }

    public void Dispose() => _folder.Delete(true);
}
