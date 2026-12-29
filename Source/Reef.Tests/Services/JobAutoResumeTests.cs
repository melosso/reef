using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Models;
using Reef.Core.Services;

namespace Reef.Tests.Services;

public class JobAutoResumeTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("reef-resume").FullName;

    [Theory(DisplayName = "The scheduler resumes a paused job only when auto resume is on")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Resume(bool enabled)
    {
        var database = new DatabaseConfig { ConnectionString = $"Data Source={Path.Combine(_folder, "Reef.db")};Pooling=False" };
        await new Reef.Core.Data.DatabaseInitializer(database.ConnectionString).InitializeAsync();
        await using var db = new SqliteConnection(database.ConnectionString);
        await db.ExecuteAsync("""
            INSERT INTO Jobs (Name, Type, ScheduleType, IntervalMinutes, Status, NextRunTime, IsEnabled, ConsecutiveFailures, Tags, CreatedAt, Hash)
            VALUES ('nightly', 4, 2, 60, @Failed, @Past, 0, 10, 'circuit-breaker', @Past, '')
            """, new { JobStatus.Failed, Past = DateTime.UtcNow.AddMinutes(-1) });
        var config = new ConfigurationBuilder().AddInMemoryCollection([new("Reef:Jobs:AutoResumeAfterPause", $"{enabled}")]).Build();
        await using var services = new ServiceCollection().AddSingleton(database).AddSingleton<IConfiguration>(config).AddScoped<JobService>().BuildServiceProvider();

        await new JobScheduler(services, config).EnqueueDueJobsAsync(TestContext.Current.CancellationToken);

        (await db.ExecuteScalarAsync<bool>("SELECT IsEnabled FROM Jobs")).Should().Be(enabled);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
