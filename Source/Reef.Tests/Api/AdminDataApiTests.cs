using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Models;
using Reef.Core.Services;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class AdminDataApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "The name of a deleted user gives a clear message")]
    public async Task DeletedUserName()
    {
        var admin = await factory.CreateAdminClientAsync();
        var user = new { username = $"user{Guid.NewGuid():N}", password = "First-Pass-123", role = "User" };
        var id = await EmailProfiles.IdOfAsync(await admin.PostAsJsonAsync("/api/admin/users", user, _ct));
        (await admin.DeleteAsync($"/api/admin/users/{id}", _ct)).EnsureSuccessStatusCode();

        var again = await admin.PostAsJsonAsync("/api/admin/users", user, _ct);

        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await again.Content.ReadAsStringAsync(_ct)).Should().Contain("taken");
    }

    [Fact(DisplayName = "Cleanup keeps the steps of a run it keeps")]
    public async Task KeptRunSteps()
    {
        var admin = await factory.CreateAdminClientAsync();
        await using var db = new SqliteConnection(factory.Services.GetRequiredService<DatabaseConfig>().ConnectionString);
        var run = await db.ExecuteScalarAsync<int>("""
            INSERT INTO Workflows (Name, DocumentJson, Version, CreatedAt, UpdatedAt, Hash) VALUES (@name, '{"schemaVersion":1,"nodes":[],"edges":[],"notes":[],"maxPasses":1000,"active":false}', 1, @old, @old, '');
            INSERT INTO WorkflowExecutions (WorkflowId, WorkflowVersion, TriggerNodeId, Status, StartedAt) VALUES (last_insert_rowid(), 1, 'start', 'Success', @old) RETURNING Id
            """, new { name = $"Old {Guid.NewGuid():N}", old = DateTime.UtcNow.AddDays(-400) });
        await db.ExecuteAsync("""
            INSERT INTO NodeRuns (WorkflowExecutionId, NodeId, Iteration, Status, StartedAt) VALUES (@run, 'start', 0, 'Success', @old);
            INSERT INTO PendingEmailApprovals (Guid, WorkflowExecutionId, Recipients, Subject, HtmlBody, Status, CreatedAt, Hash) VALUES (@guid, @run, 'a@example.com', 's', 'b', 'Pending', @old, '')
            """, new { run, guid = Guid.NewGuid().ToString(), old = DateTime.UtcNow.AddDays(-400) });

        (await admin.PostAsJsonAsync("/api/admin/danger/clear-old-executions", new { retentionDays = 365 }, _ct)).EnsureSuccessStatusCode();

        (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExecutions WHERE Id = @run", new { run })).Should().Be(1);
        (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM NodeRuns WHERE WorkflowExecutionId = @run", new { run })).Should().Be(1);
    }

    [Fact(DisplayName = "Reef works after a database reset")]
    public async Task ResetDatabase()
    {
        var folder = Directory.CreateTempSubdirectory("reef-reset");
        var config = new DatabaseConfig { ConnectionString = $"Data Source={Path.Combine(folder.FullName, "Reef.db")}" };
        await using (var used = new SqliteConnection(config.ConnectionString))
        {
            await used.ExecuteAsync("PRAGMA journal_mode=WAL; CREATE TABLE Leftover (Id INTEGER)");
            var service = ActivatorUtilities.CreateInstance<AdminService>(factory.Services.CreateScope().ServiceProvider, config);

            (await service.ResetDatabaseAsync()).Should().BeTrue();
        }

        SqliteConnection.ClearAllPools();
        await using var db = new SqliteConnection(config.ConnectionString);
        await using var normal = new SqliteConnection(factory.Services.GetRequiredService<DatabaseConfig>().ConnectionString);
        // Conversion tests add these legacy tables to the shared database
        const string legacy = "'Profiles', 'ProfileExecutions', 'ImportProfiles', 'ImportDeltaSyncState', 'ImportOutputTargets'";
        const string schema = $"SELECT m.name || '.' || c.name FROM sqlite_master m JOIN pragma_table_info(m.name) c WHERE m.type = 'table' AND m.name NOT LIKE 'sqlite_%' AND m.name NOT IN ({legacy}) ORDER BY 1";
        (await db.QueryAsync<string>(schema)).Should().Equal(await normal.QueryAsync<string>(schema));
        (await db.ExecuteScalarAsync<string>("PRAGMA integrity_check")).Should().Be("ok");
        await db.CloseAsync();
        SqliteConnection.ClearAllPools();
        folder.Delete(true);
    }
}
