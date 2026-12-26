using System.Diagnostics;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Core.Data;
using Reef.Core.Database;
using Reef.Helpers;

namespace Reef.Tests.Database;

public sealed class DatabaseStartupTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reef-startup");
    private string Database => Path.Combine(_folder.FullName, "Reef.db");
    private string ConnectionString => $"Data Source={Database};Pooling=False";

    [Theory]
    [InlineData(false, "Unsupported Reef database")]
    [InlineData(true, "Unsupported or mixed schema")]
    public async Task ServerAndDryRunLeaveLegacyDatabaseUntouched(bool migrate, string message)
    {
        await using (var db = new SqliteConnection(ConnectionString))
            await db.ExecuteAsync("CREATE TABLE Profiles (Id INTEGER PRIMARY KEY, Name TEXT); INSERT INTO Profiles VALUES (1, 'Orders')");
        var before = File.ReadAllBytes(Database);
        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { typeof(Program).Assembly.Location },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment =
            {
                ["ConnectionStrings__Reef"] = ConnectionString,
                ["Serilog__WriteTo__0__Args__path"] = Path.Combine(_folder.FullName, "log", "reef-.log")
            }
        };
        if (migrate)
            foreach (var arg in new[] { "migrate", "--from", Database, "--to", Database + ".new", "--dry-run" })
                start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }

        process.ExitCode.Should().Be(1);
        (await output + await error).Should().Contain(message);
        _folder.GetFiles().Should().ContainSingle().Which.FullName.Should().Be(Database);
        File.ReadAllBytes(Database).Should().Equal(before);
    }

    [Fact]
    public async Task DetectsLegacyTablesInUncheckpointedWalWithoutChangingEitherFile()
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync(TestContext.Current.CancellationToken);
        await db.ExecuteAsync("PRAGMA journal_mode=WAL; CREATE TABLE ImportProfiles (Id INTEGER PRIMARY KEY)");
        var before = File.ReadAllBytes(Database);
        var wal = File.ReadAllBytes(Database + "-wal");

        var check = () => DatabaseStartup.EnsureSupportedAsync(ConnectionString);

        await check.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Unsupported Reef database*");
        File.ReadAllBytes(Database).Should().Equal(before);
        File.ReadAllBytes(Database + "-wal").Should().Equal(wal);
    }

    [Fact]
    public async Task AcceptsNewEmptyResetAndWorkflowDatabases()
    {
        await DatabaseStartup.EnsureSupportedAsync(ConnectionString);
        _folder.GetFiles().Should().BeEmpty();
        File.WriteAllBytes(Database, []);
        await DatabaseStartup.EnsureSupportedAsync(ConnectionString);
        await new DatabaseInitializer(ConnectionString).InitializeAsync();
        await DatabaseStartup.EnsureSupportedAsync(ConnectionString);
        await new WorkflowsMigration(ConnectionString).ApplyAsync();
        await new UlidMigration(ConnectionString).ApplyAsync();
        await DatabaseStartup.EnsureSupportedAsync(ConnectionString);
        await using (var db = new SqliteConnection(ConnectionString))
            await db.ExecuteAsync("DROP TABLE TriggerDeliveries");
        await DatabaseStartup.EnsureSupportedAsync(ConnectionString);
        await using (var db = new SqliteConnection(ConnectionString))
            await db.ExecuteAsync("DROP TABLE Secrets");
        await DatabaseStartup.EnsureSupportedAsync(ConnectionString);
        await using (var db = new SqliteConnection(ConnectionString))
            await db.ExecuteAsync($"PRAGMA application_id = {DevelopmentDemo.ApplicationId}");
        await DatabaseStartup.EnsureSupportedAsync(ConnectionString);
    }

    [Theory]
    [InlineData("CREATE TABLE ImportProfiles (Id INTEGER PRIMARY KEY)")]
    [InlineData("CREATE TABLE ProfileExecutions (Id INTEGER PRIMARY KEY)")]
    [InlineData("CREATE TABLE OtherData (Id INTEGER PRIMARY KEY)")]
    [InlineData("ALTER TABLE Workflows RENAME COLUMN DocumentJson TO Unknown")]
    [InlineData("PRAGMA user_version = 1")]
    [InlineData("PRAGMA application_id = 123")]
    public async Task RejectsMixedAndUnknownFormats(string change)
    {
        await new DatabaseInitializer(ConnectionString).InitializeAsync();
        await new WorkflowsMigration(ConnectionString).ApplyAsync();
        await using (var db = new SqliteConnection(ConnectionString))
            await db.ExecuteAsync(change);
        var before = File.ReadAllBytes(Database);

        var check = () => DatabaseStartup.EnsureSupportedAsync(ConnectionString);

        await check.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Unsupported Reef database*");
        File.ReadAllBytes(Database).Should().Equal(before);
    }

    public void Dispose() => _folder.Delete(true);
}
