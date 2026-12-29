using System.Net;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;
using Reef.Core.Workflows.Triggers;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowTriggerApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Node(string id, string type, JsonObject? config = null) =>
        new() { ["id"] = id, ["type"] = type, ["x"] = 0, ["y"] = 0, ["config"] = config ?? new JsonObject() };

    private async Task<string> CreateAsync(HttpClient client, bool active, JsonArray nodes, JsonArray? edges = null)
    {
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Trigger {Guid.NewGuid():N}",
            ["active"] = active,
            ["nodes"] = nodes,
            ["edges"] = edges ?? []
        }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        return (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private async Task<JsonArray> ExecutionsAsync(HttpClient client, string id) =>
        (await client.GetFromJsonAsync<JsonArray>($"/api/workflows/{id}/executions", _ct))!;

    private async Task RunDueAsync(DateTime now)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<WorkflowScheduler>().RunDueAsync(now, _ct);
    }

    [Fact]
    public async Task ScheduleTriggerRunsActiveWorkflowsWhenDue()
    {
        var client = await factory.CreateAdminClientAsync();
        JsonArray Nodes() => [Node("tick", "schedule", new JsonObject { ["Repeat"] = "Interval", ["EveryMinutes"] = 5 })];
        var active = await CreateAsync(client, true, Nodes());
        var inactive = await CreateAsync(client, false, Nodes());

        await RunDueAsync(DateTime.UtcNow.AddMinutes(1));
        (await ExecutionsAsync(client, active)).Should().BeEmpty();

        await RunDueAsync(DateTime.UtcNow.AddMinutes(6));
        var runs = await ExecutionsAsync(client, active);
        runs.Should().ContainSingle().Which!["triggerNodeId"]!.GetValue<string>().Should().Be("tick");
        (await ExecutionsAsync(client, inactive)).Should().BeEmpty();

        await RunDueAsync(DateTime.UtcNow.AddMinutes(1));
        (await ExecutionsAsync(client, active)).Should().ContainSingle();
    }

    [Fact]
    public async Task ScheduledWorkflowCanBeRunByHand()
    {
        var client = await factory.CreateAdminClientAsync();
        var schedule = new JsonObject { ["Repeat"] = "Interval", ["EveryMinutes"] = 5 };
        var scheduled = await CreateAsync(client, false, [Node("tick", "schedule", schedule)]);
        var both = await CreateAsync(client, false, [Node("tick", "schedule", schedule.DeepClone().AsObject()), Node("start", "manual")]);
        var webhook = await CreateAsync(client, false, [Node("hook", "webhook")]);

        (await TestWorkflows.RunAsync(client, scheduled))["triggerNodeId"]!.GetValue<string>().Should().Be("tick");
        (await TestWorkflows.RunAsync(client, both))["triggerNodeId"]!.GetValue<string>().Should().Be("start");
        (await client.PostAsync($"/api/workflows/{webhook}/run", null, _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task InvalidCronIsRejected()
    {
        var client = await factory.CreateAdminClientAsync();
        var response = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Cron {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(Node("tick", "schedule", new JsonObject { ["Repeat"] = "Cron", ["Cron"] = "every day" })),
            ["edges"] = new JsonArray()
        }, _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("Cron");
    }

    [Fact(DisplayName = "Disabled webhook trigger rejects calls and keeps its URL")]
    public async Task DisabledWebhookRejectsCalls()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, true, [Node("hook", "webhook")]);
        var created = await client.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct);
        var url = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>();
        var anonymous = factory.CreateClient();
        async Task SwitchAsync(bool disabled)
        {
            var workflow = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;
            workflow["nodes"]![0]!["disabled"] = disabled;
            (await client.PutAsJsonAsync($"/api/workflows/{id}", workflow, _ct)).EnsureSuccessStatusCode();
        }

        await SwitchAsync(true);
        (await anonymous.PostAsync(url, null, _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await SwitchAsync(false);
        (await anonymous.PostAsync(url, null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact(DisplayName = "Webhook trigger runs the workflow with the request body as items")]
    public async Task WebhookBodyBecomesItems()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, true, [Node("hook", "webhook")]);
        var created = await client.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync(_ct));
        var url = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>();
        var anonymous = factory.CreateClient();

        var response = await anonymous.PostAsJsonAsync(url, new JsonArray(new JsonObject { ["id"] = 1 }, new JsonObject { ["id"] = 2 }), _ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
        var runId = (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["executionId"]!.GetValue<string>();
        var run = (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{runId}", _ct))!;
        run["triggerNodeId"]!.GetValue<string>().Should().Be("hook");
        run["nodes"]![0]!["rowCount"]!.GetValue<int>().Should().Be(2);
        (await anonymous.PostAsync("/webhooks/workflows/reef_wh_" + new string('a', 43), null, _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task FailedWebhookRunHidesTheErrorFromTheCaller()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, true, [Node("hook", "webhook"), Node("get", "fetch", new JsonObject { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = "http://127.0.0.1:1/secret-host" } })], new JsonArray(new JsonObject { ["from"] = "hook", ["to"] = "get" }));
        var created = await client.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct);
        var url = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>();

        var run = (await (await factory.CreateClient().PostAsJsonAsync(url, new { id = 1 }, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct))!;

        run["status"]!.GetValue<string>().Should().Be("Failed");
        run["error"]!.GetValue<string>().Should().Be("The run failed");
    }

    [Fact]
    public async Task OversizedWebhookBodyIsRefused()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, true, [Node("hook", "webhook")]);
        var created = await client.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct);
        var url = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>();
        var body = new StringContent('"' + new string('x', 26 * 1024 * 1024) + '"', System.Text.Encoding.UTF8, "application/json");

        (await factory.CreateClient().PostAsync(url, body, _ct)).StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task SavedWorkflowKeepsTheStoredWebhookTokenHash()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, true, [Node("hook", "webhook")]);
        var url = (await (await client.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>();
        var workflow = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;
        workflow["nodes"]![0]!["config"]!["TokenHash"] = "forged";

        (await client.PutAsJsonAsync($"/api/workflows/{id}", workflow, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await factory.CreateClient().PostAsync(url, null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task InactiveWorkflowRejectsWebhookCalls()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, false, [Node("hook", "webhook")]);
        var url = (await (await client.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>();

        (await factory.CreateClient().PostAsync(url, null, _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact(DisplayName = "Node secrets are encrypted, masked and used by the run")]
    public async Task NodeSecretsStayEncrypted()
    {
        var client = await factory.CreateAdminClientAsync();
        using var api = new MockHttpServer();
        api.SetResponse(200, "[]");
        var id = await CreateAsync(client, false,
            [
                Node("start", "manual"),
                Node("page", "fetch", new JsonObject
                {
                    ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = api.BaseUrl + "items", ["authType"] = "Bearer", ["authToken"] = "s3cret-token" }
                })
            ],
            [new JsonObject { ["from"] = "start", ["to"] = "page" }]);

        var workflow = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;
        workflow["nodes"]![1]!["config"]!["Settings"]!["authToken"]!.GetValue<string>().Should().Be("[SECRET]");
        await using (var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")}"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT group_concat(DocumentJson) FROM Workflows";
            ((string)(await cmd.ExecuteScalarAsync(_ct))!).Should().NotContain("s3cret-token");
        }
        (await client.PutAsJsonAsync($"/api/workflows/{id}", workflow, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PostAsync($"/api/workflows/{id}/run", null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        api.LastAuthorizationHeader.Should().Be("Bearer s3cret-token");
    }

    [Fact]
    public async Task StoredSecretsAreNotSentToANewTarget()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, false,
            [
                Node("start", "manual"),
                Node("page", "fetch", new JsonObject
                {
                    ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = "https://api.example.com/items", ["authType"] = "Bearer", ["authToken"] = "s3cret-token" }
                })
            ],
            [new JsonObject { ["from"] = "start", ["to"] = "page" }]);
        var workflow = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;

        workflow["nodes"]![1]!["config"]!["Settings"]!["url"] = "https://elsewhere.example/items";
        var moved = await client.PutAsJsonAsync($"/api/workflows/{id}", workflow, _ct);

        moved.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await moved.Content.ReadAsStringAsync(_ct)).Should().Contain("Settings.authToken");
    }

    [Fact(DisplayName = "Run list and audit log sort by listed columns only")]
    public async Task ListsSortByListedColumns()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, false, [Node("start", "manual")]);
        for (var i = 0; i < 3; i++)
            (await client.PostAsync($"/api/workflows/{id}/run", null, _ct)).EnsureSuccessStatusCode();
        async Task<List<string>> Column(string url, string field) =>
            [.. (await client.GetFromJsonAsync<JsonObject>(url, _ct))!["data"]!.AsArray().Select(r => r![field]!.GetValue<string>())];

        foreach (var sort in new[] { "workflow", "trigger", "status", "reason", "started", "duration" })
            (await Column($"/api/workflow-executions?workflowId={id}&sort={sort}&descending=true", "id")).Should().HaveCount(3);
        (await Column($"/api/workflow-executions?workflowId={id}&sort=started", "startedAt")).Should().BeInAscendingOrder(StringComparer.Ordinal);
        (await Column($"/api/workflow-executions?workflowId={id}&sort=Id;DROP", "startedAt")).Should().BeInDescendingOrder(StringComparer.Ordinal);
        foreach (var sort in new[] { "time", "entity", "user", "changes" })
            (await client.GetAsync($"/api/admin/audit-logs?sort={sort}", _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Column("/api/admin/audit-logs?sort=action&descending=true", "action")).Should().BeInDescendingOrder(StringComparer.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "Run list pages all workflow runs with the workflow name")]
    public async Task RunListPagesAllRuns()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, false, [Node("start", "manual")]);
        for (var i = 0; i < 3; i++)
            (await client.PostAsync($"/api/workflows/{id}/run", null, _ct)).EnsureSuccessStatusCode();

        var page = (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions?workflowId={id}&status=Success&page=1&pageSize=2", _ct))!;

        page["totalCount"]!.GetValue<int>().Should().Be(3);
        page["totalPages"]!.GetValue<int>().Should().Be(2);
        page["data"]!.AsArray().Should().HaveCount(2).And.OnlyContain(r => r!["workflowName"]!.GetValue<string>().StartsWith("Trigger ") && r["workflowId"]!.GetValue<string>() == id);
        (await client.GetAsync("/api/workflow-executions?workflowId=1", _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var latest = (await client.GetFromJsonAsync<JsonArray>("/api/workflow-executions/latest", _ct))!;
        latest.Where(r => r!["workflowId"]!.GetValue<string>() == id).Should().ContainSingle().Which!["id"]!.GetValue<string>().Should().Be(page["data"]![0]!["id"]!.GetValue<string>());
    }

    [Fact(DisplayName = "Run list filters by age and by workflow name or error text")]
    public async Task RunListFiltersByAgeAndText()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, false, [Node("start", "manual")]);
        for (var i = 0; i < 2; i++)
            (await client.PostAsync($"/api/workflows/{id}/run", null, _ct)).EnsureSuccessStatusCode();
        await using var db = new SqliteConnection(factory.Services.GetRequiredService<DatabaseConfig>().ConnectionString);
        await db.ExecuteAsync("""
            UPDATE WorkflowExecutions SET StartedAt = @old, ErrorMessage = 'Discount 100%_off refused'
            WHERE Id = (SELECT MAX(Id) FROM WorkflowExecutions)
            """, new { old = DateTime.UtcNow.AddDays(-3) });
        async Task<int> Count(string query) =>
            (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions?workflowId={id}&{query}", _ct))!["totalCount"]!.GetValue<int>();

        (await Count("hours=24")).Should().Be(1);
        (await Count("hours=168")).Should().Be(2);
        (await Count("search=trigger")).Should().Be(2);
        (await Count("search=100%25_OFF")).Should().Be(1);
        (await Count("search=1%25off")).Should().Be(0);
    }
}
