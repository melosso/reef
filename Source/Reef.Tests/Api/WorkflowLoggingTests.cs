using System.Text.Json.Nodes;
using FluentAssertions;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowLoggingTests(ReefApiFactory factory)
{
    [Fact(DisplayName = "A failed query produces one correlated error without logging SQL")]
    public async Task FailedQueryHasOneError()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = await factory.CreateAdminClientAsync();
        var connection = await client.PostAsJsonAsync("/api/connections", new
        {
            name = $"Logging {Guid.NewGuid():N}", type = "Sqlite", connectionString = "Data Source=:memory:", isActive = true, hash = ""
        }, ct);
        connection.EnsureSuccessStatusCode();
        var connectionId = (await connection.Content.ReadFromJsonAsync<JsonObject>(ct))!["id"]!.GetValue<string>();
        var id = await TestWorkflows.CreateChainAsync(client, TestWorkflows.Node("lookup", "query", new JsonObject
        {
            ["ConnectionId"] = connectionId, ["Query"] = "SELECT * FROM private_query_marker",
            ["RetryOnFail"] = true, ["MaxTries"] = 2, ["RetryWaitMs"] = 0
        }));
        var run = await TestWorkflows.RunAsync(client, id);
        var execution = run["id"]!.GetValue<string>();
        var logs = await client.GetFromJsonAsync<JsonObject>($"/api/admin/logs?execution={execution}&workflow={id}", ct);
        var entries = logs!["data"]!.AsArray();
        entries.Select(e => e!["eventName"]?.ToString()).Should().Contain(["Workflow.Started", "Workflow.Completed"]);
        var retry = entries.Where(e => e!["eventName"]?.ToString() == "Node.Retry").Should().ContainSingle().Which!;
        retry["level"]!.ToString().Should().Be("Warning");
        retry["details"]!.ToString().Should().Contain("Attempt = 1");
        var error = entries.Where(e => e!["level"]!.ToString() == "Error").Should().ContainSingle().Which!;
        error["nodeId"]!.ToString().Should().Be("lookup");
        error["executionId"]!.ToString().Should().Be(execution);
        error["details"]!.ToString().Should().Contain("TraceId = ").And.Contain("DurationMs = ");
        logs.ToJsonString().Should().NotContain("private_query_marker");
    }
}
