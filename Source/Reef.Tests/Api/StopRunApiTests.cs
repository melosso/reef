using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class StopRunApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "A stopped run starts no more steps and is not tried again")]
    public async Task StopRun()
    {
        var client = await factory.CreateAdminClientAsync();
        var workflow = await CreateHookAsync(client, new JsonObject { ["Authentication"] = "None" }, Wait(),
            Node("after", "set", new JsonObject { ["Fields"] = new JsonArray(new JsonObject { ["name"] = "x", ["value"] = "1" }) }));
        var store = factory.Services.GetRequiredService<TriggerDeliveryStore>();
        await using var db = new SqliteConnection(factory.Services.GetRequiredService<DatabaseConfig>().ConnectionString);
        var workflowId = await db.ExecuteScalarAsync<int>("SELECT Id FROM Workflows WHERE Ulid = @workflow", new { workflow });
        await store.AddAsync(new TriggerDelivery { WorkflowId = workflowId, NodeId = "hook", MaxAttempts = 3 }, new TriggerRequest("application/json", new(), new(), "{}"u8.ToArray()), _ct);
        var id = await RunningAsync(client, workflow);

        (await client.PostAsync($"/api/workflow-executions/{id}/stop", null, _ct)).EnsureSuccessStatusCode();

        string? status = null;
        for (var i = 0; i < 100 && status is null or "Pending" or "Running"; i++)
        {
            await Task.Delay(100, _ct);
            status = await db.ExecuteScalarAsync<string>("SELECT json_extract(TriggerJson, '$.status') FROM WorkflowExecutions WHERE WorkflowId = @workflowId ORDER BY Id LIMIT 1", new { workflowId });
        }
        status.Should().Be("Failed");
        var run = (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{id}", _ct))!;
        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("Stopped");
        NodeRun(run, "after").Should().BeNull();
        (await client.PostAsync($"/api/workflow-executions/{id}/stop", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM WorkflowExecutions WHERE WorkflowId = @workflowId", new { workflowId })).Should().Be(1);
    }

    private static JsonObject Wait() => Node("wait", "wait", new JsonObject { ["Amount"] = 30, ["Unit"] = "Seconds" });

    // Waits until the slow step has started
    private async Task<string> RunningAsync(HttpClient client, string workflow)
    {
        for (var i = 0; i < 100; i++)
        {
            await Task.Delay(100, _ct);
            var latest = (await client.GetFromJsonAsync<JsonArray>($"/api/workflows/{workflow}/executions", _ct))!.FirstOrDefault();
            if (latest?["status"]?.GetValue<string>() != "Running")
                continue;
            var id = latest["id"]!.GetValue<string>();
            if (NodeRun((await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{id}", _ct))!, "wait") is not null)
                return id;
        }
        throw new TimeoutException("The run did not start");
    }
}
