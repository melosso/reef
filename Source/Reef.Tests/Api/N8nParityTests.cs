using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

// Engine cases ported from the n8n playwright workflows and engine parity fixtures
[Collection(ApiCollection.Name)]
public class N8nParityTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<(HttpClient Client, string ConnectionId)> SetupAsync()
    {
        var client = await factory.CreateAdminClientAsync();
        var db = Path.Combine(factory.DataFolder, $"parity-{Guid.NewGuid():N}.db");
        var connectionId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"Parity {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={db}", isActive = true, hash = "" }, _ct));
        return (client, connectionId);
    }

    private static JsonObject Seed(string connectionId, string sql) => Node("seed", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = sql });

    private static JsonObject Rename(string id, string from, string to) =>
        Node(id, "mapping", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["sourceColumn"] = from, ["targetColumn"] = to }) });

    private async Task<JsonObject> RunAsync(HttpClient client, JsonArray nodes, JsonArray edges)
    {
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/workflows", new JsonObject { ["name"] = $"Parity {Guid.NewGuid():N}", ["nodes"] = nodes, ["edges"] = edges }, _ct));
        return await TestWorkflows.RunAsync(client, id);
    }

    private static List<JsonObject> Runs(JsonObject run, string nodeId) =>
        [.. run["nodes"]!.AsArray().Select(n => n!.AsObject()).Where(n => n["nodeId"]!.GetValue<string>() == nodeId)];

    private static JsonArray Items(JsonObject nodeRun) =>
        JsonNode.Parse(nodeRun["outputSampleJson"]!.GetValue<string>())!["main"]!["items"]!.AsArray();

    // Same_slot_convergence.json: both if branches feed one input, every row reaches the end once
    [Theory]
    [InlineData("SELECT 1 AS n UNION ALL SELECT 2", 1, 1)]
    [InlineData("SELECT 2 AS n", 1, 0)]
    public async Task BranchesThatConvergeOnOneInputDeliverEveryRowOnce(string seed, int big, int small)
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

    // hand-written.ts "if into merge": append keeps input 1 rows before input 2 rows
    [Fact]
    public async Task IfIntoMergeAppendsTheTrueBranchBeforeTheFalseBranch()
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

    // hand-written.ts "reference to a node that does not exist": the step fails with the reason and later steps never run
    [Fact]
    public async Task ExpressionThatReadsAMissingNodeFailsTheStepAndStopsTheRun()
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

    // hand-written.ts "reference across a merge to the other branch": a later step reads an earlier branch by node id
    [Fact]
    public async Task StepAfterAMergeReadsAValueFromOneBranchByNodeId()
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
