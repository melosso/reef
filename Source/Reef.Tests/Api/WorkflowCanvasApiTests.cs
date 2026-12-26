using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowCanvasApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task StepThatIsOffPassesItsRowsThrough()
    {
        var shopDb = Path.Combine(factory.DataFolder, $"off-{Guid.NewGuid():N}.db");
        await using (var db = new SqliteConnection($"Data Source={shopDb}"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE Orders (OrderId INTEGER); INSERT INTO Orders VALUES (1), (2), (3); CREATE TABLE RunLog (Entry TEXT);";
            await cmd.ExecuteNonQueryAsync(_ct);
        }
        var client = await factory.CreateAdminClientAsync();
        var connection = await client.PostAsJsonAsync("/api/connections", new { name = $"Off {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={shopDb}", isActive = true, hash = "" }, _ct);
        var connectionId = (await connection.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
        var off = Node("off", "mapping");
        off["disabled"] = true;

        var id = await CreateChainAsync(client,
            Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders" }),
            off,
            Node("log", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO RunLog VALUES ('{rowcount}')" }));
        var run = await RunAsync(client, id);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "off")!["status"]!.GetValue<string>().Should().Be("Skipped");
        await using var check = new SqliteConnection($"Data Source={shopDb}");
        await check.OpenAsync(_ct);
        await using var log = check.CreateCommand();
        log.CommandText = "SELECT Entry FROM RunLog";
        (await log.ExecuteScalarAsync(_ct)).Should().Be("3");
    }

    [Fact]
    public async Task NotesAreSavedWithTheWorkflow()
    {
        var client = await factory.CreateAdminClientAsync();
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Notes {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(Node("start", "manual")),
            ["edges"] = new JsonArray(),
            ["notes"] = new JsonArray(new JsonObject { ["id"] = "note1", ["x"] = 10, ["y"] = 20, ["width"] = 300, ["height"] = 120, ["text"] = "Runs every night" })
        }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();

        var note = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!["notes"]![0]!;
        note["text"]!.GetValue<string>().Should().Be("Runs every night");
        note["width"]!.GetValue<double>().Should().Be(300);
    }

    [Theory(DisplayName = "A note cannot share its id with a step or another note"), InlineData("start"), InlineData("note")]
    public async Task NoteIdsAreUnique(string id)
    {
        var client = await factory.CreateAdminClientAsync();
        var response = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Notes {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(Node("start", "manual")),
            ["edges"] = new JsonArray(),
            ["notes"] = new JsonArray(new JsonObject { ["id"] = "note" }, new JsonObject { ["id"] = id })
        }, _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain($"Note id '{id}' must be unique");
    }
}
