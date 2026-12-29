using System.Data.Common;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Reef.Core.Models;
using Reef.Core.Services;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

// Needs POSTGRES_TEST_CONNECTION and SQLSERVER_TEST_CONNECTION
[Collection(ApiCollection.Name)]
public class DatabaseLockTests(ReefApiFactory factory)
{
    private const string SqlServer = "SqlServer";
    private const string Postgres = "PostgreSQL";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _table = $"lock_{Guid.NewGuid():N}";

    [Theory(DisplayName = "A query tries again when a table is locked")]
    [InlineData(SqlServer)]
    [InlineData(Postgres)]
    public async Task QueryWaitsForLock(string type)
    {
        await CreateTableAsync(type);
        await using var holder = await OpenAsync(type);
        await using var transaction = await holder.BeginTransactionAsync(_ct);
        await holder.ExecuteAsync(type == SqlServer ? $"UPDATE {_table} SET qty = 9" : $"LOCK TABLE {_table} IN ACCESS EXCLUSIVE MODE", transaction: transaction);
        var release = Task.Run(async () =>
        {
            await Task.Delay(1500, _ct);
            await transaction.RollbackAsync(_ct);
        }, _ct);

        // PostgreSQL takes the lock limit from the connection
        var connection = Connection(type, type == Postgres ? ";Options=-c lock_timeout=500" : "");
        var result = await Queries.ExecuteQueryAsync(connection, type == SqlServer ? $"WITH x AS (SELECT 1 AS n) SELECT id FROM {_table} CROSS JOIN x" : $"SELECT id FROM {_table}", commandTimeout: 1, ct: _ct);
        await release;

        result.ErrorMessage.Should().BeNull();
        result.Rows.Should().HaveCount(2);
    }

    [Theory(DisplayName = "A query tries again when the server closes its connection")]
    [InlineData(SqlServer, "EXEC('WAITFOR DELAY ''00:00:02''; SELECT 1 AS id')")]
    [InlineData(Postgres, "SELECT 1 AS id, pg_sleep(2)::text AS waited")]
    public async Task ClosedConnection(string type, string query)
    {
        if (Server(type) is null)
            Assert.Skip($"No {type} test server");
        var name = $"Close{Guid.NewGuid():N}";
        await using var db = await OpenAsync(type);
        await db.ExecuteAsync(type == SqlServer ? $"CREATE DATABASE {name}" : $"CREATE DATABASE \"{name}\"");
        var running = Queries.ExecuteQueryAsync(Connection(type, $";Database={name}"), query, ct: _ct);
        await Task.Delay(1000, _ct);
        var closed = type == SqlServer
            ? await db.ExecuteAsync($"DECLARE @sql nvarchar(max) = ''; SELECT @sql += CONCAT('KILL ', session_id, ';') FROM sys.dm_exec_sessions WHERE database_id = DB_ID('{name}'); IF @sql = '' THROW 50001, 'No session', 1; EXEC(@sql)")
            : await db.ExecuteScalarAsync<int>("SELECT COUNT(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = @name", new { name });

        var result = await running;

        closed.Should().NotBe(0);
        result.ErrorMessage.Should().BeNull();
        result.Rows.Should().ContainSingle();
        result.ExecutionTimeMs.Should().BeGreaterThan(0);
    }

    [Theory(DisplayName = "A procedure that times out changes nothing and leaves no lock")]
    [InlineData(SqlServer)]
    [InlineData(Postgres)]
    public async Task ProcedureTimeout(string type)
    {
        await CreateTableAsync(type);
        await using var db = await OpenAsync(type);
        await db.ExecuteAsync(type == SqlServer
            ? $"CREATE PROCEDURE slow_{_table} AS BEGIN BEGIN TRANSACTION; UPDATE {_table} SET qty = 9; WAITFOR DELAY '00:00:20'; COMMIT; END"
            : $"CREATE PROCEDURE slow_{_table}() LANGUAGE plpgsql AS $$ BEGIN UPDATE {_table} SET qty = 9; PERFORM pg_sleep(20); END $$");
        var (client, connection) = await ConnectAsync(type);
        var id = await CreateChainAsync(client, Node("call", "command", new JsonObject { ["ConnectionId"] = connection, ["Runs"] = "StoredProcedure", ["Command"] = $"slow_{_table}", ["TimeoutSeconds"] = 1 }));

        var run = await RunAsync(client, id);
        var rows = await db.QueryAsync<int>(new CommandDefinition($"SELECT qty FROM {_table}", commandTimeout: 3, cancellationToken: _ct));

        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("1 second");
        rows.Should().Equal(1, 1);
    }

    [Theory(DisplayName = "A procedure gets values from the row")]
    [InlineData(SqlServer, "@id = {{ json.id }}, @qty = {{ json.qty }}")]
    [InlineData(Postgres, "({{ json.id }}, {{ json.qty }})")]
    public async Task ProcedureValues(string type, string arguments)
    {
        await CreateTableAsync(type);
        await using var db = await OpenAsync(type);
        await db.ExecuteAsync(type == SqlServer
            ? $"CREATE PROCEDURE set_{_table} @id INT, @qty INT AS UPDATE {_table} SET qty = @qty WHERE id = @id"
            : $"CREATE PROCEDURE set_{_table}(p_id text, p_qty text) LANGUAGE sql AS $$ UPDATE {_table} SET qty = p_qty::int WHERE id = p_id::int $$");
        var (client, connection) = await ConnectAsync(type);
        var id = await CreateChainAsync(client,
            Node("rows", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = $"SELECT id, id * 10 AS qty FROM {_table}" }),
            Node("call", "command", new JsonObject { ["ConnectionId"] = connection, ["Runs"] = "StoredProcedure", ["Command"] = $"set_{_table}{(type == SqlServer ? " " : "")}{arguments}", ["RunPerRow"] = true }));

        var run = await RunAsync(client, id);

        run["status"]!.GetValue<string>().Should().Be("Success", run["errorMessage"]?.ToString());
        (await db.QueryAsync<int>($"SELECT qty FROM {_table} ORDER BY id")).Should().Equal(10, 20);
    }

    [Theory(DisplayName = "A stopped run ends its procedure")]
    [InlineData(SqlServer, "WAITFOR DELAY '00:00:20'")]
    [InlineData(Postgres, "SELECT pg_sleep(20)")]
    public async Task StoppedRun(string type, string command)
    {
        if (Server(type) is null)
            Assert.Skip($"No {type} test server");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        stop.CancelAfter(1000);
        var timer = Stopwatch.StartNew();

        var act = () => Queries.ExecuteCommandAsync(Connection(type), command, commandTimeout: 30, ct: stop.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        timer.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    private QueryExecutor Queries => factory.Services.CreateScope().ServiceProvider.GetRequiredService<QueryExecutor>();

    private static string? Server(string type) => Environment.GetEnvironmentVariable(type == SqlServer ? "SQLSERVER_TEST_CONNECTION" : "POSTGRES_TEST_CONNECTION");

    private static Connection Connection(string type, string more = "") => new() { Name = "Lock", Type = type, ConnectionString = Server(type) + more, Hash = "" };

    private async Task<(HttpClient Client, string Connection)> ConnectAsync(string type)
    {
        var client = await factory.CreateAdminClientAsync();
        return (client, await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Lock {Guid.NewGuid():N}", type, connectionString = Server(type), isActive = true, hash = "" }, _ct)));
    }

    private async Task<DbConnection> OpenAsync(string type)
    {
        DbConnection db = type == SqlServer ? new SqlConnection(Server(type)) : new NpgsqlConnection(Server(type));
        await db.OpenAsync(_ct);
        return db;
    }

    private async Task CreateTableAsync(string type)
    {
        if (Server(type) is null)
            Assert.Skip($"No {type} test server");
        await using var db = await OpenAsync(type);
        await db.ExecuteAsync($"CREATE TABLE {_table} (id INT PRIMARY KEY, qty INT); INSERT INTO {_table} VALUES (1, 1), (2, 1)");
    }
}
