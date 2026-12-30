using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Tests.Destinations;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowRunApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private string _shopDb = "";

    private static JsonObject Node(string id, string type, JsonObject? config = null) =>
        new() { ["id"] = id, ["type"] = type, ["x"] = 0, ["y"] = 0, ["config"] = config ?? new JsonObject() };

    private static JsonObject Edge(string from, string to, string fromPort = "main", string toPort = "main") =>
        new() { ["from"] = from, ["fromPort"] = fromPort, ["to"] = to, ["toPort"] = toPort };

    private async Task<(HttpClient Client, string ConnectionId, string DestinationId)> SetupAsync()
    {
        var shopDb = Path.Combine(factory.DataFolder, $"shop-{Guid.NewGuid():N}.db");
        await using (var db = new SqliteConnection($"Data Source={shopDb}"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Orders (OrderId INTEGER PRIMARY KEY, Customer TEXT, Total REAL, Region TEXT);
                INSERT INTO Orders VALUES (1, 'Alpha', 50, 'North'), (2, 'Beta', 150, 'South'), (3, 'Gamma', 250, 'North'), (4, 'Delta', 75, 'West');
                CREATE TABLE Regions (Region TEXT, Manager TEXT);
                CREATE TABLE RunLog (Entry TEXT);
                CREATE TABLE ImportedOrders (OrderId INTEGER PRIMARY KEY, CustomerName TEXT);
                INSERT INTO Regions VALUES ('North', 'Noor'), ('South', 'Sam');
                """;
            await cmd.ExecuteNonQueryAsync(_ct);
        }
        var client = await factory.CreateAdminClientAsync();
        var created = await client.PostAsJsonAsync("/api/connections", new { name = $"Shop {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={shopDb}", isActive = true, hash = "" }, _ct);
        created.EnsureSuccessStatusCode();
        var connectionId = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
        var destinations = await client.GetFromJsonAsync<JsonArray>("/api/destinations", _ct);
        var destinationId = destinations!.First(d => d!["type"]!.GetValue<string>() == "Local")!["id"]!.GetValue<string>();
        _shopDb = shopDb;
        return (client, connectionId, destinationId);
    }

    private async Task<JsonObject> RunAsync(HttpClient client, JsonArray nodes, JsonArray edges) =>
        await RunAgainAsync(client, await CreateAsync(client, nodes, edges));

    private async Task<string> CreateAsync(HttpClient client, JsonArray nodes, JsonArray edges, int maxPasses = 1000)
    {
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject { ["name"] = $"Run {Guid.NewGuid():N}", ["nodes"] = nodes, ["edges"] = edges, ["maxPasses"] = maxPasses }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        return (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private async Task<JsonObject> RunAgainAsync(HttpClient client, string id)
    {
        var run = await client.PostAsync($"/api/workflows/{id}/run", null, _ct);
        run.StatusCode.Should().Be(HttpStatusCode.OK, await run.Content.ReadAsStringAsync(_ct));
        var runId = (await run.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
        return (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{runId}", _ct))!;
    }

    private static JsonObject NodeRun(JsonObject run, string nodeId) =>
        run["nodes"]!.AsArray().Single(n => n!["nodeId"]!.GetValue<string>() == nodeId)!.AsObject();

    private static JsonObject Output(JsonObject run, string nodeId, string port = "main") =>
        JsonNode.Parse(NodeRun(run, nodeId)["outputSampleJson"]!.GetValue<string>())![port]!.AsObject();

    [Fact(DisplayName = "If branch writes matching rows and skips an empty branch")]
    public async Task IfBranchWritesMatchingRows()
    {
        var (client, connectionId, destinationId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Customer, Total FROM Orders ORDER BY OrderId" }),
                Node("big", "if", new JsonObject { ["Column"] = "Total", ["Operator"] = "greaterThan", ["Value"] = "1000" }),
                Node("small", "if", new JsonObject { ["Column"] = "Total", ["Operator"] = "lessThan", ["Value"] = "100" }),
                Node("bigfile", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "CSV" }),
                Node("smallfile", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "CSV" })
            ],
            [Edge("start", "orders"), Edge("orders", "big"), Edge("orders", "small"), Edge("big", "bigfile", "true"), Edge("small", "smallfile", "true")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "bigfile")["status"]!.GetValue<string>().Should().Be("Skipped");
        NodeRun(run, "smallfile")["rowCount"]!.GetValue<int>().Should().Be(2);
        var orders = Output(run, "orders");
        orders["columns"]!.AsArray().Select(c => c!["name"]!.GetValue<string>()).Should().Equal("OrderId", "Customer", "Total");
        var file = Output(run, "smallfile")["files"]![0]!["path"]!.GetValue<string>();
        var lines = await File.ReadAllLinesAsync(file, _ct);
        lines.Skip(1).Where(l => l.Length > 0).Should().HaveCount(2).And.Contain(l => l.Contains("Alpha")).And.Contain(l => l.Contains("Delta"));
    }

    [Fact(DisplayName = "Run keeps step input and can be retried and deleted")]
    public async Task RunRetryAndDelete()
    {
        var (client, connectionId, _) = await SetupAsync();
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders" }),
                Node("big", "if", new JsonObject { ["Column"] = "OrderId", ["Operator"] = "greaterThan", ["Value"] = "2" })
            ],
            [Edge("start", "orders"), Edge("orders", "big")]);
        var first = await RunAgainAsync(client, id);

        NodeRun(first, "start")["inputSampleJson"].Should().BeNull();
        var input = JsonNode.Parse(NodeRun(first, "big")["inputSampleJson"]!.GetValue<string>())!["main"]!;
        input["total"]!.GetValue<int>().Should().Be(4);

        var retry = await client.PostAsync($"/api/workflow-executions/{first["id"]}/retry", null, _ct);
        retry.StatusCode.Should().Be(HttpStatusCode.OK, await retry.Content.ReadAsStringAsync(_ct));
        var second = (await retry.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        second["id"]!.GetValue<string>().Should().NotBe(first["id"]!.GetValue<string>());
        second["triggerNodeId"]!.GetValue<string>().Should().Be("start");

        (await client.DeleteAsync($"/api/workflow-executions/{first["id"]}", _ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"/api/workflow-executions/{first["id"]}", _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var left = await client.GetFromJsonAsync<JsonArray>($"/api/workflows/{id}/executions", _ct);
        left!.Select(r => r!["id"]!.GetValue<string>()).Should().Equal(second["id"]!.GetValue<string>());

        var workflow = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;
        workflow["nodes"] = new JsonArray(Node("go", "manual"));
        workflow["edges"] = new JsonArray();
        (await client.PutAsJsonAsync($"/api/workflows/{id}", workflow, _ct)).EnsureSuccessStatusCode();
        var orphan = await client.PostAsync($"/api/workflow-executions/{second["id"]}/retry", null, _ct);
        orphan.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await orphan.Content.ReadAsStringAsync(_ct)).Should().Contain("no longer in the workflow");
    }

    [Fact(DisplayName = "Switch routes rows and Merge joins the branches")]
    public async Task SwitchAndMergeRouteRows()
    {
        var (client, connectionId, _) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Region FROM Orders" }),
                Node("regions", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT Region, Manager FROM Regions" }),
                Node("route", "switch", new JsonObject { ["Column"] = "Region", ["Cases"] = new JsonArray(new JsonObject { ["Value"] = "north" }) }),
                Node("join", "merge", new JsonObject { ["Mode"] = "join", ["JoinColumn"] = "Region" })
            ],
            [Edge("start", "orders"), Edge("start", "regions"), Edge("orders", "route"), Edge("route", "join", "north", "input1"), Edge("regions", "join", toPort: "input2")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Output(run, "route", "north")["total"]!.GetValue<int>().Should().Be(2);
        Output(run, "route", "fallback")["total"]!.GetValue<int>().Should().Be(2);
        var joined = Output(run, "join")["items"]!.AsArray();
        joined.Should().HaveCount(2).And.OnlyContain(r => r!["Manager"]!.GetValue<string>() == "Noor");
    }

    [Fact]
    public async Task RunningStepIsVisibleBeforeItEnds()
    {
        var (client, _, _) = await SetupAsync();
        var called = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(_ct);
            called.SetResult();
            await release.Task.WaitAsync(_ct);
            await socket.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n[]"u8.ToArray(), _ct);
        }, _ct);
        var id = await CreateAsync(client,
            [Node("start", "manual"), Node("slow", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = $"http://127.0.0.1:{port}/" } })],
            [Edge("start", "slow")]);

        var ending = RunAgainAsync(client, id);
        await called.Task.WaitAsync(TimeSpan.FromSeconds(20), _ct);
        var latest = (await client.GetFromJsonAsync<JsonArray>("/api/workflow-executions/latest", _ct))!.Single(r => r!["workflowId"]!.GetValue<string>() == id)!;
        latest["status"]!.GetValue<string>().Should().Be("Running");
        var live = await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{latest["id"]}", _ct);
        NodeRun(live!, "start")["status"]!.GetValue<string>().Should().Be("Success");
        NodeRun(live!, "slow")["status"]!.GetValue<string>().Should().Be("Running");

        release.SetResult();
        NodeRun(await ending, "slow")["status"]!.GetValue<string>().Should().NotBe("Running");
        await server;
        listener.Stop();
    }

    [Theory(DisplayName = "Failed node fails the run and stops downstream nodes")]
    [InlineData("SELECT * FROM Missing", "Missing")]
    [InlineData("SELECT * FROM", "incomplete input")]
    public async Task FailedNodeStopsRun(string query, string error)
    {
        var (client, connectionId, destinationId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = query }),
                Node("file", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "JSON" })
            ],
            [Edge("start", "orders"), Edge("orders", "file")]);

        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().StartWith("Query: ").And.Contain(error);
        NodeRun(run, "orders")["status"]!.GetValue<string>().Should().Be("Failed");
        run["nodes"]!.AsArray().Should().NotContain(n => n!["nodeId"]!.GetValue<string>() == "file");
    }
    [Fact(DisplayName = "Template renders rows and the destination uploads the file")]
    public async Task TemplateFileUploads()
    {
        var (client, connectionId, destinationId) = await SetupAsync();
        var template = await client.PostAsJsonAsync("/api/templates", new
        {
            name = $"Lines {Guid.NewGuid():N}",
            type = "ScribanTemplate",
            outputFormat = "CSV",
            template = "{{ for row in data }}{{ row.Customer }};{{ end }}"
        }, _ct);
        template.EnsureSuccessStatusCode();
        var templateId = (await template.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT Customer FROM Orders ORDER BY OrderId" }),
                Node("render", "template", new JsonObject { ["TemplateId"] = templateId }),
                Node("file", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "Files" })
            ],
            [Edge("start", "orders"), Edge("orders", "render"), Edge("render", "file")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        var rendered = Output(run, "render");
        rendered["nodeType"]!.GetValue<string>().Should().Be("template");
        rendered["activity"]!["preview"]!.GetValue<string>().Should().Be("Alpha;Beta;Gamma;Delta;");
        rendered["activity"]!["truncated"]!.GetValue<bool>().Should().BeFalse();
        Output(run, "file")["total"]!.GetValue<int>().Should().Be(4);
        Output(run, "file")["activity"].Should().BeNull();
        var files = Output(run, "file")["files"]!.AsArray();
        files.Should().HaveCount(1);
        (await File.ReadAllTextAsync(files[0]!["path"]!.GetValue<string>(), _ct)).Should().Be("Alpha;Beta;Gamma;Delta;");
    }

    [Fact(DisplayName = "Template log limits the first preview across row invocations")]
    public async Task TemplateLogPreviewLimited()
    {
        var (client, connectionId, _) = await SetupAsync();
        var templateId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/templates", new
        {
            name = $"Long output {Guid.NewGuid():N}",
            type = "ScribanTemplate",
            outputFormat = "XML",
            template = "<customer>{{ data[0].Customer }}</customer>" + new string('x', 9000)
        }, _ct));

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT Customer FROM Orders ORDER BY OrderId" }),
                Node("render", "template", new JsonObject { ["TemplateId"] = templateId, ["RunPerRow"] = true })
            ],
            [Edge("start", "orders"), Edge("orders", "render")]);

        var output = Output(run, "render");
        output["files"]!.AsArray().Should().HaveCount(4);
        var activity = output["activity"]!;
        activity["count"]!.GetValue<int>().Should().Be(4);
        activity["preview"]!.GetValue<string>().Should().StartWith("<customer>Alpha</customer>").And.HaveLength(8192);
        activity["truncated"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task ProcessNodesRunStatementsAroundTheQuery()
    {
        var (client, connectionId, _) = await SetupAsync();
        JsonObject Hook(string command, bool continueOnError = false) => new()
        {
            ["ConnectionId"] = connectionId,
            ["Runs"] = "Query",
            ["Command"] = command,
            ["ContinueOnError"] = continueOnError
        };

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("pre", "command", Hook("INSERT INTO RunLog VALUES ('pre')")),
                Node("log", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT Entry FROM RunLog" }),
                Node("post", "command", Hook("INSERT INTO RunLog VALUES ('post {rowcount}')")),
                Node("broken", "command", Hook("INSERT INTO Nowhere VALUES (1)", continueOnError: true))
            ],
            [Edge("start", "pre"), Edge("pre", "log"), Edge("log", "post"), Edge("post", "broken")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Output(run, "log")["items"]![0]!["Entry"]!.GetValue<string>().Should().Be("pre");
        NodeRun(run, "broken")["status"]!.GetValue<string>().Should().Be("Warning");
        NodeRun(run, "broken")["errorMessage"]!.GetValue<string>().Should().Contain("Nowhere");
        await using var db = new SqliteConnection($"Data Source={_shopDb}");
        await db.OpenAsync(_ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Entry FROM RunLog WHERE Entry LIKE 'post%'";
        (await cmd.ExecuteScalarAsync(_ct)).Should().Be("post 1");
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SplitNodeWritesOneFilePerColumnValue(bool perRowStepBetween)
    {
        var (client, connectionId, destinationId) = await SetupAsync();
        var last = perRowStepBetween ? "log" : "split";

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Region FROM Orders" }),
                Node("split", "split", new JsonObject { ["Column"] = "Region", ["FileName"] = "orders_{splitkey}.{format}", ["ExcludeColumn"] = true }),
                Node("log", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["RunPerRow"] = true, ["Command"] = "INSERT INTO RunLog VALUES ('row')" }),
                Node("file", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "CSV" })
            ],
            [Edge("start", "orders"), Edge("orders", "split"), Edge("split", "log"), Edge(last, "file")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        var files = Output(run, "file")["files"]!.AsArray().Select(f => f!["path"]!.GetValue<string>()).ToList();
        files.Select(Path.GetFileName).Should().BeEquivalentTo("orders_North.csv", "orders_South.csv", "orders_West.csv");
        var north = await File.ReadAllLinesAsync(files.Single(f => f.EndsWith("orders_North.csv")), _ct);
        north[0].Should().NotContain("Region");
        north.Skip(1).Count(l => l.Length > 0).Should().Be(2);
    }
    [Theory]
    [InlineData("Key")]
    [InlineData("EntireRow")]
    public async Task SmartSyncTracksEditsAndDeletes(string mode)
    {
        var (client, connectionId, _) = await SetupAsync();
        var config = new JsonObject { ["MatchMode"] = mode, ["TrackDeletes"] = true };
        if (mode == "Key") config["IdColumn"] = "Batch, Line";
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId,
                    ["Query"] = "SELECT (OrderId - 1) / 2 AS Batch, OrderId % 2 AS Line, Total FROM Orders ORDER BY OrderId" }),
                Node("sync", "deltasync", config)
            ],
            [Edge("start", "orders"), Edge("orders", "sync")]);

        var first = Output(await RunAgainAsync(client, id), "sync")["items"]!.AsArray();
        first.Should().HaveCount(4);
        NodeRun(await RunAgainAsync(client, id), "sync")["rowCount"]!.GetValue<int>().Should().Be(0);
        await using var db = new SqliteConnection($"Data Source={_shopDb}");
        await db.OpenAsync(_ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE Orders SET Total = 999 WHERE OrderId = 2; DELETE FROM Orders WHERE OrderId = 3";
        await cmd.ExecuteNonQueryAsync(_ct);

        var output = Output(await RunAgainAsync(client, id), "sync");
        var groups = output["groups"]!;
        groups["unchanged"]!["total"]!.GetValue<int>().Should().Be(2);
        var deleted = output["items"]!.AsArray().Where(r => r!["_ReefDeleted"]?.GetValue<bool>() == true).ToArray();
        if (mode == "Key")
        {
            groups["changed"]!["total"]!.GetValue<int>().Should().Be(1);
            deleted.Should().ContainSingle();
            deleted[0]!["Batch"]!.ToString().Should().Be("1");
            deleted[0]!["Line"]!.ToString().Should().Be("1");
        }
        else
        {
            groups["new"]!["total"]!.GetValue<int>().Should().Be(1);
            groups["changed"]!["total"]!.GetValue<int>().Should().Be(0);
            deleted.Select(r => r!["_ReefRowHash"]!.GetValue<string>()).Should().BeEquivalentTo(
                first.Skip(1).Take(2).Select(r => r!["_ReefRowHash"]!.GetValue<string>()));
        }
        NodeRun(await RunAgainAsync(client, id), "sync")["rowCount"]!.GetValue<int>().Should().Be(0);

        var identity = mode == "Key" ? """["0","1"]""" : first[0]!["_ReefRowHash"]!.GetValue<string>();
        var reset = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/sync/sync-state/reset", new { scope = "ids", ids = new[] { identity } }, _ct);
        reset.EnsureSuccessStatusCode();
        NodeRun(await RunAgainAsync(client, id), "sync")["rowCount"]!.GetValue<int>().Should().Be(1);
    }

    [Theory]
    [InlineData("Key", "CompositeHash", 2)]
    [InlineData("Key", "Skip", 1)]
    [InlineData("EntireRow", "CompositeHash", 1)]
    [InlineData("EntireRow", "Skip", 1)]
    [InlineData("EntireRow", "Strict", 0)]
    public async Task SmartSyncHandlesDuplicateIdentities(string mode, string strategy, int count)
    {
        var (client, connectionId, _) = await SetupAsync();
        var second = mode == "Key" ? "b" : "a";
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId,
                    ["Query"] = $"SELECT 1 AS Batch, 2 AS Line, 'a' AS Name UNION ALL SELECT 1, 2, '{second}'" }),
                Node("sync", "deltasync", new JsonObject { ["MatchMode"] = mode, ["IdColumn"] = "Batch, Line", ["DuplicateIds"] = strategy })
            ],
            [Edge("start", "orders"), Edge("orders", "sync")]);

        var run = await RunAgainAsync(client, id);
        if (strategy == "Strict")
        {
            run["status"]!.GetValue<string>().Should().Be("Failed");
            return;
        }
        NodeRun(run, "sync")["rowCount"]!.GetValue<int>().Should().Be(count);
        NodeRun(await RunAgainAsync(client, id), "sync")["rowCount"]!.GetValue<int>().Should().Be(0);
    }

    [Fact(DisplayName = "Smart Sync passes changed rows and saves state only after success")]
    public async Task SmartSyncPassesChangedRows()
    {
        var (client, connectionId, _) = await SetupAsync();
        JsonArray Nodes(string after) =>
        [
            Node("start", "manual"),
            Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Total FROM Orders" }),
            Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "OrderId" }),
            Node("after", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = after })
        ];
        JsonArray Edges() => [Edge("start", "orders"), Edge("orders", "sync"), Edge("sync", "after")];

        var failing = await CreateAsync(client, Nodes("INSERT INTO Nowhere VALUES (1)"), Edges());
        (await RunAgainAsync(client, failing))["status"]!.GetValue<string>().Should().Be("Failed");
        NodeRun(await RunAgainAsync(client, failing), "sync")["rowCount"]!.GetValue<int>().Should().Be(4);

        var working = await CreateAsync(client, Nodes("SELECT 1"), Edges());
        NodeRun(await RunAgainAsync(client, working), "sync")["rowCount"]!.GetValue<int>().Should().Be(4);
        await using (var db = new SqliteConnection($"Data Source={_shopDb}"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE Orders SET Total = 999 WHERE OrderId = 2";
            await cmd.ExecuteNonQueryAsync(_ct);
        }
        var second = await RunAgainAsync(client, working);

        second["status"]!.GetValue<string>().Should().Be("Success", second.ToJsonString());
        NodeRun(second, "sync")["rowCount"]!.GetValue<int>().Should().Be(1);
        Output(second, "sync")["items"]![0]!["OrderId"]!.GetValue<long>().Should().Be(2);
        var groups = Output(second, "sync")["groups"]!.AsObject();
        groups.ToDictionary(g => g.Key, g => g.Value!["total"]!.GetValue<int>()).Should().Equal(new Dictionary<string, int> { ["new"] = 0, ["changed"] = 1, ["unchanged"] = 3 });
        groups["unchanged"]!["items"]!.AsArray().Select(r => r!["OrderId"]!.GetValue<long>()).Should().NotContain(2);
    }
    [Fact]
    public async Task RunWarnsAboutStepsNoTriggerLeadsTo()
    {
        var (client, connectionId, _) = await SetupAsync();
        JsonObject Query() => new() { ["ConnectionId"] = connectionId, ["Query"] = "SELECT 1 AS Id" };
        var off = Node("off", "query", Query());
        off["disabled"] = true;

        var run = await RunAsync(client,
            [Node("start", "manual"), Node("hook", "webhook"), Node("used", "query", Query()), Node("other", "query", Query()), Node("loose", "query", Query()), off],
            [Edge("start", "used"), Edge("hook", "other")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        run["errorMessage"]!.GetValue<string>().Split('\n').Should().ContainSingle().Which.Should().Contain("connected");
    }

    [Theory]
    [InlineData("Skip", "Skip")]
    [InlineData("Strict", "Skip")]
    public async Task SmartSyncListsSkippedRowsWithTheReason(string duplicates, string empty)
    {
        var (client, connectionId, _) = await SetupAsync();
        var repeated = duplicates == "Skip" ? " UNION ALL SELECT 1, 'again'" : "";
        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId,
                    ["Query"] = $"SELECT 1 AS Id, 'first' AS Name UNION ALL SELECT NULL, 'none' UNION ALL SELECT NULL, 'none too'{repeated}" }),
                Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "Id", ["DuplicateIds"] = duplicates, ["EmptyIds"] = empty })
            ],
            [Edge("start", "orders"), Edge("orders", "sync")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "sync")["rowCount"]!.GetValue<int>().Should().Be(1);
        var skipped = Output(run, "sync")["groups"]!["skipped"]!["items"]!.AsArray()
            .ToDictionary(r => r!["Name"]!.GetValue<string>(), r => r!["_ReefSkipReason"]!.GetValue<string>());
        var expected = new Dictionary<string, string> { ["none"] = "Empty id", ["none too"] = "Empty id" };
        if (duplicates == "Skip") expected["again"] = "Duplicate id";
        skipped.Should().BeEquivalentTo(expected);
    }
    [Fact(DisplayName = "Import steps fetch, parse, map and write rows")]
    public async Task ImportPipelineWritesRows()
    {
        var (client, connectionId, _) = await SetupAsync();
        var inbox = Directory.CreateDirectory(Path.Combine(factory.DataFolder, $"inbox-{Guid.NewGuid():N}")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, "orders.csv"), "order_id,customer_name\n10,Gamma\n11,Delta\n", _ct);

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("fetch", "fetch", new JsonObject { ["From"] = "Local", ["Path"] = inbox, ["Pattern"] = "*.csv" }),
                Node("parse", "parse", new JsonObject { ["Format"] = "CSV" }),
                Node("map", "mapping", new JsonObject { ["Columns"] = new JsonArray(
                    new JsonObject { ["sourceColumn"] = "order_id", ["targetColumn"] = "OrderId", ["dataType"] = "int", ["isKeyColumn"] = true },
                    new JsonObject { ["sourceColumn"] = "customer_name", ["targetColumn"] = "CustomerName" }) }),
                Node("write", "write", new JsonObject { ["To"] = "Database", ["ConnectionId"] = connectionId, ["Table"] = "ImportedOrders",
                    ["Load"] = "Upsert", ["KeyColumns"] = "OrderId" })
            ],
            [Edge("start", "fetch"), Edge("fetch", "parse"), Edge("parse", "map"), Edge("map", "write")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Output(run, "fetch")["files"]!.AsArray().Should().ContainSingle();
        Output(run, "map")["columns"]!.AsArray().Select(c => c!["name"]!.GetValue<string>()).Should().Equal("OrderId", "CustomerName");
        NodeRun(run, "write")["rowCount"]!.GetValue<int>().Should().Be(2);
        Output(run, "write")["activity"]!["count"]!.GetValue<int>().Should().Be(2);
        await using var db = new SqliteConnection($"Data Source={_shopDb}");
        await db.OpenAsync(_ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT CustomerName FROM ImportedOrders WHERE OrderId = 11";
        (await cmd.ExecuteScalarAsync(_ct)).Should().Be("Delta");
    }
    [Theory(DisplayName = "Write reports failed rows and follows its error setting")]
    [InlineData(null, "Success", "Warning")]
    [InlineData("Fail", "Failed", "Failed")]
    [InlineData("Continue", "Success", "Warning")]
    [InlineData("ErrorOutput", "Success", "Warning")]
    public async Task WriteFailuresFollowErrorSetting(string? onError, string runStatus, string stepStatus)
    {
        var (client, connectionId, _) = await SetupAsync();
        var table = $"Lines{Guid.NewGuid():N}";
        await using (var db = new SqliteConnection($"Data Source={_shopDb}"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = $"CREATE TABLE {table} (Id INTEGER PRIMARY KEY, Quantity INTEGER CONSTRAINT positive CHECK (Quantity > 0))";
            await cmd.ExecuteNonQueryAsync(_ct);
        }
        var config = new JsonObject { ["To"] = "Database", ["ConnectionId"] = connectionId, ["Table"] = table, ["Load"] = "Upsert", ["KeyColumns"] = "Id" };
        if (onError is not null)
            config["OnError"] = onError;

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("rows", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT 1 AS Id, 5 AS Quantity UNION ALL SELECT 2, 0" }),
                Node("write", "write", config)
            ],
            [Edge("start", "rows"), Edge("rows", "write")]);

        run["status"]!.GetValue<string>().Should().Be(runStatus, run.ToJsonString());
        run["errorMessage"]!.GetValue<string>().Should().StartWith("Write: 1 rows were not written").And.Contain("positive");
        NodeRun(run, "write")["status"]!.GetValue<string>().Should().Be(stepStatus);
        if (onError != "ErrorOutput")
            return;
        Output(run, "write")["items"]!.AsArray().Single()!["Id"]!.GetValue<int>().Should().Be(1);
        var failed = Output(run, "write", "error")["items"]!.AsArray().Single()!;
        failed["Id"]!.GetValue<int>().Should().Be(2);
        failed["error"]!.GetValue<string>().Should().Contain("positive");
    }
    [Fact(DisplayName = "Per-row fetch posts once per synced row and skips on the next run")]
    public async Task SyncedRowPostsOnce()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        var paths = new List<string>();
        api.Respond = url =>
        {
            paths.Add(url.AbsolutePath);
            return """{"id":1}""";
        };
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Customer FROM Orders WHERE OrderId < 3 ORDER BY OrderId" }),
                Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "OrderId" }),
                Node("note", "fetch", new JsonObject { ["From"] = "Http", ["Method"] = "POST", ["RunPerRow"] = true, ["SkipWhenEmpty"] = true,
                    ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "orders/{{ json.OrderId }}/notes" }, ["Body"] = """{"note":"Mail sent"}""" })
            ],
            [Edge("start", "orders"), Edge("orders", "sync"), Edge("sync", "note")]);

        var first = await RunAgainAsync(client, id);
        first["status"]!.GetValue<string>().Should().Be("Success", first.ToJsonString());
        paths.Should().Equal("/orders/1/notes", "/orders/2/notes");
        api.LastMethod.Should().Be("POST");
        api.LastRequestBody.Should().Be("""{"note":"Mail sent"}""");

        var second = await RunAgainAsync(client, id);
        NodeRun(second, "note")["status"]!.GetValue<string>().Should().Be("Skipped");
        paths.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("Key", "OrderId, Total")]
    [InlineData("EntireRow", "")]
    public async Task SmartSyncRetriesFailedRows(string mode, string columns)
    {
        var (client, connectionId, _) = await SetupAsync();
        await using var db = new SqliteConnection($"Data Source={_shopDb}");
        await db.OpenAsync(_ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE Accepted (Id INTEGER CHECK (Id <> 2))";
        await cmd.ExecuteNonQueryAsync(_ct);
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Total FROM Orders" }),
                Node("sync", "deltasync", new JsonObject { ["MatchMode"] = mode, ["IdColumn"] = columns }),
                Node("accept", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query",
                    ["Command"] = "INSERT INTO Accepted VALUES ({{ json.OrderId }})", ["RunPerRow"] = true, ["OnError"] = "ErrorOutput" })
            ],
            [Edge("start", "orders"), Edge("orders", "sync"), Edge("sync", "accept")]);

        (await RunAgainAsync(client, id))["status"]!.GetValue<string>().Should().Be("Success");
        var retry = Output(await RunAgainAsync(client, id), "sync")["items"]!.AsArray();
        retry.Should().ContainSingle();
        retry[0]!["OrderId"]!.GetValue<long>().Should().Be(2);
    }

    [Fact(DisplayName = "Smart Sync retries rows sent to an error output")]
    public async Task ErrorOutputRowsRetry()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        var paths = new List<string>();
        var down = true;
        api.Handle = (request, response) =>
        {
            paths.Add(request.Url!.AbsolutePath);
            if (down && request.Url.AbsolutePath == "/orders/2/notes")
                response.StatusCode = 400;
            return """{"id":1}""";
        };
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders WHERE OrderId < 4 ORDER BY OrderId" }),
                Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "OrderId" }),
                Node("note", "fetch", new JsonObject { ["From"] = "Http", ["Method"] = "POST", ["RunPerRow"] = true, ["SkipWhenEmpty"] = true, ["OnError"] = "ErrorOutput",
                    ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "orders/{{ json.OrderId }}/notes" }, ["Body"] = "{}" })
            ],
            [Edge("start", "orders"), Edge("orders", "sync"), Edge("sync", "note")]);

        (await RunAgainAsync(client, id))["status"]!.GetValue<string>().Should().Be("Success");
        down = false;
        (await RunAgainAsync(client, id))["status"]!.GetValue<string>().Should().Be("Success");
        await RunAgainAsync(client, id);

        paths.Should().Equal("/orders/1/notes", "/orders/2/notes", "/orders/3/notes", "/orders/2/notes");
    }

    [Fact(DisplayName = "Smart Sync commits rows whose failure is continued")]
    public async Task ContinuedRowsCommit()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        api.SetResponse(400, "down");
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders WHERE OrderId < 3" }),
                Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "OrderId" }),
                Node("note", "fetch", new JsonObject { ["From"] = "Http", ["Method"] = "POST", ["RunPerRow"] = true, ["SkipWhenEmpty"] = true, ["OnError"] = "Continue",
                    ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "orders/{{ json.OrderId }}/notes" }, ["Body"] = "{}" })
            ],
            [Edge("start", "orders"), Edge("orders", "sync"), Edge("sync", "note")]);

        await RunAgainAsync(client, id);
        var second = await RunAgainAsync(client, id);

        NodeRun(second, "note")["status"]!.GetValue<string>().Should().Be("Skipped");
        api.RequestCount.Should().Be(2);
    }

    [Fact(DisplayName = "Per-row step stops calling a failing API after five failures")]
    public async Task FailingApiTripsPerRowStep()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        api.SetResponse(400, "down");

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 8) SELECT i AS OrderId FROM n" }),
                Node("note", "fetch", new JsonObject { ["From"] = "Http", ["Method"] = "POST", ["RunPerRow"] = true, ["OnError"] = "ErrorOutput",
                    ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "orders/{{ json.OrderId }}/notes" }, ["Body"] = "{}" })
            ],
            [Edge("start", "orders"), Edge("orders", "note")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        api.RequestCount.Should().Be(5);
        var failed = Output(run, "note", "error")["items"]!.AsArray();
        failed.Select(r => r!["OrderId"]!.GetValue<long>()).Should().Equal(1, 2, 3, 4, 5, 6, 7, 8);
        failed[^1]!["error"]!.GetValue<string>().Should().Contain("5 rows in a row failed");
    }

    [Fact]
    public async Task FetchTurnsAnApiResponseIntoNestedItems()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        var paths = new List<string>();
        api.Respond = url =>
        {
            paths.Add(url.AbsolutePath);
            return """{"results":[{"id":20,"name":{"first":"Ada","last":"Lovelace"},"tags":["a","b"]},{"id":21,"name":{"first":"Alan"},"tags":[],"nat":"GB"}],"info":{"page":1}}""";
        };

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("api", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "users" }, ["RecordsPath"] = "results" }),
                Node("adults", "if", new JsonObject { ["Column"] = "id", ["Operator"] = "greaterThan", ["Value"] = "20" }),
                Node("map", "mapping", new JsonObject { ["Columns"] = new JsonArray(
                    new JsonObject { ["sourceColumn"] = "id", ["targetColumn"] = "OrderId", ["dataType"] = "int", ["isKeyColumn"] = true },
                    new JsonObject { ["sourceColumn"] = "name.first", ["targetColumn"] = "CustomerName" }) }),
                Node("write", "write", new JsonObject { ["To"] = "Database", ["ConnectionId"] = connectionId, ["Table"] = "ImportedOrders",
                    ["Load"] = "Upsert", ["KeyColumns"] = "OrderId" }),
                Node("detail", "fetch", new JsonObject { ["From"] = "Http", ["RunPerRow"] = true,
                    ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "users/{{ json.name.first }}/{{ json.tags[1] }}" } })
            ],
            [Edge("start", "api"), Edge("api", "adults"), Edge("adults", "map", "false"), Edge("map", "write"), Edge("adults", "detail", "false")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        var fetched = Output(run, "api");
        fetched["total"]!.GetValue<int>().Should().Be(2);
        fetched["columns"]!.AsArray().Select(c => c!["name"]!.GetValue<string>()).Should().Equal("id", "name", "tags", "nat");
        fetched["items"]![0]!["name"]!["last"]!.GetValue<string>().Should().Be("Lovelace");
        fetched["items"]![0]!["tags"]!.AsArray().Should().HaveCount(2);
        paths.Should().Contain("/users/Ada/b");
        Output(run, "map")["files"]!.AsArray().Should().ContainSingle();
        await using var db = new SqliteConnection($"Data Source={_shopDb}");
        await db.OpenAsync(_ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT CustomerName FROM ImportedOrders WHERE OrderId = 20";
        (await cmd.ExecuteScalarAsync(_ct)).Should().Be("Ada");
    }

    [Theory]
    [InlineData("", "text/plain", "hello", """[{"data":"hello"}]""", 1)]
    [InlineData("", null, "\u0001binary", "[]", 1)]
    [InlineData("Text", null, """{"a":1}""", """[{"data":"{\"a\":1}"}]""", 1)]
    [InlineData("File", "application/json", """[{"a":1}]""", "[]", 1)]
    [InlineData("", "application/json", """{"big":1e400,"price":0.1}""", """[{"big":"1e400","price":0.1}]""", 1)]
    public async Task FetchShapesTheResponseByFormat(string format, string? contentType, string body, string items, int files)
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer { ContentType = contentType };
        api.SetResponse(200, body);
        var id = await CreateAsync(client,
            [Node("start", "manual"), Node("api", "fetch", new JsonObject { ["From"] = "Http", ["Response"] = format, ["Settings"] = new JsonObject { ["url"] = api.BaseUrl } })],
            [Edge("start", "api")]);

        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/api/test", new JsonArray(), _ct);

        test.StatusCode.Should().Be(HttpStatusCode.OK, await test.Content.ReadAsStringAsync(_ct));
        var main = (await test.Content.ReadFromJsonAsync<JsonObject>(_ct))!["outputs"]!["main"]!;
        JsonNode.DeepEquals(main["items"], JsonNode.Parse(items)).Should().BeTrue(main["items"]!.ToJsonString());
        main["files"]!.AsArray().Should().HaveCount(files);
    }

    [Fact]
    public async Task FetchReturnsTheFullResponseAsOneItem()
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer { ContentType = "application/json" };
        api.SetResponse(200, """[{"a":1},{"a":2}]""");
        var id = await CreateAsync(client,
            [Node("start", "manual"), Node("api", "fetch", new JsonObject { ["From"] = "Http", ["FullResponse"] = true, ["Settings"] = new JsonObject { ["url"] = api.BaseUrl } })],
            [Edge("start", "api")]);

        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/api/test", new JsonArray(), _ct);
        var output = (await test.Content.ReadFromJsonAsync<JsonObject>(_ct))!["outputs"]!["main"]!;

        var item = output["items"]!.AsArray().Should().ContainSingle().Subject!;
        item["statusCode"]!.GetValue<int>().Should().Be(200);
        item["statusMessage"]!.GetValue<string>().Should().Be("OK");
        item["headers"]!["Content-Type"]!.GetValue<string>().Should().StartWith("application/json");
        item["body"]!.AsArray().Should().HaveCount(2);
        output["files"]![0]!["name"]!.GetValue<string>().Should().Be("response.json");
    }

    [Fact(DisplayName = "Fetch reports the time of the answered call without the retry wait")]
    public async Task FetchReportsTheResponseTime()
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        var calls = 0;
        api.Handle = (_, response) =>
        {
            if (++calls == 1)
                response.StatusCode = 429;
            else
                Thread.Sleep(200);
            return "ok";
        };
        var id = await CreateAsync(client,
            [Node("start", "manual"), Node("api", "fetch", new JsonObject { ["From"] = "Http", ["FullResponse"] = true, ["Settings"] = new JsonObject { ["url"] = api.BaseUrl } })],
            [Edge("start", "api")]);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/api/test", new JsonArray(), _ct);
        var total = watch.ElapsedMilliseconds;
        var item = (await test.Content.ReadFromJsonAsync<JsonObject>(_ct))!["outputs"]!["main"]!["items"]![0]!;

        calls.Should().Be(2);
        item["durationMs"]!.GetValue<long>().Should().BeGreaterThanOrEqualTo(190).And.BeLessThan(total - 200, "the wait before the retry is not response time");
    }

    [Fact(DisplayName = "Fetch fails when JSON is required and the response is not JSON")]
    public async Task NonJsonResponseFailsFetch()
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        api.SetResponse(200, "<html></html>");
        var id = await CreateAsync(client,
            [Node("start", "manual"), Node("api", "fetch", new JsonObject { ["From"] = "Http", ["Response"] = "Json", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl } })],
            [Edge("start", "api")]);

        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/api/test", new JsonArray(), _ct);

        test.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await test.Content.ReadAsStringAsync(_ct)).Should().Contain("not valid JSON");
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[fe80::1]/")]
    public async Task FetchRefusesLinkLocalAddresses(string url)
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client,
            [Node("start", "manual"), Node("api", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = url } })],
            [Edge("start", "api")]);

        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/api/test", new JsonArray(), _ct);

        test.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await test.Content.ReadAsStringAsync(_ct)).Should().Contain("link-local");
    }

    [Theory(DisplayName = "Email step sends one mail per row and applies the threshold")]
    [InlineData(100, "Failed")]
    [InlineData(50, "Success")]
    public async Task EmailSendsPerRow(int threshold, string status)
    {
        var (client, connectionId, _) = await SetupAsync();
        var recipients = 0;
        await using var smtp = new FakeSmtpServer(line => line.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase) && Interlocked.Increment(ref recipients) == 2 ? "550 5.1.1 mailbox unavailable" : null);
        var templateId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/templates", new { name = $"Mail {Guid.NewGuid():N}", type = "ScribanTemplate", outputFormat = "HTML", template = "<p>{{ rows[0].Email }}</p>" }, _ct));
        var mailServerId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new { name = $"Mail {Guid.NewGuid():N}", type = "Email", configurationJson = System.Text.Json.JsonSerializer.Serialize(EmailProfiles.Smtp(smtp.Port)) }, _ct));

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("people", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = EmailProfiles.Rows(3) }),
                Node("mail", "email", new JsonObject
                {
                    ["DestinationId"] = mailServerId, ["TemplateId"] = templateId, ["RecipientsFrom"] = "Column", ["RecipientsColumn"] = "Email",
                    ["Subject"] = "Hi", ["SuccessPercent"] = threshold
                })
            ],
            [Edge("start", "people"), Edge("people", "mail")]);

        run["status"]!.GetValue<string>().Should().Be(status, run.ToJsonString());
        smtp.Messages.Should().HaveCount(2);
        if (status == "Success")
            Output(run, "mail")["activity"]!["count"]!.GetValue<int>().Should().Be(2);
        NodeRun(run, "mail")["errorMessage"]!.GetValue<string>().Should().Contain("user2@example.com");
    }

    [Fact(DisplayName = "Email error output moves failed recipients out of main")]
    public async Task EmailErrorOutputSplitsFailures()
    {
        var (client, connectionId, _) = await SetupAsync();
        var recipients = 0;
        await using var smtp = new FakeSmtpServer(line => line.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase) && Interlocked.Increment(ref recipients) == 2 ? "550 5.1.1 mailbox unavailable" : null);
        var templateId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/templates", new { name = $"Mail {Guid.NewGuid():N}", type = "ScribanTemplate", outputFormat = "HTML", template = "<p>{{ rows[0].Email }}</p>" }, _ct));
        var mailServerId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new { name = $"Mail {Guid.NewGuid():N}", type = "Email", configurationJson = System.Text.Json.JsonSerializer.Serialize(EmailProfiles.Smtp(smtp.Port)) }, _ct));

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("people", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = EmailProfiles.Rows(3) }),
                Node("mail", "email", new JsonObject
                {
                    ["DestinationId"] = mailServerId, ["TemplateId"] = templateId, ["RecipientsFrom"] = "Column", ["RecipientsColumn"] = "Email",
                    ["Subject"] = "Hi", ["SuccessPercent"] = 50, ["OnError"] = "ErrorOutput"
                })
            ],
            [Edge("start", "people"), Edge("people", "mail")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Output(run, "mail")["items"]!.AsArray().Select(r => r!["Email"]!.GetValue<string>()).Should().NotContain("user2@example.com").And.HaveCount(2);
        var failed = Output(run, "mail", "error")["items"]!.AsArray().Single()!;
        failed["Email"]!.GetValue<string>().Should().Be("user2@example.com");
        failed["error"]!.GetValue<string>().Should().Contain("mailbox unavailable");
    }
    [Fact(DisplayName = "Destination removes its files when a later step fails")]
    public async Task DestinationRollsBackFiles()
    {
        var (client, connectionId, destinationId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders" }),
                Node("file", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "CSV", ["RemoveOnFailure"] = true }),
                Node("after", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO Nowhere VALUES (1)" })
            ],
            [Edge("start", "orders"), Edge("orders", "file"), Edge("file", "after")]);

        run["status"]!.GetValue<string>().Should().Be("Failed");
        var file = Output(run, "file")["files"]![0]!["path"]!.GetValue<string>();
        File.Exists(file).Should().BeFalse();
    }
    [Fact]
    public async Task EmptyQuerySkipsTheStepsAfterIt()
    {
        var (client, connectionId, destinationId) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("pre", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO RunLog VALUES ('pre')" }),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders WHERE 1 = 0" }),
                Node("file", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "CSV" }),
                Node("post", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO RunLog VALUES ('post')", ["SkipWhenEmpty"] = true }),
                Node("always", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO RunLog VALUES ('always')" })
            ],
            [Edge("start", "pre"), Edge("pre", "orders"), Edge("orders", "file"), Edge("orders", "post"), Edge("file", "always")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "pre")["status"]!.GetValue<string>().Should().Be("Success");
        NodeRun(run, "file")["status"]!.GetValue<string>().Should().Be("Skipped");
        NodeRun(run, "post")["status"]!.GetValue<string>().Should().Be("Skipped");
        NodeRun(run, "always")["status"]!.GetValue<string>().Should().Be("Success");
    }

    private static List<JsonObject> NodeRuns(JsonObject run, string nodeId) =>
        [.. run["nodes"]!.AsArray().Select(n => n!.AsObject()).Where(n => n["nodeId"]!.GetValue<string>() == nodeId)];

    private async Task<List<string>> RunLogAsync()
    {
        await using var db = new SqliteConnection($"Data Source={_shopDb}");
        await db.OpenAsync(_ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Entry FROM RunLog ORDER BY rowid";
        var entries = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(_ct);
        while (await reader.ReadAsync(_ct))
            entries.Add(reader.GetString(0));
        return entries;
    }

    [Fact]
    public async Task CycleFetchesPagesUntilAnEmptyPage()
    {
        var (client, _, _) = await SetupAsync();
        using var api = new MockHttpServer();
        api.Respond = url => int.Parse(url.Query.Split('=')[1]) is var page and <= 3 ? $"[{{\"id\":{page}0}},{{\"id\":{page}1}}]" : "[]";

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("page", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "items?page={{ run_index + 1 }}" } }),
                Node("parse", "parse", new JsonObject { ["Format"] = "JSON" }),
                Node("more", "if", new JsonObject { ["Column"] = "id", ["Operator"] = "isNotEmpty" })
            ],
            [Edge("start", "page"), Edge("page", "parse"), Edge("parse", "more"), Edge("more", "page", "true")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        api.RequestCount.Should().Be(4);
        NodeRuns(run, "page").Select(n => n["iteration"]!.GetValue<int>()).Should().Equal(0, 1, 2, 3);
        NodeRuns(run, "parse").Sum(n => n["rowCount"]!.GetValue<int>()).Should().Be(6);
    }

    [Fact]
    public async Task QueryReadsAValueFromAnEarlierQuery()
    {
        var (client, connectionId, _) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("top", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT MAX(OrderId) AS Top FROM Orders" }),
                Node("customer", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT Customer FROM Orders WHERE OrderId = {{ node.top.first.Top }}" })
            ],
            [Edge("start", "top"), Edge("top", "customer")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Output(run, "customer")["items"]!.AsArray().Should().ContainSingle().Which!["Customer"]!.GetValue<string>().Should().Be("Delta");
    }

    [Theory]
    [InlineData("JSON", "users.json", """[{"id":20,"name":{"first":"Ada","last":"Lovelace"},"tags":["a","b"]}]""")]
    [InlineData("YAML", "users.yaml", "- id: 20\n  name:\n    first: Ada\n    last: Lovelace\n  tags: [a, b]\n")]
    public async Task ParseKeepsNestedValuesLikeFetch(string format, string fileName, string content)
    {
        var (client, _, _) = await SetupAsync();
        var inbox = Directory.CreateDirectory(Path.Combine(factory.DataFolder, $"inbox-{Guid.NewGuid():N}")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, fileName), content, _ct);

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("fetch", "fetch", new JsonObject { ["From"] = "Local", ["Path"] = inbox, ["Pattern"] = fileName }),
                Node("parse", "parse", new JsonObject { ["Format"] = format })
            ],
            [Edge("start", "fetch"), Edge("fetch", "parse")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        var item = Output(run, "parse")["items"]![0]!;
        item["name"]!["last"]!.GetValue<string>().Should().Be("Lovelace");
        item["tags"]!.AsArray().Select(t => t!.GetValue<string>()).Should().Equal("a", "b");
    }

    [Fact]
    public async Task LoopDoneKeepsTheFilesOfItsInput()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        api.Respond = _ => """[{"id":1},{"id":2}]""";

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("api", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "ids" } }),
                Node("batch", "loop", new JsonObject { ["BatchSize"] = 1 }),
                Node("log", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO RunLog VALUES ('row')" })
            ],
            [Edge("start", "api"), Edge("api", "batch"), Edge("batch", "log", "loop"), Edge("log", "batch")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        var done = JsonNode.Parse(NodeRuns(run, "batch")[^1]["outputSampleJson"]!.GetValue<string>())!["done"]!;
        done["total"]!.GetValue<int>().Should().Be(2);
        done["files"]!.AsArray().Should().ContainSingle();
    }

    [Fact(DisplayName = "Steps after a filter that passes no rows skip, even with a response file")]
    public async Task EmptyFilterSkipsLaterSteps()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        api.Respond = _ => """[{"id":1},{"id":2}]""";

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("api", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "ids" } }),
                Node("big", "if", new JsonObject { ["Column"] = "id", ["Operator"] = "greaterThan", ["Value"] = "5" }),
                Node("map", "mapping", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["sourceColumn"] = "id", ["targetColumn"] = "OrderId", ["dataType"] = "int" }) }),
                Node("write", "write", new JsonObject { ["To"] = "Database", ["ConnectionId"] = connectionId, ["Table"] = "ImportedOrders", ["Load"] = "Upsert", ["KeyColumns"] = "OrderId" })
            ],
            [Edge("start", "api"), Edge("api", "big"), Edge("big", "map", "true"), Edge("map", "write")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "map")["status"]!.GetValue<string>().Should().Be("Skipped");
        NodeRun(run, "write")["status"]!.GetValue<string>().Should().Be("Skipped");
    }

    [Fact(DisplayName = "Loop sends rows in batches and Done returns every row")]
    public async Task LoopBatchesRows()
    {
        var (client, connectionId, _) = await SetupAsync();

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders" }),
                Node("batch", "loop", new JsonObject { ["BatchSize"] = 3 }),
                Node("log", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO RunLog VALUES ({{ run_index }} || ':{rowcount}')" })
            ],
            [Edge("start", "orders"), Edge("orders", "batch"), Edge("batch", "log", "loop"), Edge("log", "batch")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        (await RunLogAsync()).Should().Equal("0:3", "1:1");
        var passes = NodeRuns(run, "batch");
        passes.Should().HaveCount(3);
        JsonNode.Parse(passes[^1]["outputSampleJson"]!.GetValue<string>())!["done"]!["total"]!.GetValue<int>().Should().Be(4);
    }

    [Fact]
    public async Task EndlessCycleStopsAtThePassLimit()
    {
        var (client, connectionId, _) = await SetupAsync();
        JsonObject Select() => new() { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "SELECT 1" };

        var id = await CreateAsync(client,
            [Node("start", "manual"), Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders" }), Node("a", "command", Select()), Node("b", "command", Select())],
            [Edge("start", "orders"), Edge("orders", "a"), Edge("a", "b"), Edge("b", "a")], maxPasses: 5);
        var run = await RunAgainAsync(client, id);

        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["errorMessage"]!.GetValue<string>().Should().Contain("5");
        NodeRuns(run, "a").Should().HaveCount(5);
    }

    [Fact]
    public async Task RunPerRowBindsExpressionsAsSqlParameters()
    {
        var (client, connectionId, _) = await SetupAsync();
        const string attack = "x'); DROP TABLE Orders; --";
        await using (var setup = new SqliteConnection($"Data Source={_shopDb}"))
        {
            await setup.OpenAsync(_ct);
            await using var insert = setup.CreateCommand();
            insert.CommandText = "INSERT INTO Regions VALUES ($name, 'Mallory')";
            insert.Parameters.AddWithValue("$name", attack);
            await insert.ExecuteNonQueryAsync(_ct);
        }

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("names", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT Region AS Name FROM Regions ORDER BY rowid" }),
                Node("log", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO RunLog VALUES ({{ json.Name }})", ["RunPerRow"] = true })
            ],
            [Edge("start", "names"), Edge("names", "log")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Output(run, "log")["activity"]!["count"]!.GetValue<int>().Should().Be(3);
        (await RunLogAsync()).Should().Equal("North", "South", attack);
        await using var db = new SqliteConnection($"Data Source={_shopDb}");
        await db.OpenAsync(_ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Orders";
        (await cmd.ExecuteScalarAsync(_ct)).Should().Be(4L);
    }

    [Fact(DisplayName = "Email step holds mails for approval by the configured role")]
    public async Task EmailHoldsForApproval()
    {
        var (client, connectionId, _) = await SetupAsync();
        await using var smtp = new FakeSmtpServer(_ => null);
        var templateId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/templates", new { name = $"Mail {Guid.NewGuid():N}", type = "ScribanTemplate", outputFormat = "HTML", template = "<p>{{ rows[0].Email }}</p>" }, _ct));
        var mailServerId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new { name = $"Mail {Guid.NewGuid():N}", type = "Email", configurationJson = System.Text.Json.JsonSerializer.Serialize(EmailProfiles.Smtp(smtp.Port)) }, _ct));

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("people", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = EmailProfiles.Rows(3) }),
                Node("mail", "email", new JsonObject
                {
                    ["DestinationId"] = mailServerId, ["TemplateId"] = templateId, ["RecipientsFrom"] = "Column", ["RecipientsColumn"] = "Email",
                    ["Subject"] = "Hi", ["RequireApproval"] = true, ["ApproverRoles"] = new JsonArray("Admin")
                })
            ],
            [Edge("start", "people"), Edge("people", "mail")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "mail")["errorMessage"]!.GetValue<string>().Should().Contain("3 emails wait for approval");
        smtp.Messages.Should().BeEmpty();
        var approvals = (await client.GetFromJsonAsync<JsonObject>("/api/email-approvals?status=Pending&pageSize=100", _ct))!["data"]!.AsArray()
            .Where(a => a!["workflowExecutionId"]?.GetValue<string>() == run["id"]!.GetValue<string>()).ToList();
        approvals.Should().HaveCount(3).And.OnlyContain(a => a!["nodeId"]!.GetValue<string>() == "mail");
        var approve = await client.PostAsJsonAsync($"/api/email-approvals/{approvals[0]!["guid"]!.GetValue<string>()}/approve", new { notes = "ok" }, _ct);
        approve.StatusCode.Should().Be(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync(_ct));
    }

    [Fact]
    public async Task SmartSyncSavesStateWhenAnotherBranchFails()
    {
        var (client, connectionId, _) = await SetupAsync();
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Total FROM Orders" }),
                Node("sync", "deltasync", new JsonObject { ["IdColumn"] = "OrderId" }),
                Node("broken", "command", new JsonObject { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = "INSERT INTO Nowhere VALUES (1)" })
            ],
            [Edge("start", "orders"), Edge("orders", "sync"), Edge("start", "broken")]);

        (await RunAgainAsync(client, id))["status"]!.GetValue<string>().Should().Be("Failed");
        var second = await RunAgainAsync(client, id);

        NodeRun(second, "sync")["rowCount"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task DestinationSendsToTheChosenEndpoint()
    {
        var (client, connectionId, _) = await SetupAsync();
        using var api = new MockHttpServer();
        var paths = new List<string>();
        api.Respond = url =>
        {
            lock (paths)
                paths.Add(url.AbsolutePath);
            return "ok";
        };
        var destinationId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations", new
        {
            name = $"Api {Guid.NewGuid():N}",
            type = "Http",
            configurationJson = System.Text.Json.JsonSerializer.Serialize(new { url = api.BaseUrl + "base", method = "POST" })
        }, _ct));
        var endpointId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync($"/api/destinations/{destinationId}/endpoints", new { name = "Orders", pathSuffix = "orders" }, _ct));

        var run = await RunAsync(client,
            [
                Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId FROM Orders" }),
                Node("send", "destination", new JsonObject { ["DestinationId"] = destinationId, ["EndpointId"] = endpointId, ["Format"] = "JSON" })
            ],
            [Edge("start", "orders"), Edge("orders", "send")]);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        paths.Should().ContainSingle().Which.Should().Be("/base/orders");
    }

    [Fact]
    public async Task NodeTestRunsOneStepWithPostedRows()
    {
        var (client, connectionId, destinationId) = await SetupAsync();
        var id = await CreateAsync(client,
            [
                Node("start", "manual"),
                Node("big", "if", new JsonObject { ["Column"] = "Total", ["Operator"] = "greaterThan", ["Value"] = "100" }),
                Node("file", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "CSV" })
            ],
            [Edge("start", "big"), Edge("big", "file", "true")]);

        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/big/test", new JsonArray(new JsonObject { ["Total"] = 50 }, new JsonObject { ["Total"] = 150 }), _ct);

        test.StatusCode.Should().Be(HttpStatusCode.OK, await test.Content.ReadAsStringAsync(_ct));
        var outputs = (await test.Content.ReadFromJsonAsync<JsonObject>(_ct))!["outputs"]!;
        outputs["true"]!["total"]!.GetValue<int>().Should().Be(1);
        outputs["false"]!["items"]![0]!["Total"]!.GetValue<int>().Should().Be(50);
        (await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/file/test", new JsonArray(), _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetFromJsonAsync<JsonArray>($"/api/workflows/{id}/executions", _ct)).Should().BeEmpty();
    }

    [Fact(DisplayName = "Draft test runs unsaved settings and leaves the saved workflow alone")]
    public async Task DraftTestRunsUnsavedSettings()
    {
        var (client, connectionId, destinationId) = await SetupAsync();
        JsonObject Query(string sql) => Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = sql });
        var id = await CreateAsync(client, [Node("start", "manual"), Query("SELECT OrderId FROM Orders")], [Edge("start", "orders")]);
        var workflow = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;
        Task<HttpResponseMessage> TestDraft(JsonObject node)
        {
            var draft = workflow.DeepClone().AsObject();
            draft["nodes"] = new JsonArray(Node("start", "manual"), node, Node("unfinished", "query"));
            return client.PostAsJsonAsync($"/api/workflows/{id}/nodes/orders/test-draft", new JsonObject { ["workflow"] = draft, ["rows"] = new JsonArray() }, _ct);
        }

        var test = await TestDraft(Query("SELECT Customer FROM Orders WHERE Total > 100"));

        test.StatusCode.Should().Be(HttpStatusCode.OK, await test.Content.ReadAsStringAsync(_ct));
        (await test.Content.ReadFromJsonAsync<JsonObject>(_ct))!["outputs"]!["main"]!["items"]!.AsArray()
            .Select(i => i!["Customer"]!.GetValue<string>()).Should().Equal("Beta", "Gamma");
        var saved = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;
        saved["version"]!.GetValue<int>().Should().Be(1);
        saved["nodes"]![1]!["config"]!["Query"]!.GetValue<string>().Should().Be("SELECT OrderId FROM Orders");

        var invalid = await TestDraft(Query(""));
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await invalid.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]![0]!["field"]!.GetValue<string>().Should().Be("Query");
        (await TestDraft(Node("orders", "destination", new JsonObject { ["DestinationId"] = destinationId, ["Format"] = "CSV" })))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/orders/test-draft", new JsonObject(), _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "Draft test runs unsaved code, and the saved step test runs saved code")]
    public async Task DraftTestRunsCode()
    {
        var client = await factory.CreateAdminClientAsync();
        JsonObject Code(string text) => Node("scan", "code", new JsonObject { ["Code"] = text });
        var id = await CreateAsync(client, [Node("start", "manual"), Code("return []")], [Edge("start", "scan")]);
        var draft = new JsonObject { ["name"] = "Draft", ["nodes"] = new JsonArray(Node("start", "manual"), Code("return { alive: 3 }")), ["edges"] = new JsonArray(Edge("start", "scan")) };

        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/scan/test-draft", new JsonObject { ["workflow"] = draft }, _ct);

        test.StatusCode.Should().Be(HttpStatusCode.OK, await test.Content.ReadAsStringAsync(_ct));
        (await test.Content.ReadFromJsonAsync<JsonObject>(_ct))!["outputs"]!["main"]!["items"]![0]!["alive"]!.GetValue<int>().Should().Be(3);
        (await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/scan/test", new JsonArray(), _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact(DisplayName = "Draft test runs a step of a workflow that was never saved")]
    public async Task DraftTestRunsWithoutSavedWorkflow()
    {
        var client = await factory.CreateAdminClientAsync();
        var draft = new JsonObject
        {
            ["name"] = "Draft",
            ["nodes"] = new JsonArray(Node("start", "manual"), Node("split", "splitout", new JsonObject { ["Field"] = "monitors" })),
            ["edges"] = new JsonArray(Edge("start", "split"))
        };
        var rows = new JsonArray(new JsonObject { ["monitors"] = new JsonArray(new JsonObject { ["name"] = "blog" }, new JsonObject { ["name"] = "forgejo" }) });

        var test = await client.PostAsJsonAsync("/api/workflows/nodes/split/test-draft", new JsonObject { ["workflow"] = draft, ["rows"] = rows }, _ct);

        test.StatusCode.Should().Be(HttpStatusCode.OK, await test.Content.ReadAsStringAsync(_ct));
        (await test.Content.ReadFromJsonAsync<JsonObject>(_ct))!["outputs"]!["main"]!["items"]!.AsArray()
            .Select(i => i!["name"]!.GetValue<string>()).Should().Equal("blog", "forgejo");
    }

    [Fact(DisplayName = "Draft test does not send a stored secret to a changed target")]
    public async Task DraftTestKeepsStoredSecretsOnTheirTarget()
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        JsonObject Fetch(string url, string password) => Node("api", "fetch", new JsonObject
        {
            ["From"] = "Http",
            ["Settings"] = new JsonObject { ["url"] = url, ["authType"] = "Basic", ["username"] = "reef", ["password"] = password }
        });
        var id = await CreateAsync(client, [Node("start", "manual"), Fetch("http://127.0.0.1:1/orders", "hunter2")], [Edge("start", "api")]);
        var called = false;
        api.Respond = _ =>
        {
            called = true;
            return "[]";
        };

        var draft = new JsonObject { ["name"] = "Draft", ["nodes"] = new JsonArray(Node("start", "manual"), Fetch(api.BaseUrl + "orders", "[SECRET]")), ["edges"] = new JsonArray() };
        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/api/test-draft", new JsonObject { ["workflow"] = draft }, _ct);

        test.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await test.Content.ReadAsStringAsync(_ct)).Should().Contain("Enter this secret again");
        called.Should().BeFalse();
    }
}
