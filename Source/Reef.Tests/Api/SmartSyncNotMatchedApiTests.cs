using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SmartSyncNotMatchedApiTests(ReefApiFactory factory)
{
    private const string NotMatched = "not matched";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _database = $"Data Source={Path.Combine(factory.DataFolder, $"match-{Guid.NewGuid():N}.db")};Pooling=False";

    [Theory(DisplayName = "An empty source deletes nothing")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptySource(bool passDeleted)
    {
        var (client, id) = await SyncedAsync(passDeleted);

        await ExecuteAsync("CREATE TABLE kept AS SELECT * FROM source; DELETE FROM source");
        var empty = await RunAsync(client, id);
        await ExecuteAsync("INSERT INTO source SELECT * FROM kept");
        var back = await RunAsync(client, id);

        Total(empty, NotMatched).Should().Be(3);
        Rows(empty).Should().Be(0);
        NodeRun(empty, "copy")!["status"]!.GetValue<string>().Should().Be("Skipped");
        Rows(back).Should().Be(0);
        Total(back, "unchanged").Should().Be(3);
    }

    [Fact(DisplayName = "Changed IDs leave the old rows not matched")]
    public async Task ChangedIds()
    {
        var (client, id) = await SyncedAsync(false);

        await ExecuteAsync("UPDATE source SET id = id + 100");
        var run = await RunAsync(client, id);

        (Total(run, "new"), Total(run, NotMatched)).Should().Be((3, 3));
        Rows(run).Should().Be(3);
    }

    [Fact(DisplayName = "Smart Sync passes deleted rows when the option is on")]
    public async Task PassDeletedRows()
    {
        var (client, id) = await SyncedAsync(true);

        await ExecuteAsync("DELETE FROM source WHERE id = 2");
        var run = await RunAsync(client, id);
        await ExecuteAsync("INSERT INTO source VALUES (2, 'b')");
        var back = await RunAsync(client, id);

        (Total(run, "deleted"), Total(run, NotMatched), Rows(run)).Should().Be((1, 0, 1));
        Total(back, "new").Should().Be(1);
    }

    [Fact(DisplayName = "Unreadable IDs delete nothing")]
    public async Task EmptyIds()
    {
        var (client, id) = await SyncedAsync(true);

        await ExecuteAsync("UPDATE source SET id = NULL");
        var run = await RunAsync(client, id);

        (Total(run, "skipped"), Total(run, NotMatched), Rows(run)).Should().Be((3, 3, 0));
    }

    [Fact(DisplayName = "Smart Sync forgets old rows after the chosen days")]
    public async Task Retention()
    {
        var (client, id) = await SyncedAsync(false, 7);
        await ExecuteAsync("DELETE FROM source WHERE id > 1");
        await using (var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False"))
            await db.ExecuteAsync("UPDATE DeltaSyncState SET LastSeenAt = datetime('now', '-8 days') WHERE ReefId IN ('1', '2') AND Scope = 'workflow:' || (SELECT Id FROM Workflows WHERE Ulid = @id) || ':sync'", new { id });

        await RunAsync(client, id);
        var state = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}/nodes/sync/sync-state/export", _ct))!;

        state["rows"]!.AsArray().Select(r => r!["key"]!.ToString()).Should().Equal("1", "3");
    }

    [Fact(DisplayName = "Check rows counts rows that are not matched")]
    public async Task Preview()
    {
        var (client, id) = await SyncedAsync(false);
        await ExecuteAsync("DELETE FROM source");

        var response = await client.PostAsync($"/api/workflows/{id}/nodes/sync/sync-state/preview", null, _ct);

        (await response.Content.ReadAsStringAsync(_ct)).Should().Be("""{"new":0,"changed":0,"unchanged":0,"notMatched":3,"deleted":0}""");
    }

    private static int Rows(JsonObject run) => NodeRun(run, "sync")!["rowCount"]!.GetValue<int>();

    private static int Total(JsonObject run, string group) =>
        JsonNode.Parse(NodeRun(run, "sync")!["outputSampleJson"]?.GetValue<string>() ?? "{}")!["main"]?["groups"]?[group]?["total"]?.GetValue<int>() ?? 0;

    private async Task<(HttpClient Client, string Id)> SyncedAsync(bool passDeleted, int? retention = null)
    {
        await ExecuteAsync("CREATE TABLE source (id INTEGER, name TEXT); INSERT INTO source VALUES (1, 'a'), (2, 'b'), (3, 'c')");
        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Match {Guid.NewGuid():N}", type = "Sqlite", connectionString = _database, isActive = true, hash = "" }, _ct));
        var id = await CreateChainAsync(client,
            Node("rows", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT * FROM source" }),
            Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "id", ["TrackDeletes"] = passDeleted, ["RetentionDays"] = retention, ["EmptyIds"] = "Skip" }),
            Node("copy", "set", new JsonObject { ["Fields"] = new JsonArray(new JsonObject { ["name"] = "seen", ["value"] = "yes" }), ["KeepOtherColumns"] = true }));
        Rows(await RunAsync(client, id)).Should().Be(3);
        return (client, id);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var db = new SqliteConnection(_database);
        await db.ExecuteAsync(sql);
    }
}
