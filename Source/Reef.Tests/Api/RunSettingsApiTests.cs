using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class RunSettingsApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true, "Success", 3)]
    [InlineData(false, "Failed", 1)]
    public async Task RetryRunsAFailedStepAgain(bool retry, string status, int calls)
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        api.Handle = (_, response) =>
        {
            response.StatusCode = api.RequestCount < 3 ? 400 : 200;
            return "[{\"id\":1}]";
        };

        var run = await RunAsync(client, await CreateChainAsync(client, Fetch(api, ("RetryOnFail", retry), ("MaxTries", 3), ("RetryWaitMs", 0))));

        run["status"]!.GetValue<string>().Should().Be(status, run.ToJsonString());
        api.RequestCount.Should().Be(calls);
    }

    [Fact]
    public async Task ExecuteOnceUsesOnlyTheFirstRow()
    {
        var client = await factory.CreateAdminClientAsync();
        using var rows = new MockHttpServer();
        rows.SetResponse(200, "[{\"id\":1},{\"id\":2},{\"id\":3}]");
        using var api = new MockHttpServer();
        api.SetResponse(200, "[{\"ok\":true}]");
        var each = Fetch(api, ("RunPerRow", true), ("ExecuteOnce", true));
        each["id"] = "each";

        var run = await RunAsync(client, await CreateChainAsync(client, Fetch(rows), each));

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        api.RequestCount.Should().Be(1);
    }

    [Theory]
    [InlineData(true, "Success")]
    [InlineData(false, "Skipped")]
    public async Task AlwaysOutputKeepsTheNextStepRunning(bool always, string next)
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        api.SetResponse(200, "[]");

        var run = await RunAsync(client, await CreateChainAsync(client, Fetch(api),
            Node("read", "parse", new JsonObject { ["Format"] = "JSON", ["AlwaysOutput"] = always }),
            Node("next", "switch", new JsonObject { ["Column"] = "id", ["Cases"] = new JsonArray(new JsonObject { ["Value"] = "1" }) })));

        NodeRun(run, "next")!["status"]!.GetValue<string>().Should().Be(next, run.ToJsonString());
    }

    [Fact(DisplayName = "Approval that fails goes to the error output and never to approved")]
    public async Task FailedApprovalGoesToErrorOutput()
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        api.SetResponse(200, "[{\"id\":1}]");
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Test {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(Node("start", "manual"), Fetch(api),
                Node("ask", "approval", new JsonObject { ["ApproverRoles"] = new JsonObject { ["not"] = "a list" }, ["OnError"] = "ErrorOutput" }),
                Node("yes", "wait", new JsonObject { ["Amount"] = 1, ["Unit"] = "Seconds" }),
                Node("failed", "wait", new JsonObject { ["Amount"] = 1, ["Unit"] = "Seconds" })),
            ["edges"] = new JsonArray(Edge("start", "fetch"), Edge("fetch", "ask"), Edge("ask", "yes", "approved"), Edge("ask", "failed", "error"))
        }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));

        var run = await RunAsync(client, (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>());

        NodeRun(run, "yes")!["status"]!.GetValue<string>().Should().Be("Skipped", run.ToJsonString());
        NodeRun(run, "failed")!["status"]!.GetValue<string>().Should().Be("Success");
    }

    [Fact]
    public async Task StepsOfferSafeRunSettings()
    {
        var client = await factory.CreateAdminClientAsync();

        var catalog = await client.GetFromJsonAsync<JsonObject>("/api/workflows/catalog", _ct);

        var nodes = catalog!["nodes"]!.AsArray().ToDictionary(n => n!["type"]!.GetValue<string>(), n => n!);
        List<string> Keys(string type) => [.. nodes[type]["fields"]!.AsArray().Where(f => f!["runSetting"]!.GetValue<bool>()).Select(f => f!["key"]!.GetValue<string>())];
        List<string> Choices(string type) => [.. nodes[type]["fields"]!.AsArray().Single(f => f!["key"]!.GetValue<string>() == "OnError")!["options"]!.AsArray().Select(o => o!["value"]!.GetValue<string>())];
        foreach (var (type, node) in nodes.Where(n => n.Value["group"]!.GetValue<string>() != "Triggers" && n.Key is not ("loop" or "approval")))
            Keys(type).Should().Contain(["AlwaysOutput", "RetryOnFail", "OnError"], type);
        Keys("manual").Should().BeEmpty();
        Keys("loop").Should().BeEmpty();
        Keys("approval").Should().Equal("OnError");
        Keys("deltasync").Should().NotContain("ExecuteOnce", "one row would mark every other row as deleted");
        Choices("mapping").Should().Contain("Continue");
        foreach (var branching in new[] { "if", "switch", "approval" })
            Choices(branching).Should().NotContain("Continue", branching);
    }

    [Fact(DisplayName = "Saved step keeps its note and refuses too many tries")]
    public async Task StepNoteAndTriesLimit()
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        var step = Fetch(api);
        step["note"] = "Ask the shop {{ first";
        step["showNote"] = true;
        var id = await CreateChainAsync(client, step);

        var saved = await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct);
        var node = saved!["nodes"]!.AsArray().Single(n => n!["id"]!.GetValue<string>() == "fetch")!;
        node["note"]!.GetValue<string>().Should().Be("Ask the shop {{ first");
        node["showNote"]!.GetValue<bool>().Should().BeTrue();

        node["config"]!["RetryOnFail"] = true;
        node["config"]!["MaxTries"] = 500;
        var refused = await client.PutAsJsonAsync($"/api/workflows/{id}", saved, _ct);
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync(_ct)).Should().Contain("Maximum attempts");
    }

    private static JsonObject Fetch(MockHttpServer api, params (string Key, JsonNode? Value)[] settings)
    {
        var config = new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl } };
        foreach (var (key, value) in settings)
            config[key] = value;
        return Node("fetch", "fetch", config);
    }
}
