using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Core.Data;
using Reef.Core.Models;

namespace Reef.Tests.Services;

public sealed class DefaultCleanupJobTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("reef-cleanup-job");
    private string ConnectionString => $"Data Source={Path.Combine(_folder.FullName, "Reef.db")};Pooling=False";

    [Fact]
    public async Task NewDatabaseGetsDailyCleanupJobThatStaysDeletedAfterRestart()
    {
        await StartAsync();

        await using var db = new SqliteConnection(ConnectionString);
        var job = await db.QuerySingleAsync<(int Type, int ScheduleType, bool IsEnabled, DateTime NextRunTime)>("SELECT Type, ScheduleType, IsEnabled, NextRunTime FROM Jobs");
        job.Type.Should().Be((int)JobType.Cleanup);
        job.ScheduleType.Should().Be((int)ScheduleType.Daily);
        job.IsEnabled.Should().BeTrue();
        job.NextRunTime.Should().BeAfter(DateTime.UtcNow);

        await db.ExecuteAsync("DELETE FROM Jobs");
        await StartAsync();

        (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Jobs")).Should().Be(0);
    }

    private async Task StartAsync()
    {
        var initializer = new DatabaseInitializer(ConnectionString);
        await initializer.InitializeAsync();
        await initializer.SeedSampleDataAsync();
    }

    public void Dispose() => _folder.Delete(true);
}
