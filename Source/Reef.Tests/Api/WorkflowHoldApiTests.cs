using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Xunit;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowHoldApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("approve", "approved")]
    [InlineData("reject", "rejected")]
    public async Task ApprovalPausesTheRunUntilSomeoneDecides(string decision, string branch)
    {
        var shopDb = Path.Combine(factory.DataFolder, $"hold-{Guid.NewGuid():N}.db");
        await using (var db = new SqliteConnection($"Data Source={shopDb}"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE Orders (OrderId INTEGER, Customer TEXT); INSERT INTO Orders VALUES (1, 'Alpha'), (2, 'Beta'); CREATE TABLE RunLog (Entry TEXT);";
            await cmd.ExecuteNonQueryAsync(_ct);
        }
        var client = await factory.CreateAdminClientAsync();
        var connection = await client.PostAsJsonAsync("/api/connections", new { name = $"Hold {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={shopDb}", isActive = true, hash = "" }, _ct);
        var connectionId = (await connection.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
        JsonObject Log(string entry) => new() { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = $"INSERT INTO RunLog VALUES ('{entry} {{rowcount}}')" };

        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Hold {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Customer FROM Orders" }),
                Node("gate", "approval"), Node("yes", "command", Log("approved")), Node("no", "command", Log("rejected"))),
            ["edges"] = new JsonArray(Edge("start", "orders"), Edge("orders", "gate"), Edge("gate", "yes", "approved"), Edge("gate", "no", "rejected"))
        }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        var paused = await RunAsync(client, (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>());

        paused["status"]!.GetValue<string>().Should().Be("Waiting", paused.ToJsonString());
        NodeRun(paused, "gate")!["status"]!.GetValue<string>().Should().Be("Waiting");
        NodeRun(paused, "yes").Should().BeNull();
        var hold = (await client.GetFromJsonAsync<JsonArray>("/api/workflow-holds?status=Pending", _ct))!
            .Single(h => h!["workflowExecutionId"]!.GetValue<string>() == paused["id"]!.GetValue<string>())!;
        hold["rowCount"]!.GetValue<int>().Should().Be(2);
        hold.AsObject().ContainsKey("payload").Should().BeFalse();
        var guid = hold["guid"]!.GetValue<string>();
        var preview = await client.GetFromJsonAsync<JsonObject>($"/api/workflow-holds/{guid}", _ct);
        preview!["sample"]!["items"]!.AsArray().Select(i => i!["Customer"]!.GetValue<string>()).Should().BeEquivalentTo("Alpha", "Beta");

        var decided = await client.PostAsync($"/api/workflow-holds/{guid}/{decision}", null, _ct);
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync(_ct));
        var run = await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{paused["id"]}", _ct);
        run!["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "gate")!["status"]!.GetValue<string>().Should().Be("Success");
        (await client.PostAsync($"/api/workflow-holds/{guid}/{decision}", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        await using var check = new SqliteConnection($"Data Source={shopDb}");
        await check.OpenAsync(_ct);
        await using var log = check.CreateCommand();
        log.CommandText = "SELECT group_concat(Entry) FROM RunLog";
        (await log.ExecuteScalarAsync(_ct)).Should().Be($"{branch} 2");
    }
}
