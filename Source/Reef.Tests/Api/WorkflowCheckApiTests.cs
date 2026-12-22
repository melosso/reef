using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowCheckApiTests(ReefApiFactory factory)
{
    private const string Foreign = "01J0000000000000000000000Z";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Workflow(params JsonNode[] nodes) =>
        new() { ["name"] = $"Check {Guid.NewGuid():N}", ["nodes"] = new JsonArray(nodes), ["edges"] = new JsonArray() };

    private static JsonObject Fetch(string token) => TestWorkflows.Node("api", "fetch", new JsonObject
    {
        ["From"] = "Http",
        ["Settings"] = new JsonObject { ["url"] = "https://api.example.com", ["authType"] = "Bearer", ["authToken"] = token }
    });

    private async Task<Dictionary<string, string>> CheckAsync(HttpClient client, JsonObject workflow, string? id = null)
    {
        var response = await client.PostAsJsonAsync(id is null ? "/api/workflows/check" : $"/api/workflows/{id}/check", workflow, _ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
        return (await response.Content.ReadFromJsonAsync<JsonArray>(_ct))!.ToDictionary(e => $"{e!["nodeId"]}.{e["field"]}", e => e!["message"]!.GetValue<string>());
    }

    [Fact(DisplayName = "Check lists what a workflow copied from another Reef still needs")]
    public async Task CopiedWorkflowListsEveryGap()
    {
        var client = await factory.CreateAdminClientAsync();
        var disabled = TestWorkflows.Node("off", "query");
        disabled["disabled"] = true;

        var issues = await CheckAsync(client, Workflow(
            TestWorkflows.Node("hook", "webhook"),
            TestWorkflows.Node("orders", "query", new JsonObject { ["ConnectionId"] = Foreign, ["Query"] = "SELECT 1" }),
            Fetch("[SECRET]"),
            TestWorkflows.Node("half", "if"),
            TestWorkflows.Node("mail", "email", new JsonObject { ["DestinationId"] = Foreign, ["TemplateId"] = Foreign, ["RecipientsFrom"] = "Fixed", ["Recipients"] = "a@example.com" }),
            disabled));

        issues.Keys.Should().BeEquivalentTo("hook.TokenHash", "orders.ConnectionId", "api.Settings.authToken", "half.Column", "half.Operator", "mail.DestinationId", "mail.TemplateId");
        issues["orders.ConnectionId"].Should().Contain("does not exist on this Reef");
        issues["api.Settings.authToken"].Should().Contain("enter it again");
    }

    [Fact]
    public async Task SavedWorkflowWithItsSecretIsReady()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await TestWorkflows.CreateChainAsync(client, Fetch("token"));
        var workflow = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;

        (await CheckAsync(client, workflow, id)).Should().BeEmpty();

        workflow["nodes"]![1]!["config"]!["Settings"]!["url"] = "https://other.example.com";
        (await CheckAsync(client, workflow, id)).Keys.Should().Equal("api.Settings.authToken");
        workflow["nodes"]![1]!["config"]!["Settings"]!["authToken"] = "";
        (await CheckAsync(client, workflow, id)).Values.Should().ContainSingle().Which.Should().EndWith("is empty");
    }

    [Fact]
    public async Task ConnectionThatIsTurnedOffIsReported()
    {
        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"Off {Guid.NewGuid():N}", type = "Sqlite", connectionString = "Data Source=:memory:", isActive = false, hash = "" }, _ct));

        var issues = await CheckAsync(client, Workflow(TestWorkflows.Node("start", "manual"), TestWorkflows.Node("orders", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT 1" })));

        issues.Should().ContainKey("orders.ConnectionId").WhoseValue.Should().EndWith("is turned off");
    }
}
