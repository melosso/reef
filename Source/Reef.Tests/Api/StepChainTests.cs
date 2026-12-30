using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

// Tests one step of an unsaved workflow, so Reef runs the steps before it first
[Collection(ApiCollection.Name)]
public class StepChainTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Fetch(string id, string url, string method = "GET") =>
        Node(id, "fetch", new JsonObject { ["From"] = "Http", ["Method"] = method, ["Settings"] = new JsonObject { ["url"] = url } });

    private static JsonObject Set(string id, string value) =>
        Node(id, "set", new JsonObject { ["Fields"] = new JsonArray(new JsonObject { ["name"] = id, ["value"] = value }), ["KeepOtherColumns"] = true });

    private static JsonObject Rows(params string[] names) => new() { ["main"] = new JsonArray([.. names.Select(n => new JsonObject { ["name"] = n })]) };

    private async Task<(HttpStatusCode Status, JsonObject Body)> TestAsync(string step, JsonArray nodes, JsonArray edges, JsonObject? results = null, params string[] changed)
    {
        var client = await factory.CreateAdminClientAsync();
        var response = await client.PostAsJsonAsync($"/api/workflows/nodes/{step}/test-draft", new JsonObject
        {
            ["workflow"] = new JsonObject { ["name"] = "Draft", ["nodes"] = nodes, ["edges"] = edges },
            ["rows"] = new JsonArray(),
            ["results"] = results ?? new JsonObject(),
            ["changed"] = new JsonArray([.. changed.Select(c => (JsonNode)c)])
        }, _ct);
        return (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!);
    }

    private static IEnumerable<string> Column(JsonNode result, string column) =>
        result["outputs"]!["main"]!["items"]!.AsArray().Select(i => i![column]!.ToString());

    private static MockHttpServer Monitors() => new() { ContentType = "application/json", Respond = _ => """{"monitors":[{"name":"blog"},{"name":"forgejo"}]}""" };

    [Fact(DisplayName = "Steps without a result run first and their rows return too")]
    public async Task RunsMissingSteps()
    {
        using var api = Monitors();
        var (status, body) = await TestAsync("last",
            [Node("start", "manual"), Fetch("api", api.BaseUrl), Node("split", "splitout", new JsonObject { ["Field"] = "monitors" }), Set("last", "{{ json.name }} of {{ node.split.first.name }}")],
            [Edge("start", "api"), Edge("api", "split"), Edge("split", "last")]);

        status.Should().Be(HttpStatusCode.OK, body.ToJsonString());
        Column(body, "last").Should().Equal("blog of blog", "forgejo of blog");
        body["steps"]!.AsObject().Select(s => s.Key).Should().Equal("api", "split");
        Column(body["steps"]!["split"]!, "name").Should().Equal("blog", "forgejo");
    }

    [Fact(DisplayName = "Known results are used until a step before them changes")]
    public async Task ReusesResults()
    {
        using var api = Monitors();
        JsonArray Nodes() => [Node("start", "manual"), Fetch("api", api.BaseUrl), Node("split", "splitout", new JsonObject { ["Field"] = "monitors" }), Set("last", "x")];
        JsonArray Edges() => [Edge("start", "api"), Edge("api", "split"), Edge("split", "last")];
        JsonObject Known() => new() { ["api"] = Rows("old"), ["split"] = Rows("old") };

        var (_, reused) = await TestAsync("last", Nodes(), Edges(), Known());
        Column(reused, "name").Should().Equal("old");
        reused["steps"]!.AsObject().Count.Should().Be(0);
        api.RequestCount.Should().Be(0);

        var (_, changed) = await TestAsync("last", Nodes(), Edges(), Known(), "api");
        Column(changed, "name").Should().Equal("blog", "forgejo");
        changed["steps"]!.AsObject().Count.Should().Be(2);
        api.RequestCount.Should().Be(1);
    }

    [Fact(DisplayName = "Both inputs of a Merge step are filled")]
    public async Task FillsMergeInputs()
    {
        using var api = Monitors();
        var (status, body) = await TestAsync("merge",
            [Node("start", "manual"), Fetch("api", api.BaseUrl), Node("split", "splitout", new JsonObject { ["Field"] = "monitors" }), Node("known", "query"), Node("merge", "merge", new JsonObject { ["Mode"] = "append" })],
            [Edge("start", "api"), Edge("api", "split"), Edge("start", "known"), Edge("known", "merge", toPort: "input1"), Edge("split", "merge", toPort: "input2")],
            new JsonObject { ["known"] = Rows("first") });

        status.Should().Be(HttpStatusCode.OK, body.ToJsonString());
        Column(body, "name").Should().Equal("first", "blog", "forgejo");
    }

    [Theory(DisplayName = "An earlier step that can change data never runs for a test")]
    [InlineData("POST")]
    [InlineData("DELETE")]
    public async Task RefusesChangingSteps(string method)
    {
        using var api = Monitors();
        JsonArray Nodes() => [Node("start", "manual"), Fetch("send", api.BaseUrl, method), Set("last", "x")];
        JsonArray Edges() => [Edge("start", "send"), Edge("send", "last")];

        var (status, body) = await TestAsync("last", Nodes(), Edges());
        status.Should().Be(HttpStatusCode.BadRequest);
        body["message"]!.GetValue<string>().Should().Contain("can change data and has no result to reuse");

        var (_, reused) = await TestAsync("last", Nodes(), Edges(), new JsonObject { ["send"] = Rows("sent") }, "send");
        Column(reused, "name").Should().Equal("sent");
        reused["warning"]!.GetValue<string>().Should().Contain("Used the earlier result of Fetch");
        api.RequestCount.Should().Be(0);
    }

    [Fact(DisplayName = "A step in a loop uses known rows and does not repeat the loop")]
    public async Task KeepsLoopResults()
    {
        JsonArray Nodes() => [Node("start", "manual"), Node("loop", "loop", new JsonObject { ["BatchSize"] = 1 }), Set("first", "x"), Set("second", "y")];
        JsonArray Edges() => [Edge("start", "loop"), Edge("loop", "first", "loop"), Edge("first", "second"), Edge("second", "loop")];

        var (_, known) = await TestAsync("second", Nodes(), Edges(), new JsonObject { ["first"] = Rows("one") }, "first");
        Column(known, "second").Should().Equal("y");

        var (status, body) = await TestAsync("second", Nodes(), Edges());
        status.Should().Be(HttpStatusCode.BadRequest);
        body["message"]!.GetValue<string>().Should().Contain("is part of a loop");
    }

    [Fact(DisplayName = "A disabled step passes its rows on and an earlier failure names the step")]
    public async Task PassesDisabledSteps()
    {
        var off = Fetch("off", "http://127.0.0.1:1/", "DELETE");
        off["disabled"] = true;
        var (_, passed) = await TestAsync("last",
            [Node("start", "manual"), Node("known", "query"), off, Set("last", "x")],
            [Edge("start", "known"), Edge("known", "off"), Edge("off", "last")], new JsonObject { ["known"] = Rows("kept") });
        Column(passed, "name").Should().Equal("kept");

        var (status, body) = await TestAsync("last", [Node("start", "manual"), Fetch("api", "http://127.0.0.1:1/"), Set("last", "x")], [Edge("start", "api"), Edge("api", "last")]);
        status.Should().Be(HttpStatusCode.BadRequest);
        body["message"]!.GetValue<string>().Should().StartWith("Fetch: ");
    }
}
