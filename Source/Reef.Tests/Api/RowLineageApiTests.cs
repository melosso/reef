using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Services;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

// If false branch: Paired_item_after_if_false_branch.json
[Collection(ApiCollection.Name)]
public class RowLineageApiTests(ReefApiFactory factory)
{
    private const string People = "[{ id: 1, team: 'a', name: 'Ann' }, { id: 2, team: 'a', name: 'Bob' }, { id: 3, team: 'b', name: 'Cas' }]";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "A row after the false branch reads its own source row")]
    public async Task IfFalseBranch()
    {
        var run = await RunAsync(
            [Set("seed", ("numbers", "{{ [1, 2] }}")), Node("split", "splitout", new JsonObject { ["Field"] = "numbers" }), If("one", "numbers", "1"), Set("read", ("found", "{{ node.split.item.numbers }}"))],
            [Edge("start", "seed"), Edge("seed", "split"), Edge("split", "one"), Edge("one", "read", "false")],
            Node("start", "manual", new JsonObject { ["AlwaysOutput"] = true }));

        Column(run, "read", "found").Should().Equal("2");
    }

    [Fact(DisplayName = "Rows keep their source through Sort, Mapping and Split out")]
    public async Task RebuiltRows()
    {
        var run = await RunAsync(
        [
            Rows(People), Node("sorted", "sort", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["column"] = "id", ["descending"] = true }) }),
            Node("renamed", "mapping", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["sourceColumn"] = "team", ["targetColumn"] = "group" }) }),
            Set("list", ("both", "{{ [json.group, node.rows.item.id] }}")), Node("split", "splitout", new JsonObject { ["Field"] = "both" }), Set("read", ("found", "{{ node.rows.item.name }}"))
        ]);

        Column(run, "read", "found").Should().Equal("Cas", "Cas", "Bob", "Bob", "Ann", "Ann");
    }

    [Fact(DisplayName = "A joined row reads both of its source rows")]
    public async Task Join()
    {
        var run = await RunAsync(
            [Rows(People), Rows("[{ team: 'b', city: 'Breda' }, { team: 'a', city: 'Assen' }]", "teams"), Merge("join"), Set("read", ("found", "{{ node.rows.item.name }} {{ node.teams.item.city }}"))],
            [Edge("start", "rows"), Edge("start", "teams"), Edge("rows", "join", toPort: "input1"), Edge("teams", "join", toPort: "input2"), Edge("join", "read")]);

        Column(run, "read", "found").Should().Equal("Ann Assen", "Bob Assen", "Cas Breda");
    }

    [Fact(DisplayName = "Rows keep their source after a loop ends")]
    public async Task Loop()
    {
        var run = await RunAsync(
            [Rows(People), Node("batch", "loop", new JsonObject { ["BatchSize"] = 1 }), Set("inside", ("pass", "{{ run_index }}")), Set("read", ("found", "{{ node.rows.item.name }} {{ node.inside.item.pass }}"))],
            [Edge("start", "rows"), Edge("rows", "batch"), Edge("batch", "inside", "loop"), Edge("inside", "batch"), Edge("batch", "read", "done")]);

        Column(run, "read", "found").Should().Equal("Ann 0", "Bob 1", "Cas 2");
    }

    [Fact(DisplayName = "A step that runs for each row keeps the source of its results")]
    public async Task RunPerRow()
    {
        var run = await RunAsync([Rows(People), Node("ask", "command", new JsonObject { ["Runs"] = "Script", ["Interpreter"] = "node", ["Script"] = "console.log('[{}, {}]')", ["ReturnRows"] = true, ["RunPerRow"] = true }), Set("read", ("found", "{{ node.rows.item.id }}"))]);

        Column(run, "read", "found").Should().Equal("1", "1", "2", "2", "3", "3");
    }

    [Fact(DisplayName = "A row without a source fails with the name of the step")]
    public async Task NoSource()
    {
        var run = await RunAsync([Rows(People), Rows("[{ id: 9 }]", "fresh"), Set("read", ("found", "{{ node.rows.item.id }}"))]);

        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("does not come from a row of rows").And.Contain("node.rows.first");
    }

    [Fact(DisplayName = "A row with several sources fails instead of picking one")]
    public async Task SeveralSources()
    {
        var run = await RunAsync(
            [Rows(People), Set("left", ("side", "left")), Set("right", ("side", "right")), Merge("join"), Set("read", ("found", "{{ node.rows.item.id }}"))],
            [Edge("start", "rows"), Edge("rows", "left"), Edge("rows", "right"), Edge("left", "join", toPort: "input1"), Edge("right", "join", toPort: "input2"), Edge("join", "read")]);

        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("comes from 2 rows of rows");
    }

    [Fact(DisplayName = "Rows keep their source after an approval")]
    public async Task Approval()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client,
            [Rows(People), Node("batch", "loop", new JsonObject { ["BatchSize"] = 2 }), Set("inside", ("pass", "{{ run_index }}")), Set("short", false, ("n", "1")), Node("gate", "approval"), Node("again", "approval"), Set("read", ("found", "{{ node.rows.item.name }} {{ node.inside.item.pass }}"))],
            [Edge("start", "rows"), Edge("rows", "batch"), Edge("batch", "inside", "loop"), Edge("inside", "batch"), Edge("batch", "short", "done"), Edge("short", "gate"), Edge("gate", "again", "approved"), Edge("again", "read", "approved")]);

        var run = await ApproveAsync(client, await ApproveAsync(client, await TestWorkflows.RunAsync(client, id)));

        Column(run, "read", "found").Should().Equal("Ann 0", "Bob 0", "Cas 1");
    }

    [Fact(DisplayName = "A run that paused before an update can still continue")]
    public async Task OlderCheckpoint()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, [Rows(People), Node("gate", "approval"), Set("read", ("found", "{{ node.rows.first.name }}"))], [Edge("start", "rows"), Edge("rows", "gate"), Edge("gate", "read", "approved")]);
        var paused = await TestWorkflows.RunAsync(client, id);
        var guid = (await HoldAsync(client, paused))["guid"]!.ToString();
        var encryption = factory.Services.GetRequiredService<EncryptionService>();
        await using (var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False"))
        {
            var saved = JsonNode.Parse(encryption.Decrypt((await db.ExecuteScalarAsync<string>("SELECT Payload FROM WorkflowHolds WHERE Guid = @guid", new { guid }))!))!.AsObject();
            saved.Remove("rows").Should().BeTrue();
            await db.ExecuteAsync("UPDATE WorkflowHolds SET Payload = @payload WHERE Guid = @guid", new { guid, payload = encryption.Encrypt(saved.ToJsonString()) });
        }

        Column(await ApproveAsync(client, paused), "read", "found").Should().Equal("Ann", "Ann", "Ann");
    }

    [Theory(DisplayName = "Smart Sync sends a row again when it failed earlier in the run")]
    [InlineData("approval")]
    [InlineData("split")]
    public async Task FailureBeforeSmartSync(string between)
    {
        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new { name = $"Lineage {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={Path.Combine(factory.DataFolder, "lineage.db")}", isActive = true, hash = "" }, _ct));
        var check = Node("check", "query", new JsonObject
        {
            ["ConnectionId"] = connection, ["Query"] = "SELECT {{ json.id }} AS id, json(CASE {{ json.name }} WHEN 'Bob' THEN 'broken' ELSE '1' END) AS valid", ["RunPerRow"] = true, ["OnError"] = "ErrorOutput"
        });
        var id = await CreateAsync(client,
            [Rows(People), check, Node("all", "merge", new JsonObject { ["Mode"] = "append" }), Node("renamed", "mapping", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["sourceColumn"] = "id", ["targetColumn"] = "key" }) }), Node("gate", between, new JsonObject { ["Column"] = "key" }), Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "key" })],
            [Edge("start", "rows"), Edge("rows", "check"), Edge("check", "all", toPort: "input1"), Edge("check", "all", "error", "input2"), Edge("all", "renamed"), Edge("renamed", "gate"), Edge("gate", "sync", between == "approval" ? "approved" : "main")]);

        Column(await SendAsync(), "sync", "key").Should().Equal("1", "3", "2");
        Column(await SendAsync(), "sync", "key").Should().Equal("2");

        async Task<JsonObject> SendAsync() =>
            await TestWorkflows.RunAsync(client, id) is var run && between == "approval" ? await ApproveAsync(client, run) : run;
    }

    [Fact(DisplayName = "100,000 rows read their source row")]
    public async Task ManyRows()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client,
            [Rows("Array.from({ length: 100000 }, (_, id) => ({ id }))"), Set("short", false, ("n", "1")), Node("gate", "approval"), Set("read", ("found", "{{ node.rows.item.id }}")), If("last", "found", "99999")],
            [Edge("start", "rows"), Edge("rows", "short"), Edge("short", "gate"), Edge("gate", "read", "approved"), Edge("read", "last")]);

        var run = await ApproveAsync(client, await TestWorkflows.RunAsync(client, id));

        Column(run, "last", "found", "true").Should().Equal("99999");
    }

    private static JsonObject Rows(string list, string id = "rows") => Node(id, "command", new JsonObject
    {
        ["Runs"] = "Script", ["Interpreter"] = "node", ["Script"] = $"console.log(JSON.stringify({list}))", ["ReturnRows"] = true
    });

    private static JsonObject Set(string id, params (string Name, string Value)[] fields) => Set(id, true, fields);

    private static JsonObject Set(string id, bool keep, params (string Name, string Value)[] fields) => Node(id, "set", new JsonObject
    {
        ["Fields"] = new JsonArray([.. fields.Select(f => new JsonObject { ["name"] = f.Name, ["value"] = f.Value })]), ["KeepOtherColumns"] = keep
    });

    private static JsonObject If(string id, string column, string value) => Node(id, "if", new JsonObject { ["Column"] = column, ["Operator"] = "equals", ["Value"] = value });

    private static JsonObject Merge(string id) => Node(id, "merge", new JsonObject { ["Mode"] = "join", ["JoinColumn"] = "team" });

    private static IEnumerable<string?> Column(JsonObject run, string node, string column, string port = "main")
    {
        run["status"]!.GetValue<string>().Should().NotBe("Failed", run["errorMessage"]?.ToString());
        return JsonNode.Parse(NodeRun(run, node)!["outputSampleJson"]!.GetValue<string>())![port]!["items"]!.AsArray().Select(r => r![column]?.ToString());
    }

    private async Task<JsonObject> RunAsync(JsonObject[] steps, JsonObject[]? edges = null, JsonObject? start = null)
    {
        var client = await factory.CreateAdminClientAsync();
        return await TestWorkflows.RunAsync(client, edges is null ? await CreateChainAsync(client, steps) : await CreateAsync(client, steps, edges, start));
    }

    private async Task<string> CreateAsync(HttpClient client, JsonObject[] steps, JsonObject[] edges, JsonObject? start = null)
    {
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Lineage {Guid.NewGuid():N}", ["nodes"] = new JsonArray([start ?? Node("start", "manual"), .. steps]), ["edges"] = new JsonArray([.. edges])
        }, _ct);
        created.IsSuccessStatusCode.Should().BeTrue(await created.Content.ReadAsStringAsync(_ct));
        return (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private async Task<JsonNode> HoldAsync(HttpClient client, JsonObject paused) =>
        (await client.GetFromJsonAsync<JsonArray>("/api/workflow-holds", _ct))!
            .Single(h => h!["workflowExecutionId"]!.GetValue<string>() == paused["id"]!.GetValue<string>() && h["status"]!.GetValue<string>() == "Pending")!;

    private async Task<JsonObject> ApproveAsync(HttpClient client, JsonObject paused)
    {
        paused["status"]!.GetValue<string>().Should().Be("Waiting", paused["errorMessage"]?.ToString());
        var hold = await HoldAsync(client, paused);
        (await client.PostAsync($"/api/workflow-holds/{hold["guid"]}/approve", null, _ct)).EnsureSuccessStatusCode();
        return (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{paused["id"]}", _ct))!;
    }
}
