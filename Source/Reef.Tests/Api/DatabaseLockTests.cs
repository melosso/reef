using System.Data.Common;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Npgsql;
using Reef.Core.Models;
using Reef.Core.Services;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

// Needs POSTGRES_TEST_CONNECTION, SQLSERVER_TEST_CONNECTION and MYSQL_TEST_CONNECTION
[Collection(ApiCollection.Name)]
public class DatabaseLockTests(ReefApiFactory factory)
{
    private const string SqlServer = "SqlServer";
    private const string Postgres = "PostgreSQL";
    private const string MySql = "MySQL";
    // SLEEP ends without an error when MySQL stops it
    private const string SlowMySql = "SELECT COUNT(*) FROM information_schema.collations a, information_schema.collations b, information_schema.collations c, information_schema.collations d";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _table = $"lock_{Guid.NewGuid():N}";

    [Theory(DisplayName = "A query tries again when a table is locked")]
    [InlineData(SqlServer)]
    [InlineData(Postgres)]
    [InlineData(MySql)]
    public async Task QueryWaitsForLock(string type)
    {
        await CreateTableAsync(type);
        await using var holder = await OpenAsync(type);
        await using var transaction = await holder.BeginTransactionAsync(_ct);
        await holder.ExecuteAsync(type switch
        {
            SqlServer => $"UPDATE {_table} SET qty = 9",
            MySql => $"LOCK TABLES {_table} WRITE",
            _ => $"LOCK TABLE {_table} IN ACCESS EXCLUSIVE MODE"
        }, transaction: transaction);
        var release = Task.Run(async () =>
        {
            await Task.Delay(1500, _ct);
            await transaction.RollbackAsync(_ct);
            if (type == MySql)
                await holder.ExecuteAsync("UNLOCK TABLES");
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
    [InlineData(MySql, "SELECT 1 AS id, SLEEP(2) AS waited")]
    public async Task ClosedConnection(string type, string query)
    {
        if (Server(type) is null)
            Assert.Skip($"No {type} test server");
        var name = $"Close{Guid.NewGuid():N}";
        await using var db = await OpenAsync(type);
        await db.ExecuteAsync(type == Postgres ? $"CREATE DATABASE \"{name}\"" : $"CREATE DATABASE {name}");
        var running = Queries.ExecuteQueryAsync(Connection(type, $";Database={name}"), query, ct: _ct);
        await Task.Delay(1000, _ct);
        var closed = type switch
        {
            SqlServer => await db.ExecuteAsync($"DECLARE @sql nvarchar(max) = ''; SELECT @sql += CONCAT('KILL ', session_id, ';') FROM sys.dm_exec_sessions WHERE database_id = DB_ID('{name}'); IF @sql = '' THROW 50001, 'No session', 1; EXEC(@sql)"),
            MySql => await db.ExecuteAsync($"KILL {await db.ExecuteScalarAsync<long>("SELECT id FROM performance_schema.processlist WHERE db = @name", new { name })}") + 1,
            _ => await db.ExecuteScalarAsync<int>("SELECT COUNT(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = @name", new { name })
        };

        var result = await running;

        closed.Should().NotBe(0);
        result.ErrorMessage.Should().BeNull();
        result.Rows.Should().ContainSingle();
        result.ExecutionTimeMs.Should().BeGreaterThan(0);
    }

    [Theory(DisplayName = "A procedure that times out changes nothing and leaves no lock")]
    [InlineData(SqlServer)]
    [InlineData(Postgres)]
    [InlineData(MySql)]
    public async Task ProcedureTimeout(string type)
    {
        await CreateTableAsync(type);
        await using var db = await OpenAsync(type);
        await db.ExecuteAsync(type switch
        {
            SqlServer => $"CREATE PROCEDURE slow_{_table} AS BEGIN BEGIN TRANSACTION; UPDATE {_table} SET qty = 9; WAITFOR DELAY '00:00:20'; COMMIT; END",
            MySql => $"CREATE PROCEDURE slow_{_table}() BEGIN START TRANSACTION; UPDATE {_table} SET qty = 9; {SlowMySql}; COMMIT; END",
            _ => $"CREATE PROCEDURE slow_{_table}() LANGUAGE plpgsql AS $$ BEGIN UPDATE {_table} SET qty = 9; PERFORM pg_sleep(20); END $$"
        });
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
    [InlineData(MySql, "({{ json.id }}, {{ json.qty }})")]
    public async Task ProcedureValues(string type, string arguments)
    {
        await CreateTableAsync(type);
        await using var db = await OpenAsync(type);
        await db.ExecuteAsync(type switch
        {
            SqlServer => $"CREATE PROCEDURE set_{_table} @id INT, @qty INT AS UPDATE {_table} SET qty = @qty WHERE id = @id",
            MySql => $"CREATE PROCEDURE set_{_table}(p_id INT, p_qty INT) UPDATE {_table} SET qty = p_qty WHERE id = p_id",
            _ => $"CREATE PROCEDURE set_{_table}(p_id text, p_qty text) LANGUAGE sql AS $$ UPDATE {_table} SET qty = p_qty::int WHERE id = p_id::int $$"
        });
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
    [InlineData(MySql, SlowMySql)]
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

    private static string? Server(string type) => Environment.GetEnvironmentVariable(type switch
    {
        SqlServer => "SQLSERVER_TEST_CONNECTION",
        MySql => "MYSQL_TEST_CONNECTION",
        _ => "POSTGRES_TEST_CONNECTION"
    });

    private static Connection Connection(string type, string more = "") => new() { Name = "Lock", Type = type, ConnectionString = Server(type) + more, Hash = "" };

    private async Task<(HttpClient Client, string Connection)> ConnectAsync(string type)
    {
        var client = await factory.CreateAdminClientAsync();
        return (client, await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Lock {Guid.NewGuid():N}", type, connectionString = Server(type), isActive = true, hash = "" }, _ct)));
    }

    private async Task<DbConnection> OpenAsync(string type)
    {
        DbConnection db = type switch
        {
            SqlServer => new SqlConnection(Server(type)),
            MySql => new MySqlConnection(Server(type)),
            _ => new NpgsqlConnection(Server(type))
        };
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
