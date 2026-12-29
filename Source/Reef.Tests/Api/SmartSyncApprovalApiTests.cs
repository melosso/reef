using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Models;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SmartSyncApprovalApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _database = $"Data Source={Path.Combine(factory.DataFolder, $"reserve-{Guid.NewGuid():N}.db")};Pooling=False";

    [Fact(DisplayName = "A row that fails after an approval is sent again")]
    public async Task FailedRow()
    {
        var (client, id) = await CreateAsync("ErrorOutput");
        await ExecuteAsync("UPDATE source SET state = 'broken' WHERE id = 2");

        Sent(await ApproveAsync(client, await RunAsync(client, id))).Should().Equal(1, 2, 3);
        await ExecuteAsync("UPDATE source SET state = '1'");
        Sent(await ApproveAsync(client, await RunAsync(client, id))).Should().Equal(2);
        Sent(await RunAsync(client, id)).Should().BeEmpty();
    }

    [Fact(DisplayName = "A run that fails after an approval sends every row again")]
    public async Task FailedRun()
    {
        var (client, id) = await CreateAsync("Fail");
        await ExecuteAsync("UPDATE source SET state = 'broken' WHERE id = 2");

        (await ApproveAsync(client, await RunAsync(client, id)))["status"]!.GetValue<string>().Should().Be("Failed");
        Sent(await RunAsync(client, id)).Should().Equal(1, 2, 3);
    }

    [Fact(DisplayName = "A changed or deleted row that fails after an approval comes back the same way")]
    public async Task ChangedAndDeleted()
    {
        var (client, id) = await CreateAsync("Fail");
        (await ApproveAsync(client, await RunAsync(client, id)))["status"]!.GetValue<string>().Should().Be("Success");
        await ExecuteAsync("UPDATE source SET name = 'changed', state = 'broken' WHERE id = 1; DELETE FROM source WHERE id = 3");

        var failed = await RunAsync(client, id);
        (await ApproveAsync(client, failed))["status"]!.GetValue<string>().Should().Be("Failed");
        var again = await RunAsync(client, id);

        (Total(failed, "changed"), Total(failed, "deleted")).Should().Be((1, 1));
        (Total(again, "changed"), Total(again, "deleted"), Total(again, "new")).Should().Be((1, 1, 0));
    }

    [Fact(DisplayName = "Rows that wait for approval are not sent twice")]
    public async Task WaitingRows()
    {
        var (client, id) = await CreateAsync("Fail");

        var first = await RunAsync(client, id);
        var second = await RunAsync(client, id);

        first["status"]!.GetValue<string>().Should().Be("Waiting");
        Sent(second).Should().BeEmpty();
    }

    [Fact(DisplayName = "Rejected rows are not sent again")]
    public async Task RejectedRows()
    {
        var (client, id) = await CreateAsync("Fail");

        await DecideAsync(client, await RunAsync(client, id), "reject");

        Sent(await RunAsync(client, id)).Should().BeEmpty();
    }

    [Fact(DisplayName = "A restart after an approval sends the rows again")]
    public async Task Restart()
    {
        var (client, id) = await CreateAsync("Fail");
        var paused = await RunAsync(client, id);
        var guid = (await HoldAsync(client, paused))["guid"]!.GetValue<string>();
        (await factory.Services.GetRequiredService<WorkflowHoldStore>().DecideAsync(guid, WorkflowHoldStatus.Approved, "admin")).Should().BeTrue();

        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<WorkflowEngine>().ReleaseInterruptedAsync();

        Sent(await RunAsync(client, id)).Should().Equal(1, 2, 3);
    }

    // Rows go through Smart Sync, an approval and a step that reads the state of each row
    private async Task<(HttpClient, string)> CreateAsync(string onError)
    {
        await ExecuteAsync("CREATE TABLE source (id INTEGER, name TEXT, state TEXT); INSERT INTO source VALUES (1, 'a', '1'), (2, 'b', '1'), (3, 'c', '1')");
        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Reserve {Guid.NewGuid():N}", type = "Sqlite", connectionString = _database, isActive = true, hash = "" }, _ct));
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Reserve {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(Node("start", "manual"),
                Node("rows", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT id, name FROM source ORDER BY id" }),
                Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "id", ["TrackDeletes"] = true }),
                Node("gate", "approval"),
                Node("send", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT json(state) AS sent FROM source WHERE id = {{ json.id }}", ["RunPerRow"] = true, ["OnError"] = onError })),
            ["edges"] = new JsonArray(Edge("start", "rows"), Edge("rows", "sync"), Edge("sync", "gate"), Edge("gate", "send", "approved"))
        }, _ct);
        return (client, await EmailProfiles.IdOfAsync(created));
    }

    private async Task<JsonObject> ApproveAsync(HttpClient client, JsonObject paused) => await DecideAsync(client, paused, "approve");

    private async Task<JsonObject> DecideAsync(HttpClient client, JsonObject paused, string decision)
    {
        var decided = await client.PostAsync($"/api/workflow-holds/{(await HoldAsync(client, paused))["guid"]}/{decision}", null, _ct);
        decided.EnsureSuccessStatusCode();
        return (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{paused["id"]}", _ct))!;
    }

    private async Task<JsonObject> HoldAsync(HttpClient client, JsonObject paused) =>
        (await client.GetFromJsonAsync<JsonArray>("/api/workflow-holds", _ct))!.Single(h => h!["workflowExecutionId"]!.GetValue<string>() == paused["id"]!.GetValue<string>())!.AsObject();

    private static JsonNode Output(JsonObject run) => JsonNode.Parse(NodeRun(run, "sync")!["outputSampleJson"]!.GetValue<string>())!["main"]!;

    private static int[] Sent(JsonObject run) => [.. Output(run)["items"]!.AsArray().Select(i => int.Parse(i!["id"]!.ToString()))];

    private static int Total(JsonObject run, string group) => Output(run)["groups"]?[group]?["total"]?.GetValue<int>() ?? 0;

    private async Task ExecuteAsync(string sql)
    {
        await using var db = new SqliteConnection(_database);
        await db.ExecuteAsync(sql);
    }
}
