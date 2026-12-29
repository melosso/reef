using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class RequestValueSecretTests(ReefApiFactory factory)
{
    private const string Masked = "[SECRET]";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Row(string name, string value) => new() { ["name"] = name, ["value"] = value };

    private static JsonObject Settings(string url) => new()
    {
        ["url"] = url,
        ["headerList"] = new JsonArray(Row("X-Api-Key", "key-1"), Row("X-Tenant", "north")),
        ["query"] = new JsonArray(Row("sig", "s1"), Row("page", "p1")),
        ["headers"] = new JsonObject { ["X-Extra"] = "extra-1" }
    };

    private static JsonObject SettingsOf(JsonObject workflow) => workflow["nodes"]!.AsArray().Single(n => n!["id"]!.GetValue<string>() == "get")!["config"]!["Settings"]!.AsObject();

    private async Task<(HttpClient Client, string Id, JsonObject Workflow)> CreateAsync(string url)
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateChainAsync(client, Node("get", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = Settings(url) }));
        return (client, id, (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!);
    }

    private async Task<List<string>> GapsAsync(HttpClient client, JsonObject workflow, string? id = null)
    {
        var response = await client.PostAsJsonAsync(id is null ? "/api/workflows/check" : $"/api/workflows/{id}/check", workflow, _ct);
        response.EnsureSuccessStatusCode();
        return [.. (await response.Content.ReadFromJsonAsync<JsonArray>(_ct))!.Select(e => e!["field"]!.GetValue<string>())];
    }

    [Fact(DisplayName = "Saved header and query values stay with their name when rows are removed or moved")]
    public async Task ValuesFollowTheirName()
    {
        using var api = new MockHttpServer();
        var sent = "";
        api.Handle = (request, _) =>
        {
            sent = $"{request.Headers["X-Api-Key"]} {request.Headers["X-Tenant"]} {request.Headers["X-Extra"]} {request.Url!.Query}";
            return "[]";
        };
        var (client, id, workflow) = await CreateAsync(api.BaseUrl + "a");
        SettingsOf(workflow).ToJsonString().Should().NotContainAny("key-1", "north", "s1", "extra-1");

        var headers = SettingsOf(workflow)["headerList"]!.AsArray();
        var first = headers[0];
        headers.RemoveAt(0);
        headers.Add(first);
        SettingsOf(workflow)["query"]!.AsArray().RemoveAt(0);
        SettingsOf(workflow)["url"] = api.BaseUrl + "b";
        (await GapsAsync(client, workflow, id)).Should().BeEmpty();
        (await client.PutAsJsonAsync($"/api/workflows/{id}", workflow, _ct)).EnsureSuccessStatusCode();

        (await RunAsync(client, id))["status"]!.GetValue<string>().Should().Be("Success");
        sent.Should().Be("key-1 north extra-1 ?page=p1");
    }

    [Theory(DisplayName = "Saved header and query values are asked again when the host or the name changes")]
    [InlineData("host", "Settings.headers", "Settings.headerList", "Settings.query")]
    [InlineData("header", "Settings.headerList")]
    [InlineData("query", "Settings.query")]
    [InlineData("json", "Settings.headers")]
    public async Task ChangedTargetAsksAgain(string change, params string[] fields)
    {
        var (client, id, workflow) = await CreateAsync("https://api.example.com/orders");
        var settings = SettingsOf(workflow);
        if (change == "host") settings["url"] = "https://api.example.com.attacker.example/orders";
        else if (change == "header") settings["headerList"]![0]!["name"] = "X-Other";
        else if (change == "query") settings["query"]![0]!["name"] = "other";
        else settings["headers"] = new JsonObject { ["X-Other"] = Masked };

        (await GapsAsync(client, workflow, id)).Should().BeEquivalentTo(fields);
        var refused = await client.PutAsJsonAsync($"/api/workflows/{id}", workflow, _ct);

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]!.AsArray().Select(e => e!["field"]!.GetValue<string>()).Should().BeEquivalentTo(fields);
    }

    [Fact(DisplayName = "A workflow copied from another Reef asks for its header and query values")]
    public async Task CopiedWorkflowAsksForItsValues()
    {
        var (client, _, workflow) = await CreateAsync("https://api.example.com/orders");
        workflow["name"] = $"Copy {Guid.NewGuid():N}";

        (await GapsAsync(client, workflow)).Should().BeEquivalentTo("Settings.headers", "Settings.headerList", "Settings.query");
        (await client.PostAsJsonAsync("/api/workflows", workflow, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
