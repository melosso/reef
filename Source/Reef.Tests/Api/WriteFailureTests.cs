using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Npgsql;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WriteFailureTests(ReefApiFactory factory)
{
    private static readonly string? Postgres = Environment.GetEnvironmentVariable("POSTGRES_TEST_CONNECTION");
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _database = $"Data Source={Path.Combine(factory.DataFolder, $"write-{Guid.NewGuid():N}.db")};Pooling=False";

    private async Task ExecuteAsync(string sql)
    {
        await using var db = new SqliteConnection(_database);
        await db.ExecuteAsync(sql);
    }

    private async Task<string> ConnectAsync(HttpClient client, string type, string connectionString) =>
        await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Write {Guid.NewGuid():N}", type, connectionString, isActive = true, hash = "" }, _ct));

    private static JsonObject Write(string connection, string table, string load = "Upsert") => Node("save", "write",
        new JsonObject { ["To"] = "Database", ["ConnectionId"] = connection, ["Table"] = table, ["Load"] = load, ["KeyColumns"] = "id" });

    private static JsonObject Rows(string connection, string sql) => Node("rows", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = sql });

    [Theory(DisplayName = "A run fails when the target table does not exist")]
    [InlineData("Upsert")]
    [InlineData("Append")]
    public async Task MissingTableFailsTheRun(string load)
    {
        var client = await factory.CreateAdminClientAsync();
        var connection = await ConnectAsync(client, "Sqlite", _database);

        var run = await RunAsync(client, await CreateChainAsync(client, Rows(connection, "SELECT 1 AS id UNION ALL SELECT 2"), Write(connection, "gone", load)));

        run["status"]!.GetValue<string>().Should().Be("Failed", run.ToJsonString());
        run["errorMessage"]!.GetValue<string>().Should().Contain("gone").And.Contain("not found");
    }

    [Fact(DisplayName = "A run fails when the database refuses the commit")]
    public async Task RefusedCommitFailsTheRun()
    {
        await ExecuteAsync("CREATE TABLE parents (id INTEGER PRIMARY KEY); CREATE TABLE lines (id INTEGER PRIMARY KEY, parent INTEGER REFERENCES parents(id) DEFERRABLE INITIALLY DEFERRED);");
        var client = await factory.CreateAdminClientAsync();
        var connection = await ConnectAsync(client, "Sqlite", $"{_database};Foreign Keys=True");

        var run = await RunAsync(client, await CreateChainAsync(client, Rows(connection, "SELECT 1 AS id, 9 AS parent"), Write(connection, "lines")));

        run["status"]!.GetValue<string>().Should().Be("Failed", run.ToJsonString());
        run["errorMessage"]!.GetValue<string>().Should().Contain("FOREIGN KEY");
    }

    [Fact(DisplayName = "A row that was not written passes Smart Sync again on the next run")]
    public async Task FailedRowComesBack()
    {
        await ExecuteAsync("CREATE TABLE source (id INTEGER, qty INTEGER); INSERT INTO source VALUES (1, 5), (2, 0); CREATE TABLE stock (id INTEGER PRIMARY KEY, qty INTEGER CHECK (qty > 0));");
        var client = await factory.CreateAdminClientAsync();
        var connection = await ConnectAsync(client, "Sqlite", _database);
        var id = await CreateChainAsync(client, Rows(connection, "SELECT id, qty FROM source"), Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "id" }), Write(connection, "stock"));

        var first = await RunAsync(client, id);
        await ExecuteAsync("ALTER TABLE stock RENAME TO old; CREATE TABLE stock (id INTEGER PRIMARY KEY, qty INTEGER);");
        var second = await RunAsync(client, id);
        var third = await RunAsync(client, id);

        NodeRun(first, "save")!["status"]!.GetValue<string>().Should().Be("Warning");
        NodeRun(second, "sync")!["rowCount"]!.GetValue<int>().Should().Be(1, second.ToJsonString());
        NodeRun(third, "sync")!["rowCount"]!.GetValue<int>().Should().Be(0);
    }

    [Theory(DisplayName = "Insert and append report rows that break a rule of the table")]
    [InlineData("Insert", 1)]
    [InlineData("Append", 2)]
    public async Task BrokenRulesAreReported(string load, int failed)
    {
        await ExecuteAsync("CREATE TABLE stock (id INTEGER PRIMARY KEY, qty INTEGER CHECK (qty > 0)); INSERT INTO stock VALUES (1, 1);");
        var client = await factory.CreateAdminClientAsync();
        var connection = await ConnectAsync(client, "Sqlite", _database);

        // Row 1 exists already, row 2 breaks the check
        var run = await RunAsync(client, await CreateChainAsync(client, Rows(connection, "SELECT 1 AS id, 5 AS qty UNION ALL SELECT 2, 0 UNION ALL SELECT 3, 5"), Write(connection, "stock", load)));

        NodeRun(run, "save")!["errorMessage"]!.GetValue<string>().Should().StartWith($"{failed} rows were not written");
    }

    [Theory(DisplayName = "Postgres keeps the good rows of a batch with a bad row")]
    [InlineData("Upsert", 1)]
    [InlineData("Insert", 1)]
    [InlineData("Append", 2)]
    public async Task PostgresKeepsGoodRows(string load, int failed)
    {
        Assert.SkipUnless(Postgres is { Length: > 0 }, "Set POSTGRES_TEST_CONNECTION to run this test");
        var table = $"stock_{Guid.NewGuid():N}";
        await using var db = new NpgsqlConnection(Postgres);
        await db.ExecuteAsync($"CREATE TABLE {table} (id bigint PRIMARY KEY, qty bigint CHECK (qty > 0)); INSERT INTO {table} VALUES (2, 1);");
        var client = await factory.CreateAdminClientAsync();
        var connection = await ConnectAsync(client, "PostgreSQL", Postgres!);

        var run = await RunAsync(client, await CreateChainAsync(client,
            Rows(connection, "SELECT i::bigint AS id, (CASE WHEN i = 3 THEN 0 ELSE 5 END)::bigint AS qty FROM generate_series(1, 5) i"), Write(connection, table, load)));

        var ids = (await db.QueryAsync<long>($"SELECT id FROM {table} ORDER BY id")).ToList();
        await db.ExecuteAsync($"DROP TABLE {table}");
        ids.Should().Equal(1, 2, 4, 5);
        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "save")!["errorMessage"]!.GetValue<string>().Should().StartWith($"{failed} rows were not written");
    }
}
