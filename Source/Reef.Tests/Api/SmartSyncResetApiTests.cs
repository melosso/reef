using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SmartSyncResetApiTests(ReefApiFactory factory)
{
    private const string Rows = "SELECT 1 AS Id, 'a' AS Name UNION ALL SELECT 2, 'b' UNION ALL SELECT 3, 'c'";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "Reset by ID passes only those rows again and leaves other steps alone")]
    public async Task ResetByIdPassesOnlyThoseRows()
    {
        var (client, id) = await SyncedAsync();
        var filter = new { scope = "ids", ids = new[] { " 2 ", "3", "99" } };

        (await RowsAsync(client, id, "match", filter)).Should().Be(2);
        (await RowsAsync(client, id, "reset", filter)).Should().Be(2);

        var state = await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}/nodes/first/sync-state", _ct);
        state!["rows"]!.GetValue<int>().Should().Be(1);
        var run = await TestWorkflows.RunAsync(client, id);
        RowCount(run, "first").Should().Be(2);
        RowCount(run, "second").Should().Be(0);
        var audit = await client.GetStringAsync("/api/admin/audit-logs?sort=time&descending=true", _ct);
        audit.Should().Contain("SmartSyncReset");
    }

    [Fact(DisplayName = "Synced rows are listed in pages and can be searched")]
    public async Task ListsRows()
    {
        var (client, id) = await SyncedAsync();
        var rows = $"/api/workflows/{id}/nodes/first/sync-state/rows";

        var second = (await client.GetFromJsonAsync<JsonObject>($"{rows}?page=2&pageSize=2", _ct))!;
        var found = (await client.GetFromJsonAsync<JsonObject>($"{rows}?search=2", _ct))!;
        var literal = (await client.GetFromJsonAsync<JsonObject>($"{rows}?search=%25", _ct))!;

        second["totalCount"]!.GetValue<int>().Should().Be(3);
        second["data"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()).Should().Equal("3");
        found["data"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()).Should().Equal("2");
        literal["totalCount"]!.GetValue<int>().Should().Be(0);
        (await client.GetAsync($"/api/workflows/{id}/nodes/query/sync-state/rows", _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ResetByDateUsesTheFirstSync()
    {
        var (client, id) = await SyncedAsync();
        await using (var db = Database())
            await db.ExecuteAsync("UPDATE DeltaSyncState SET FirstSeenAt = '2026-01-10 12:00:00' WHERE ReefId = '1' AND Scope = @scope", new { scope = await ScopeAsync(id) });

        (await RowsAsync(client, id, "match", new { scope = "dates", from = "2026-02-01T00:00:00Z" })).Should().Be(2);
        (await RowsAsync(client, id, "match", new { scope = "dates", from = "2026-01-10T14:00:00+02:00", to = "2026-01-10T12:00:00Z" })).Should().Be(1);
        (await RowsAsync(client, id, "reset", new { scope = "dates", to = "2026-02-01T00:00:00Z" })).Should().Be(1);

        RowCount(await TestWorkflows.RunAsync(client, id), "first").Should().Be(1);
    }

    [Fact]
    public async Task ResetAllPassesEveryRowAgain()
    {
        var (client, id) = await SyncedAsync();

        (await RowsAsync(client, id, "reset", new { scope = "all" })).Should().Be(3);

        RowCount(await TestWorkflows.RunAsync(client, id), "first").Should().Be(3);
    }

    [Fact]
    public async Task ResetIsRefusedWhileTheWorkflowRuns()
    {
        var (client, id) = await SyncedAsync();
        await using var db = Database();
        var run = await db.ExecuteScalarAsync<int>("INSERT INTO WorkflowExecutions (WorkflowId, WorkflowVersion, TriggerNodeId, Status, StartedAt) SELECT Id, 1, 'start', 'Running', datetime('now') FROM Workflows WHERE Ulid = @id RETURNING Id", new { id });

        var response = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/first/sync-state/reset", new { scope = "all" }, _ct);

        await db.ExecuteAsync("DELETE FROM WorkflowExecutions WHERE Id = @run", new { run });
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await RowsAsync(client, id, "match", new { scope = "all" })).Should().Be(3);
    }

    [Theory]
    [InlineData("""{"scope":"ids","ids":[" "]}""")]
    [InlineData("""{"scope":"dates"}""")]
    [InlineData("""{"scope":"dates","from":"2026-02-01T00:00:00Z","to":"2026-01-01T00:00:00Z"}""")]
    [InlineData("{}")]
    public async Task IncompleteFilterResetsNothing(string filter)
    {
        var (client, id) = await SyncedAsync();

        var response = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/first/sync-state/reset", JsonNode.Parse(filter), _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await RowsAsync(client, id, "match", new { scope = "all" })).Should().Be(3);
    }

    [Fact(DisplayName = "Preview counts new, changed and unchanged rows without saving them")]
    public async Task PreviewSavesNothing()
    {
        var (client, id) = await SyncedAsync();
        await RowsAsync(client, id, "reset", new { scope = "ids", ids = new[] { "2" } });

        for (var i = 0; i < 2; i++)
        {
            var response = await client.PostAsync($"/api/workflows/{id}/nodes/first/sync-state/preview", null, _ct);
            var preview = (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
            preview.ToJsonString().Should().Be("""{"new":1,"changed":0,"unchanged":2,"notMatched":0,"deleted":0}""");
        }
    }

    [Theory(DisplayName = "Check rows works with rows from an API")]
    [InlineData("""[{"Id":1},{"Id":2}]""", false)]
    [InlineData("Id\n1\n2\n", true)]
    public async Task PreviewReadsApi(string response, bool file)
    {
        using var api = new Templates.MockHttpServer { Handle = (_, _) => response };
        var client = await factory.CreateAdminClientAsync();
        List<JsonObject> steps = [TestWorkflows.Node("api", "fetch", new JsonObject { ["From"] = "Http", ["Response"] = file ? "File" : "", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl } })];
        if (file)
            steps.Add(TestWorkflows.Node("parse", "parse", new JsonObject { ["Format"] = "CSV" }));
        steps.Add(TestWorkflows.Node("first", "deltasync", new JsonObject { ["IdColumn"] = "Id" }));
        var id = await TestWorkflows.CreateChainAsync(client, [.. steps]);

        var preview = await client.PostAsync($"/api/workflows/{id}/nodes/first/sync-state/preview", null, _ct);

        (await preview.Content.ReadAsStringAsync(_ct)).Should().Be("""{"new":2,"changed":0,"unchanged":0,"notMatched":0,"deleted":0}""");
    }

    [Fact]
    public async Task OnlySmartSyncStepsHaveState()
    {
        var (client, id) = await SyncedAsync();

        (await client.GetAsync($"/api/workflows/{id}/nodes/query/sync-state", _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<(HttpClient Client, string Id)> SyncedAsync()
    {
        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Sync {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={Path.Combine(factory.DataFolder, $"sync-{Guid.NewGuid():N}.db")}", isActive = true, hash = "" }, _ct));
        var id = await TestWorkflows.CreateChainAsync(client,
            TestWorkflows.Node("query", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = Rows }),
            TestWorkflows.Node("first", "deltasync", new JsonObject { ["IdColumn"] = "Id" }),
            TestWorkflows.Node("second", "deltasync", new JsonObject { ["IdColumn"] = "Id" }));
        RowCount(await TestWorkflows.RunAsync(client, id), "first").Should().Be(3);
        return (client, id);
    }

    private async Task<int> RowsAsync(HttpClient client, string id, string action, object filter)
    {
        var response = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/first/sync-state/{action}", filter, _ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
        return (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["rows"]!.GetValue<int>();
    }

    private async Task<string> ScopeAsync(string id)
    {
        await using var db = Database();
        return $"workflow:{await db.ExecuteScalarAsync<int>("SELECT Id FROM Workflows WHERE Ulid = @id", new { id })}:first";
    }

    private SqliteConnection Database() => new($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");

    private static int RowCount(JsonObject run, string node) => TestWorkflows.NodeRun(run, node)!["rowCount"]!.GetValue<int>();
}
