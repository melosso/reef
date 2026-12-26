using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Core.Data;
using Reef.Core.Database;
using Reef.Core.Services;

namespace Reef.Tests.Services;

public sealed class DatabaseMaintenanceTests : IDisposable
{
    private const int Megabyte = 1024 * 1024;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reef-maintenance-");
    private readonly DatabaseMaintenance _maintenance;

    public DatabaseMaintenanceTests() => _maintenance = new DatabaseMaintenance(new DatabaseConfig { ConnectionString = ConnectionString });

    private string Database => Path.Combine(_folder.FullName, "Reef.db");
    private string ConnectionString => $"Data Source={Database};Pooling=False";
    private string Backups => Path.Combine(_folder.FullName, "backups");

    public void Dispose() => _folder.Delete(recursive: true);

    private async Task CreateAsync(int freeMegabytes)
    {
        await new DatabaseInitializer(ConnectionString).InitializeAsync();
        await new WorkflowsMigration(ConnectionString).ApplyAsync();
        await using var db = new SqliteConnection(ConnectionString);
        await db.ExecuteAsync("INSERT INTO Workflows (Id, Name, DocumentJson, Version, Hash, CreatedAt, UpdatedAt) VALUES (1, 'kept', '{}', 1, 'h', @now, @now)", new { now = DateTime.UtcNow });
        await db.ExecuteAsync("CREATE TABLE Filler (Data BLOB)");
        for (var i = 0; i < freeMegabytes / 10; i++)
            await db.ExecuteAsync("INSERT INTO Filler VALUES (zeroblob(@size))", new { size = 10 * Megabyte });
        await db.ExecuteAsync("DROP TABLE Filler; PRAGMA wal_checkpoint(TRUNCATE)");
    }

    private string[] Names() => [.. Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Backup_WithOlderBackups_KeepsTheNewestSeven()
    {
        await CreateAsync(0);
        Directory.CreateDirectory(Backups);
        foreach (var day in Enumerable.Range(1, 9))
            await File.WriteAllTextAsync(Path.Combine(Backups, $"reef_backup_202601{day:00}_020000.db"), "old", TestContext.Current.CancellationToken);
        // The file date does not decide the age
        File.SetLastWriteTimeUtc(Path.Combine(Backups, "reef_backup_20260101_020000.db"), DateTime.UtcNow.AddDays(1));
        string[] others = ["reef_backup_before_upgrade.db", "reef_backup_20250101_020000.db.bak", "notes.txt"];
        foreach (var name in others)
            await File.WriteAllTextAsync(Path.Combine(Backups, name), "mine", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(Backups, "reef_backup_20260109_020000.db.partial"), "cut off", TestContext.Current.CancellationToken);

        var created = await _maintenance.BackupAsync();

        Names().Should().BeEquivalentTo([.. others, .. Enumerable.Range(4, 6).Select(day => $"reef_backup_202601{day:00}_020000.db"), Path.GetFileName(created)]);
        await using var copy = new SqliteConnection($"Data Source={created};Pooling=False");
        (await copy.ExecuteScalarAsync<string>("SELECT Name FROM Workflows")).Should().Be("kept");
    }

    [Fact]
    public async Task Backup_WithNewerNames_KeepsTheCreatedBackup()
    {
        await CreateAsync(0);
        Directory.CreateDirectory(Backups);
        foreach (var day in Enumerable.Range(1, 8))
            await File.WriteAllTextAsync(Path.Combine(Backups, $"reef_backup_209901{day:00}_020000.db"), "future", TestContext.Current.CancellationToken);

        var created = await _maintenance.BackupAsync();

        Names().Should().HaveCount(7).And.Contain(Path.GetFileName(created));
    }

    [Fact]
    public async Task Backup_WhenItFails_KeepsOlderBackups()
    {
        Directory.CreateDirectory(Backups);
        foreach (var day in Enumerable.Range(1, 9))
            await File.WriteAllTextAsync(Path.Combine(Backups, $"reef_backup_202601{day:00}_020000.db"), "old", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Database, new string('x', 8192), TestContext.Current.CancellationToken);

        await _maintenance.Invoking(m => m.BackupAsync()).Should().ThrowAsync<SqliteException>();

        Names().Should().HaveCount(9).And.OnlyContain(n => n.EndsWith(".db"));
    }

    [Fact]
    public async Task Compact_WithMuchFreeSpace_ShrinksTheFile()
    {
        await CreateAsync(110);
        new FileInfo(Database).Length.Should().BeGreaterThan(100 * Megabyte);

        (await _maintenance.CompactAsync()).Should().BeGreaterThan(100 * Megabyte);

        new FileInfo(Database).Length.Should().BeLessThan(10 * Megabyte);
        await using var db = new SqliteConnection(ConnectionString);
        (await db.ExecuteScalarAsync<string>("SELECT Name FROM Workflows")).Should().Be("kept");
        (await db.ExecuteScalarAsync<string>("PRAGMA integrity_check")).Should().Be("ok");
    }

    [Theory]
    [InlineData(20, "Success")]
    [InlineData(110, "Running")]
    public async Task Compact_WithLittleFreeSpaceOrARun_LeavesTheFile(int freeMegabytes, string runStatus)
    {
        await CreateAsync(freeMegabytes);
        await using (var db = new SqliteConnection(ConnectionString))
            await db.ExecuteAsync("INSERT INTO WorkflowExecutions (WorkflowId, WorkflowVersion, TriggerNodeId, Status, StartedAt) VALUES (1, 1, 'start', @runStatus, @now)", new { runStatus, now = DateTime.UtcNow });

        (await _maintenance.CompactAsync()).Should().Be(0);

        new FileInfo(Database).Length.Should().BeGreaterThan(freeMegabytes * Megabyte);
    }
}
