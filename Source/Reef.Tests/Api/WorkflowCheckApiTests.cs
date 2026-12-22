using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;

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

    private async Task ExecuteAsync(string sql, object args)
    {
        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");
        (await db.ExecuteAsync(sql, args)).Should().Be(1);
    }

    [Theory(DisplayName = "Check reports stored credentials that cannot be read")]
    [InlineData("PWENC:broken")]
    [InlineData("no settings")]
    public async Task UnreadableCredentials(string stored)
    {
        var client = await factory.CreateAdminClientAsync();
        var connection = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"Broken {Guid.NewGuid():N}", type = "Sqlite", connectionString = "Data Source=:memory:", isActive = true, hash = "" }, _ct));
        var destination = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/destinations",
            new { name = $"Broken {Guid.NewGuid():N}", type = "Email", configurationJson = """{"EmailProvider":"Resend","ResendApiKey":"k"}""", isActive = true }, _ct));
        var workflow = Workflow(TestWorkflows.Node("start", "manual"),
            TestWorkflows.Node("orders", "query", new JsonObject { ["ConnectionId"] = connection, ["Query"] = "SELECT 1" }),
            TestWorkflows.Node("mail", "email", new JsonObject { ["DestinationId"] = destination }));
        (await CheckAsync(client, workflow)).Should().NotContainKeys("orders.ConnectionId", "mail.DestinationId");

        await ExecuteAsync("UPDATE Connections SET ConnectionString = @stored WHERE Ulid = @connection", new { stored, connection });
        await ExecuteAsync("UPDATE Destinations SET ConfigurationJson = @stored WHERE Ulid = @destination", new { stored, destination });
        var issues = await CheckAsync(client, workflow);

        issues.Should().ContainKey("orders.ConnectionId").WhoseValue.Should().EndWith("cannot be read, enter its credentials again");
        issues.Should().ContainKey("mail.DestinationId").WhoseValue.Should().EndWith("cannot be read, enter its credentials again");
    }

    [Fact(DisplayName = "Check reports a saved connection whose last test failed, not a failed test of unsaved changes")]
    public async Task FailedConnectionTest()
    {
        var client = await factory.CreateAdminClientAsync();
        var missing = $"Data Source={Path.Combine(factory.DataFolder, Guid.NewGuid().ToString("N"), "none.db")}";
        var body = new { name = $"Down {Guid.NewGuid():N}", type = "Sqlite", connectionString = "Data Source=:memory:", isActive = true, hash = "" };
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", body, _ct));
        var workflow = Workflow(TestWorkflows.Node("start", "manual"), TestWorkflows.Node("orders", "query", new JsonObject { ["ConnectionId"] = id, ["Query"] = "SELECT 1" }));

        await client.PostAsJsonAsync("/api/connections/test", new { type = "Sqlite", connectionString = missing, connectionId = id }, _ct);
        (await CheckAsync(client, workflow)).Should().NotContainKey("orders.ConnectionId");

        (await client.PutAsJsonAsync($"/api/connections/{id}", body with { connectionString = missing }, _ct)).EnsureSuccessStatusCode();
        (await CheckAsync(client, workflow)).Should().NotContainKey("orders.ConnectionId");
        await client.PostAsJsonAsync("/api/connections/test", new { type = "Sqlite", connectionString = "", connectionId = id }, _ct);
        (await CheckAsync(client, workflow)).Should().ContainKey("orders.ConnectionId").WhoseValue.Should().EndWith("failed its last test");
    }
}
