using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SmartSyncTransferApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _database = $"Data Source={Path.Combine(factory.DataFolder, $"move-{Guid.NewGuid():N}.db")};Pooling=False";

    [Theory(DisplayName = "An imported state skips unchanged rows")]
    [InlineData("Id", "replace")]
    [InlineData("Id, Line", "merge")]
    [InlineData("", "replace")]
    public async Task MovedState(string columns, string mode)
    {
        var client = await factory.CreateAdminClientAsync();
        var connection = await SourceAsync(client);
        var config = columns.Length == 0 ? new JsonObject { ["MatchMode"] = "EntireRow" } : new JsonObject { ["IdColumn"] = columns };
        var old = await CreateAsync(client, connection, config);
        await RunAsync(client, old);
        var moved = await CreateAsync(client, connection, config);

        var imported = await ImportAsync(client, moved, await ExportAsync(client, old), mode);
        var quiet = await RunAsync(client, moved);
        await ExecuteAsync("UPDATE source SET Name = 'changed' WHERE Id = 2; INSERT INTO source VALUES (4, 1, 'd')");
        var changed = await RunAsync(client, moved);

        (await imported.Content.ReadFromJsonAsync<JsonObject>(_ct))!["rows"]!.GetValue<int>().Should().Be(3);
        Count(quiet).Should().Be(0);
        Count(changed).Should().Be(2);
        (await client.GetStringAsync("/api/admin/audit-logs?sort=time&descending=true", _ct)).Should().Contain("SmartSyncImported");
    }

    [Fact(DisplayName = "Merge keeps the most recent rows")]
    public async Task MergeAndReplace()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, await SourceAsync(client), new JsonObject { ["IdColumn"] = "Id" });
        await RunAsync(client, id);
        var file = await ExportAsync(client, id);
        var saved = Rows(file);
        file["rows"] = new JsonArray(
            Row("1", "aa", "2020-01-01 00:00:00", "2020-01-02 00:00:00"),
            Row("2", "bb", "2020-01-01 00:00:00", "2099-01-02 00:00:00"),
            Row("9", "cc", "2020-01-01 00:00:00", "2020-01-02 00:00:00", "2020-01-03 00:00:00"));

        (await ImportAsync(client, id, file, "merge")).StatusCode.Should().Be(HttpStatusCode.OK);
        var merged = Rows(await ExportAsync(client, id));
        (await ImportAsync(client, id, file, "replace")).StatusCode.Should().Be(HttpStatusCode.OK);
        var replaced = await ExportAsync(client, id);

        merged.Keys.Should().BeEquivalentTo("1", "2", "3", "9");
        merged["1"]["hash"]!.ToString().Should().Be(saved["1"]["hash"]!.ToString());
        merged["1"]["firstSeenAt"]!.ToString().Should().Be("2020-01-01 00:00:00");
        merged["1"]["lastSeenAt"]!.ToString().Should().Be(saved["1"]["lastSeenAt"]!.ToString());
        merged["2"]["hash"]!.ToString().Should().Be("bb");
        merged["9"]["deletedAt"]!.ToString().Should().Be("2020-01-03 00:00:00");
        replaced["rows"]!.ToJsonString().Should().Be(file["rows"]!.ToJsonString());
    }

    [Fact(DisplayName = "Reef imports 100,000 rows within a minute")]
    public async Task LargeFile()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, await SourceAsync(client), new JsonObject { ["IdColumn"] = "Id" });
        var file = await ExportAsync(client, id);
        file["rows"] = new JsonArray([.. Enumerable.Range(1, 100_000).Select(i => Row($"{i}", new string('a', 64), "2020-01-01 00:00:00", "2020-01-02 00:00:00"))]);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        (await ImportAsync(client, id, file, "replace")).StatusCode.Should().Be(HttpStatusCode.OK);
        var replaced = watch.Elapsed;
        (await ImportAsync(client, id, file, "merge")).StatusCode.Should().Be(HttpStatusCode.OK);

        TestContext.Current.TestOutputHelper?.WriteLine($"replace {replaced.TotalSeconds:F1} s, merge {(watch.Elapsed - replaced).TotalSeconds:F1} s");
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromMinutes(1));
        Rows(await ExportAsync(client, id)).Should().HaveCount(100_000);
    }

    [Theory(DisplayName = "Reef refuses an invalid Smart Sync file")]
    [InlineData("""{"settings":{"columns":"Name"}}""", "key columns")]
    [InlineData("""{"settings":{"hashAlgorithm":"MD5"}}""", "hash")]
    [InlineData("""{"settings":{"decimalPlaces":2}}""", "decimal")]
    [InlineData("""{"version":2}""", "version")]
    [InlineData("""{"format":"other"}""", "Smart Sync")]
    [InlineData("""{"settings":null}""", "Smart Sync")]
    [InlineData("""{"rows":null}""", "Smart Sync")]
    [InlineData("""{"rows":[null]}""", "Row 1")]
    [InlineData("""{"rows":[{"key":"1","hash":"a","firstSeenAt":"yesterday","lastSeenAt":"2020-01-01 00:00:00"}]}""", "Row 1")]
    [InlineData("""{"rows":[{"key":"1","hash":"","firstSeenAt":"2020-01-01 00:00:00","lastSeenAt":"2020-01-01 00:00:00"}]}""", "Row 1")]
    [InlineData("""{"rows":[{"key":"1","hash":"a","firstSeenAt":"2020-01-01 00:00:00","lastSeenAt":"2020-01-01 00:00:00"},{"key":"1","hash":"b","firstSeenAt":"2020-01-01 00:00:00","lastSeenAt":"2020-01-01 00:00:00"}]}""", "Row 2")]
    public async Task RefusedFile(string change, string message)
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, await SourceAsync(client), new JsonObject { ["IdColumn"] = "Id" });
        await RunAsync(client, id);
        var before = (await ExportAsync(client, id)).ToJsonString();
        var file = JsonNode.Parse(before)!.AsObject();
        foreach (var (name, value) in JsonNode.Parse(change)!.AsObject().ToList())
            if (value is JsonObject part && file[name] is JsonObject target)
                foreach (var (key, inner) in part.ToList())
                    target[key] = inner?.DeepClone();
            else
                file[name] = value?.DeepClone();

        var response = await ImportAsync(client, id, file, "replace");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain(message);
        (await ExportAsync(client, id)).ToJsonString().Should().Be(before);
    }

    [Fact(DisplayName = "Reef refuses an unknown import mode")]
    public async Task UnknownMode()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, await SourceAsync(client), new JsonObject { ["IdColumn"] = "Id" });

        var response = await ImportAsync(client, id, await ExportAsync(client, id), "other");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "Reef refuses an incomplete combined ID")]
    public async Task IncompleteCombinedId()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, await SourceAsync(client), new JsonObject { ["IdColumn"] = "Id, Line" });
        await RunAsync(client, id);
        var file = await ExportAsync(client, id);
        file["rows"]![0]!["key"] = "1";

        (await ImportAsync(client, id, file, "merge")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "Reef refuses an import during a run")]
    public async Task ImportDuringRun()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, await SourceAsync(client), new JsonObject { ["IdColumn"] = "Id, Line" });
        await RunAsync(client, id);
        var file = await ExportAsync(client, id);
        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");
        var run = await db.ExecuteScalarAsync<int>("INSERT INTO WorkflowExecutions (WorkflowId, WorkflowVersion, TriggerNodeId, Status, StartedAt) SELECT Id, 1, 'start', 'Running', datetime('now') FROM Workflows WHERE Ulid = @id RETURNING Id", new { id });
        var during = await ImportAsync(client, id, file, "replace");
        await db.ExecuteAsync("DELETE FROM WorkflowExecutions WHERE Id = @run", new { run });

        during.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    private static JsonObject Row(string key, string hash, string first, string last, string? deleted = null) =>
        new() { ["key"] = key, ["hash"] = hash, ["firstSeenAt"] = first, ["lastSeenAt"] = last, ["deletedAt"] = deleted };

    private static Dictionary<string, JsonNode> Rows(JsonObject file) => file["rows"]!.AsArray().ToDictionary(r => r!["key"]!.ToString(), r => r!);

    private static int Count(JsonObject run) => NodeRun(run, "sync")!["rowCount"]!.GetValue<int>();

    private Task<HttpResponseMessage> ImportAsync(HttpClient client, string id, JsonObject file, string mode) =>
        client.PostAsJsonAsync($"/api/workflows/{id}/nodes/sync/sync-state/import?mode={mode}", file, _ct);

    private async Task<JsonObject> ExportAsync(HttpClient client, string id)
    {
        var response = await client.GetAsync($"/api/workflows/{id}/nodes/sync/sync-state/export", _ct);
        var body = await response.Content.ReadAsStringAsync(_ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        response.Content.Headers.ContentDisposition!.FileName.Should().EndWith(".json");
        return JsonNode.Parse(body)!.AsObject();
    }

    private static Task<string> CreateAsync(HttpClient client, string connection, JsonObject config) => CreateChainAsync(client,
        Node("rows", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT * FROM source" }), Node("sync", "deltasync", (JsonObject)config.DeepClone()));

    private async Task<string> SourceAsync(HttpClient client)
    {
        await ExecuteAsync("CREATE TABLE source (Id INTEGER, Line INTEGER, Name TEXT); INSERT INTO source VALUES (1, 1, 'a'), (2, 1, 'b'), (3, 1, 'c')");
        return await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Move {Guid.NewGuid():N}", type = "Sqlite", connectionString = _database, isActive = true, hash = "" }, _ct));
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var db = new SqliteConnection(_database);
        await db.ExecuteAsync(sql);
    }
}
