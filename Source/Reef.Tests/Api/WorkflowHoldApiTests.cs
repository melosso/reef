using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Reef.Core.Models;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WorkflowHoldApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory(DisplayName = "Approval pauses the run until someone decides")]
    [InlineData("approve", "approved")]
    [InlineData("reject", "rejected")]
    public async Task ApprovalPausesRun(string decision, string branch)
    {
        var (client, shopDb, paused) = await PauseAsync(new JsonObject());
        NodeRun(paused, "gate")!["status"]!.GetValue<string>().Should().Be("Waiting");
        NodeRun(paused, "yes").Should().BeNull();
        var hold = await HoldAsync(client, paused);
        hold["rowCount"]!.GetValue<int>().Should().Be(2);
        hold["request"]!["title"]!.GetValue<string>().Should().Be("Approval");
        hold.AsObject().ContainsKey("payload").Should().BeFalse();
        var guid = hold["guid"]!.GetValue<string>();
        var inbox = await client.GetFromJsonAsync<InboxPage>("/api/inbox?tab=pending&page=1&pageSize=25", _ct);
        inbox!.Counts.Pending.Should().BePositive();
        inbox.Data.Should().ContainSingle(item => item.Guid == guid && item.Kind == "step" && item.Title == "Approval");
        var preview = await client.GetFromJsonAsync<JsonObject>($"/api/workflow-holds/{guid}", _ct);
        preview!["sample"]!["items"]!.AsArray().Select(i => i!["Customer"]!.GetValue<string>()).Should().BeEquivalentTo("Alpha", "Beta");

        var decided = await client.PostAsync($"/api/workflow-holds/{guid}/{decision}", null, _ct);
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync(_ct));
        var run = await client.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{paused["id"]}", _ct);
        run!["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "gate")!["status"]!.GetValue<string>().Should().Be("Success");
        (await client.PostAsync($"/api/workflow-holds/{guid}/{decision}", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await LogAsync(shopDb)).Should().Be($"{branch} 2");
    }

    [Fact]
    public async Task ApprovalAsksConfiguredQuestion()
    {
        var (client, shopDb, paused) = await PauseAsync(new JsonObject
        {
            ["Title"] = "Send {{ json.Customer }}",
            ["Message"] = "Check the totals",
            ["Decision"] = "approve",
            ["HideRows"] = true,
            ["ApproveLabel"] = "Ship it"
        });
        var hold = await HoldAsync(client, paused);
        var request = hold["request"]!;
        request["title"]!.GetValue<string>().Should().Be("Send Alpha");
        request["message"]!.GetValue<string>().Should().Be("Check the totals");
        request["approveLabel"]!.GetValue<string>().Should().Be("Ship it");
        request["allowReject"]!.GetValue<bool>().Should().BeFalse();
        var guid = hold["guid"]!.GetValue<string>();
        (await client.GetFromJsonAsync<JsonObject>($"/api/workflow-holds/{guid}", _ct))!["sample"].Should().BeNull();

        (await client.PostAsync($"/api/workflow-holds/{guid}/reject", null, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsync($"/api/workflow-holds/{guid}/approve", null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await LogAsync(shopDb)).Should().Be("approved 2");
    }

    [Fact]
    public async Task OnlyApproverRolesCanDecide()
    {
        var (client, _, paused) = await PauseAsync(new JsonObject { ["ApproverRoles"] = "[\"Auditor\"]" });
        var guid = (await HoldAsync(client, paused))["guid"]!.GetValue<string>();

        (await client.PostAsync($"/api/workflow-holds/{guid}/approve", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await HoldAsync(client, paused))["status"]!.GetValue<string>().Should().Be("Pending");
    }

    [Fact]
    public async Task AbortedRequestIsNotReportedAsServerError()
    {
        var client = await factory.CreateAdminClientAsync();
        var context = await factory.Server.SendAsync(c =>
        {
            c.Request.Method = "GET";
            c.Request.Path = "/api/workflow-holds/count";
            c.Request.Headers.Authorization = client.DefaultRequestHeaders.Authorization!.ToString();
            c.RequestAborted = new CancellationToken(true);
        }, _ct);
        context.Response.StatusCode.Should().Be(StatusCodes.Status499ClientClosedRequest);
    }

    private async Task<JsonObject> HoldAsync(HttpClient client, JsonObject paused) =>
        (await client.GetFromJsonAsync<JsonArray>("/api/workflow-holds", _ct))!
            .Single(h => h!["workflowExecutionId"]!.GetValue<string>() == paused["id"]!.GetValue<string>())!.AsObject();

    private async Task<string?> LogAsync(string shopDb)
    {
        await using var check = new SqliteConnection($"Data Source={shopDb}");
        await check.OpenAsync(_ct);
        await using var log = check.CreateCommand();
        log.CommandText = "SELECT group_concat(Entry) FROM RunLog";
        return (await log.ExecuteScalarAsync(_ct)) as string;
    }

    private async Task<(HttpClient Client, string ShopDb, JsonObject Paused)> PauseAsync(JsonObject gate)
    {
        var shopDb = Path.Combine(factory.DataFolder, $"hold-{Guid.NewGuid():N}.db");
        await using (var db = new SqliteConnection($"Data Source={shopDb}"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE Orders (OrderId INTEGER, Customer TEXT); INSERT INTO Orders VALUES (1, 'Alpha'), (2, 'Beta'); CREATE TABLE RunLog (Entry TEXT);";
            await cmd.ExecuteNonQueryAsync(_ct);
        }
        var client = await factory.CreateAdminClientAsync();
        var connection = await client.PostAsJsonAsync("/api/connections", new { name = $"Hold {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={shopDb}", isActive = true, hash = "" }, _ct);
        var connectionId = (await connection.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
        JsonObject Log(string entry) => new() { ["ConnectionId"] = connectionId, ["Runs"] = "Query", ["Command"] = $"INSERT INTO RunLog VALUES ('{entry} {{rowcount}}')" };

        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject
        {
            ["name"] = $"Hold {Guid.NewGuid():N}",
            ["nodes"] = new JsonArray(Node("start", "manual"),
                Node("orders", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT OrderId, Customer FROM Orders" }),
                Node("gate", "approval", gate), Node("yes", "command", Log("approved")), Node("no", "command", Log("rejected"))),
            ["edges"] = new JsonArray(Edge("start", "orders"), Edge("orders", "gate"), Edge("gate", "yes", "approved"), Edge("gate", "no", "rejected"))
        }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(_ct));
        var paused = await RunAsync(client, (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>());

        paused["status"]!.GetValue<string>().Should().Be("Waiting", paused.ToJsonString());
        return (client, shopDb, paused);
    }
}
