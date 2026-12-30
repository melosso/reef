using System.Diagnostics;
using System.Net;
using Dapper;
using Microsoft.Data.Sqlite;
using Reef.Core.Workflows.Engine;
using Reef.Core.Workflows.Engine.Executors;
using Reef.Core.Workflows.Exceptions;
using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class CodeStepApiTests(ReefApiFactory factory)
{
    private const string Orders = "return [{ id: 1, price: 5 }, { id: 2, price: 20 }, { id: 3, price: 15 }]";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory(DisplayName = "Code returns rows as items, plain objects or one object")]
    [InlineData("return items.filter(i => i.json.price > 10)", "[2,3]")]
    [InlineData("const items = $input.all();\nreturn items.map(i => ({ json: { id: i.json.id * 10 } }))", "[10,20,30]")]
    [InlineData("return [{ id: $json.id }, { id: $input.last().json.id }, { id: $input.item.json.id }]", "[1,3,1]")]
    [InlineData("console.log(items); return { id: items.length }", "[3]")]
    [InlineData("return null", "[]")]
    [InlineData("return items.map(i => i.json).reverse()", "[3,2,1]")]
    public async Task ReturnsRows(string code, string ids) => Ids(await RunAsync(Code("made", Orders), Code("code", code))).Should().Be(ids);

    [Fact(DisplayName = "Code runs once per row and later steps read the source row")]
    public async Task RunsPerRow()
    {
        var run = await RunAsync(Code("made", Orders), Code("code", "return { id: $json.price }", ("RunPerRow", true)), Found("{{ node.made.item.id }}"));

        Ids(run).Should().Be("[5,20,15]");
        Rows(run, "read").Select(r => r!["found"]!.ToString()).Should().Equal("1", "2", "3");
    }

    [Fact(DisplayName = "Filtered and sorted items keep their source row")]
    public async Task KeepsTheSourceRow()
    {
        var run = await RunAsync(Code("made", Orders), Code("code", "return items.filter(i => i.json.id > 1).reverse()"), Found("{{ node.made.item.price }}"));

        Rows(run, "read").Select(r => r!["found"]!.ToString()).Should().Equal("15", "20");
    }

    [Fact(DisplayName = "Numbers without an exact JavaScript value become text with every digit")]
    public async Task KeepsLargeNumbers()
    {
        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new
        {
            name = $"Code {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={Path.Combine(factory.DataFolder, "code.db")}", isActive = true, hash = ""
        }, _ct));

        var run = await RunAsync(Node("made", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT 9007199254740993 AS big, 9007199254740991 AS safe, 0.1 AS small, NULL AS none" }),
            Code("code", "return items"));

        Rows(run, "code").Single()!.ToJsonString().Should().Be("""{"big":"9007199254740993","safe":9007199254740991,"small":0.1,"none":null}""");
    }

    [Theory(DisplayName = "Code has no access to files, processes, the network, .NET or environment variables")]
    [InlineData("require")]
    [InlineData("process")]
    [InlineData("fetch")]
    [InlineData("XMLHttpRequest")]
    [InlineData("System")]
    [InlineData("importNamespace")]
    [InlineData("clrHelper")]
    public async Task HasNoHostAccess(string name) =>
        Rows(await RunAsync(Code("code", $"return {{ id: typeof {name} }}")), "code").Single()!["id"]!.ToString().Should().Be("undefined");

    [Theory(DisplayName = "Code errors contain the problem and the line number")]
    [InlineData("const a = 1;\nreturn a.b.c", "[line 2]")]
    [InlineData("\nthrow new Error('no stock')", "no stock [line 2]")]
    [InlineData("return [\n  1 +", "[line ")]
    [InlineData("return eval('1')", "[line 1]")]
    [InlineData("return new Function('return 1')()", "[line 1]")]
    [InlineData("const f = () => f() + 1; return f()", "call stack")]
    [InlineData("return 5", "The code must return a list of objects, one per row")]
    [InlineData("const a = 1", "The code must return a list of objects, one per row")]
    [InlineData("return [1, 2]", "The code must return a list of objects, one per row")]
    [InlineData("return (async () => [])()", "The code must return a list of objects, one per row")]
    [InlineData("return [{ json: { id: 1 }, extra: 2 }]", "Row 1 has the property 'extra' outside 'json'. Add it to 'json'")]
    [InlineData("return [{ json: { id: 1 } }, { id: 2 }]", "Row 2 has no 'json' object")]
    [InlineData("return { id: 1n }", "BigInt")]
    [InlineData("const a = {}; a.a = a; return a", "Cyclic reference")]
    [InlineData("let a = []; for (let i = 0; i < 5000; i++) a = [a]; return { a }", "maximum nesting depth")]
    [InlineData("const a = []; while (true) a.push('x'.repeat(1000) + a.length)", "Memory limit of")]
    [InlineData("return new Array(4000000000).fill(0)", "512 MB")]
    public async Task NamesTheProblem(string code, string message)
    {
        var run = await RunAsync(Code("code", code));

        run["status"]!.GetValue<string>().Should().Be("Failed");
        NodeRun(run, "code")!["errorMessage"]!.GetValue<string>().Should().NotBeEmpty().And.Contain(message);
    }

    [Theory(DisplayName = "Code stops at the time limit")]
    [InlineData("while (true) {}")]
    [InlineData("return { id: /^(a+)+$/.test('a'.repeat(40) + 'b') }")]
    [InlineData("return { a: Array.from({ length: 1e9 }, () => 0).sort() }")]
    public async Task StopsAtTheTimeLimit(string code)
    {
        var clock = Stopwatch.StartNew();
        var run = await RunAsync(Code("code", code, ("TimeoutSeconds", 1)));

        run["status"]!.GetValue<string>().Should().Be("Failed");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
    }

    [Fact(DisplayName = "Code changes 100,000 rows within the memory limit")]
    public async Task ChangesManyRows()
    {
        var run = await RunAsync(Code("made", "return Array.from({ length: 100000 }, (_, id) => ({ id, name: `Customer ${id}`, city: 'Assen', price: id / 100, active: true }))"),
            Code("code", "return items.map(i => ({ json: { ...i.json, total: i.json.price * 2 } })).sort((a, b) => b.json.id - a.json.id).slice(0, 1)"));

        Ids(run).Should().Be("[99999]");
    }

    [Fact(DisplayName = "Each run has its own JavaScript built-ins")]
    public async Task RunsAreSeparate()
    {
        var run = await RunAsync(Code("first", "Array.prototype.map = () => []; Object.prototype.leak = 1; globalThis.leak = 1; return { id: 1 }"),
            Code("code", "return { id: typeof leak, size: [1].map(x => x).length }"));

        Rows(run, "code").Single()!.ToJsonString().Should().Be("""{"id":"undefined","size":1}""");
    }

    [Fact]
    public void Run_LoopReleasesMemory_IsNotStopped()
    {
        var rows = CodeSandbox.Run("let n = 0; for (let i = 0; i < 5000000; i++) n += `${i}`.length; return { n }", [], 60, _ct);
        rows.Should().ContainSingle();
    }

    [Theory(DisplayName = "Code cannot block the thread")]
    [InlineData("Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0); return { a: 1 }")]
    [InlineData("Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 5000); return { a: 1 }")]
    [InlineData("return Atomics.waitAsync(new Int32Array(new SharedArrayBuffer(4)), 0, 0).value")]
    public async Task CodeCannotBlockTheThread(string code)
    {
        var run = Task.Run(() => CodeSandbox.Run(code, [], 2, _ct), _ct);
        (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10), _ct))).Should().Be(run);
        await FluentActions.Awaiting(() => run).Should().ThrowAsync<NodeExecutionException>();
    }

    [Theory]
    [InlineData(250, true)]
    [InlineData(251, false)]
    public void Run_NestedRow_FollowsTheNestingLimit(int depth, bool accepted)
    {
        var run = () => CodeSandbox.Run($"let a = 1; for (let i = 0; i < {depth}; i++) a = {{ a }}; return a", [], 30, _ct);
        if (accepted) run.Should().NotThrow();
        else run.Should().Throw<NodeExecutionException>().WithMessage("*250 levels");
    }

    [Theory]
    [InlineData(512L << 20, 1)]
    [InlineData(1536L << 20, 1)]
    [InlineData(4096L << 20, 2)]
    [InlineData(64L << 30, 4)]
    public void Slots_Memory_LimitsRunningSteps(long memory, int expected) => CodeNodeExecutor.Slots(memory).Should().Be(expected);

    [Fact(DisplayName = "A stored command with an unknown value fails in a run")]
    public async Task StoredUnknownCommandFails()
    {
        var client = await factory.CreateAdminClientAsync();
        var connectionId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"Command {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={Path.Combine(factory.DataFolder, "command.db")}", isActive = true, hash = "" }, _ct));
        var id = await CreateChainAsync(client, Node("step", "command", new JsonObject { ["Runs"] = "Query", ["ConnectionId"] = connectionId, ["Command"] = "SELECT 1" }));
        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");
        (await db.ExecuteAsync("UPDATE Workflows SET DocumentJson = REPLACE(DocumentJson, '\"Runs\":\"Query\"', '\"Runs\":\"Other\"') WHERE Ulid = @id", new { id })).Should().Be(1);

        var run = await TestWorkflows.RunAsync(client, id);

        run["errorMessage"]!.GetValue<string>().Should().Contain("Runs has an unknown value");
    }

    [Fact(DisplayName = "A command with an unknown value is invalid")]
    public async Task UnknownCommandIsInvalid()
    {
        var client = await factory.CreateAdminClientAsync();
        var step = Node("step", "command", new JsonObject { ["Runs"] = "Other", ["ConnectionId"] = 1, ["Command"] = "SELECT 1" });

        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Invalid {Guid.NewGuid():N}", ["nodes"] = new JsonArray(Node("start", "manual"), step), ["edges"] = new JsonArray(Edge("start", "step"))
        }, _ct);

        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await created.Content.ReadAsStringAsync(_ct)).Should().Contain("Runs has an unknown value");
    }

    private static JsonObject Code(string id, string code, params (string Key, JsonNode Value)[] settings)
    {
        var node = Node(id, "code", new JsonObject { ["Code"] = code });
        foreach (var (key, value) in settings)
            node["config"]![key] = value;
        return node;
    }

    private static JsonObject Found(string value) => Node("read", "set", new JsonObject { ["Fields"] = new JsonArray(new JsonObject { ["name"] = "found", ["value"] = value }) });

    private static JsonArray Rows(JsonObject run, string node)
    {
        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        return JsonNode.Parse(NodeRun(run, node)!["outputSampleJson"]!.GetValue<string>())!["main"]!["items"]!.AsArray();
    }

    private static string Ids(JsonObject run) => $"[{string.Join(",", Rows(run, "code").Select(r => r!["id"]!.ToJsonString()))}]";

    private async Task<JsonObject> RunAsync(params JsonObject[] steps)
    {
        var client = await factory.CreateAdminClientAsync();
        return await TestWorkflows.RunAsync(client, await CreateChainAsync(client, steps));
    }
}
