using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

// Set and seeding: Always_output_data.json. Sort: multi-branch-data-transform.json
[Collection(ApiCollection.Name)]
public class N8nParityTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Script(string script, bool returnRows = true) =>
        Node("rows", "command", new JsonObject { ["Runs"] = "Script", ["Interpreter"] = "node", ["Script"] = script, ["ReturnRows"] = returnRows });

    private static JsonObject Set(string id, bool keep, params (string Name, string Value)[] fields) => Node(id, "set", new JsonObject
    {
        ["Fields"] = new JsonArray([.. fields.Select(f => new JsonObject { ["name"] = f.Name, ["value"] = f.Value })]), ["KeepOtherColumns"] = keep
    });

    private static JsonArray Rows(JsonObject run, string node)
    {
        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        return JsonNode.Parse(NodeRun(run, node)!["outputSampleJson"]!.GetValue<string>())!["main"]!["items"]!.AsArray();
    }

    private static string Product(int id, string name, object price) => JsonSerializer.Serialize(new { id, name, price });

    [Fact(DisplayName = "Set fields calculates a typed value for each row")]
    public async Task SetCalculatesEachRow()
    {
        var client = await factory.CreateAdminClientAsync();
        var seed = Node("start", "manual", new JsonObject { ["AlwaysOutput"] = true });
        var id = await CreateChainAsync(client, seed, false,
        [
            Set("seed", false, ("price", "{{ 4 }}"), ("name", "Bolt")),
            Set("total", true, ("total", "{{ json.price * 3 }}"), ("label", "{{ json.name }} {{ item_index }}"), ("first", "{{ node.seed.first.price }}")),
            Set("small", false, ("total", "{{ json.total }}"))
        ]);

        var run = await RunAsync(client, id);
        Rows(run, "total").Should().ContainSingle().Which!.ToJsonString().Should().Be("""{"price":4,"name":"Bolt","total":12,"label":"Bolt 0","first":4}""");
        Rows(run, "small").Should().ContainSingle().Which!.ToJsonString().Should().Be("""{"total":12}""");
    }

    [Fact(DisplayName = "Sort orders numbers by value and keeps equal rows in order")]
    public async Task SortOrdersRows()
    {
        var client = await factory.CreateAdminClientAsync();
        var rows = $"[{Product(1, "b", 9)},{Product(2, "a", 10)},{Product(3, "a", 9)},{Product(4, "b", 10)}]";
        var id = await CreateChainAsync(client, Script($"console.log('{rows}')"), Node("sorted", "sort", new JsonObject
        {
            ["Columns"] = new JsonArray(new JsonObject { ["column"] = "price", ["descending"] = true }, new JsonObject { ["column"] = "name" })
        }), Node("byPrice", "sort", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["column"] = "price" }) }));

        var run = await RunAsync(client, id);
        Rows(run, "sorted").Select(r => r!["id"]!.GetValue<int>()).Should().Equal(2, 4, 3, 1);
        Rows(run, "byPrice").Select(r => r!["id"]!.GetValue<int>()).Should().Equal(3, 1, 2, 4);
    }

    [Fact(DisplayName = "Sort puts empty values first, then numbers, then text")]
    public async Task SortOrdersMixedValues()
    {
        var client = await factory.CreateAdminClientAsync();
        const string script = "console.log(JSON.stringify(['1a', 10, 'b', 9, null, '9', '1a', 10].map(code => ({ code }))))";
        var id = await CreateChainAsync(client, Script(script), Node("sorted", "sort", new JsonObject { ["Columns"] = new JsonArray(new JsonObject { ["column"] = "code" }) }));

        Rows(await RunAsync(client, id), "sorted").Select(r => r!["code"]?.ToString()).Should().Equal(null, "9", "9", "10", "10", "1a", "1a", "b");
    }

    [Fact(DisplayName = "A script that prints text fails the step with the line to check")]
    public async Task ScriptOutputMustBeJson()
    {
        var client = await factory.CreateAdminClientAsync();
        var run = await RunAsync(client, await CreateChainAsync(client, Script("console.log('done')")));

        run["status"]!.GetValue<string>().Should().Be("Failed");
        NodeRun(run, "rows")!["errorMessage"]!.GetValue<string>().Should().Be("The script did not print valid JSON. Check line 1 of its output");
        Rows(await RunAsync(client, await CreateChainAsync(client, Set("seed", false, ("id", "{{ 1 }}")), Script("console.log('done')", false))), "rows").Should().BeEmpty("the trigger passes no rows");
    }
}
