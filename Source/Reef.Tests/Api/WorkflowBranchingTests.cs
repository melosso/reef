using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowBranchingTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<(HttpClient Client, string ConnectionId)> SetupAsync()
    {
        var client = await factory.CreateAdminClientAsync();
        var db = Path.Combine(factory.DataFolder, $"branching-{Guid.NewGuid():N}.db");
        var connectionId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"Branching {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={db}", isActive = true, hash = "" }, _ct));
        return (client, connectionId);
    }

    private static JsonObject Seed(string connectionId, string sql) => Node("seed", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = sql });

    private static JsonObject Rename(string id, string from, string to) =>
        Node(id, "mapping", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["sourceColumn"] = from, ["targetColumn"] = to }) });

    private async Task<JsonObject> RunAsync(HttpClient client, JsonArray nodes, JsonArray edges)
    {
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/workflows", new JsonObject { ["name"] = $"Branching {Guid.NewGuid():N}", ["nodes"] = nodes, ["edges"] = edges }, _ct));
        return await TestWorkflows.RunAsync(client, id);
    }

    private static List<JsonObject> Runs(JsonObject run, string nodeId) =>
        [.. run["nodes"]!.AsArray().Select(n => n!.AsObject()).Where(n => n["nodeId"]!.GetValue<string>() == nodeId)];

    private static JsonArray Items(JsonObject nodeRun) =>
        JsonNode.Parse(nodeRun["outputSampleJson"]!.GetValue<string>())!["main"]!["items"]!.AsArray();

    // Both if branches feed one input, every row reaches the end once
    [Theory(DisplayName = "Branches that converge on one input deliver every row once")]
    [InlineData("SELECT 1 AS n UNION ALL SELECT 2", 1, 1)]
    [InlineData("SELECT 2 AS n", 1, 0)]
    public async Task ConvergingBranchesDeliverOnce(string seed, int big, int small)
    {
        var (client, connectionId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"), Seed(connectionId, seed),
                Node("if", "if", new JsonObject { ["Column"] = "n", ["Operator"] = "greaterThan", ["Value"] = "1" }),
                Rename("a", "n", "n"), Rename("b", "n", "n"), Rename("c", "n", "via"), Rename("d", "via", "seen")
            ],
            [Edge("start", "seed"), Edge("seed", "if"), Edge("if", "a", "true"), Edge("if", "b", "false"), Edge("a", "c"), Edge("b", "c"), Edge("c", "d")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Runs(run, "a").Sum(r => r["rowCount"]!.GetValue<int>()).Should().Be(big);
        Runs(run, "b").Where(r => r["status"]!.GetValue<string>() == "Success").Sum(r => r["rowCount"]!.GetValue<int>()).Should().Be(small);
        Runs(run, "d").Where(r => r["status"]!.GetValue<string>() == "Success").SelectMany(r => Items(r)).Select(i => i!["seen"]!.GetValue<int>())
            .Should().BeEquivalentTo(seed.Contains("SELECT 1") ? [2, 1] : new[] { 2 });
    }

    // Append keeps input 1 rows before input 2 rows
    [Fact(DisplayName = "Merge after an If appends the true branch before the false branch")]
    public async Task MergeOrdersTrueBranchFirst()
    {
        var (client, connectionId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"), Seed(connectionId, "SELECT 0 AS n UNION ALL SELECT 2 UNION ALL SELECT 3"),
                Node("if", "if", new JsonObject { ["Column"] = "n", ["Operator"] = "greaterThan", ["Value"] = "1" }),
                Rename("big", "n", "big"), Rename("small", "n", "small"),
                Node("join", "merge", new JsonObject { ["Mode"] = "append" })
            ],
            [Edge("start", "seed"), Edge("seed", "if"), Edge("if", "big", "true"), Edge("if", "small", "false"), Edge("big", "join", toPort: "input1"), Edge("small", "join", toPort: "input2")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        var joined = Items(Runs(run, "join").Single());
        joined.Select(i => i!.AsObject().First().Key + i.AsObject().First().Value).Should().Equal("big2", "big3", "small0");
    }

    // The step fails with the reason and later steps never run
    [Fact(DisplayName = "Expression that reads a missing node fails the step and stops the run")]
    public async Task MissingNodeExpressionFailsRun()
    {
        var (client, connectionId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"), Seed(connectionId, "SELECT 'ada' AS name"),
                Node("ghost", "if", new JsonObject { ["Column"] = "name", ["Operator"] = "equals", ["Value"] = "{{ node.ghost_node.first.x }}" }),
                Rename("after", "name", "name")
            ],
            [Edge("start", "seed"), Edge("seed", "ghost"), Edge("ghost", "after", "true"), Edge("ghost", "after", "false")]);

        run["status"]!.GetValue<string>().Should().Be("Failed");
        Runs(run, "ghost").Single()["errorMessage"]!.GetValue<string>().Should().Contain("Value").And.Contain("ghost_node");
        Runs(run, "after").Should().OnlyContain(r => r["status"]!.GetValue<string>() != "Success");
    }

    // A later step reads an earlier branch by node id
    [Fact(DisplayName = "Step after a merge reads a value from one branch by node ID")]
    public async Task MergedStepReadsBranchByNodeId()
    {
        var (client, connectionId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"), Seed(connectionId, "SELECT 1 AS n"),
                Node("a", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT 'from A' AS a" }),
                Node("join", "merge", new JsonObject { ["Mode"] = "append" }),
                Node("use", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT {{ node.a.first.a }} AS fromA" })
            ],
            [Edge("start", "seed"), Edge("start", "a"), Edge("a", "join", toPort: "input1"), Edge("seed", "join", toPort: "input2"), Edge("join", "use")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Items(Runs(run, "use").Single()).Single()!["fromA"]!.GetValue<string>().Should().Be("from A");
    }
}
