using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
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

    private async Task CreateSourceAsync(bool withUlids = true)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Database", "Fixtures", "v0.5.2.sql");
        var schema = await File.ReadAllTextAsync(path, _ct);
        if (!withUlids)
            schema = schema.ReplaceLineEndings("\n").Replace(",\n    Ulid TEXT NULL", "").Replace(",\n    KeyPrefix TEXT NULL", "");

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
        if (withUlids)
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
    [InlineData(true, 4)]
    [InlineData(false, 5)]
    public async Task ValidatesBothTaggedLayoutsWithoutPublishing(bool withUlids, int generated)
    {
        await CreateSourceAsync(withUlids);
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
    public async Task RejectsMissingDryRunOverlappingPathsAndExistingTargetFiles()
    {
        await CreateSourceAsync();
        var before = File.ReadAllBytes(Source);
        (await RunAsync(1, "--from", Source, "--to", Target)).Should().Contain("publication is unavailable");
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
