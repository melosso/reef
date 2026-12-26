using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.Workflows.Triggers;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class WebhookContractTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Http(string url, string method = "GET") =>
        new() { ["From"] = "Http", ["Method"] = method, ["Settings"] = new JsonObject { ["url"] = url } };

    private async Task<(HttpClient Admin, string Id, string Url)> HookAsync(JsonObject? config = null, params JsonObject[] steps)
    {
        var admin = await factory.CreateAdminClientAsync();
        var id = await TestWorkflows.CreateHookAsync(admin, config, steps);
        var token = await admin.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct);
        return (admin, id, (await token.Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>());
    }

    private async Task<JsonObject> LastRunAsync(HttpClient admin, string id)
    {
        var runs = (await admin.GetFromJsonAsync<JsonArray>($"/api/workflows/{id}/executions", _ct))!;
        return (await admin.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{runs[0]!["id"]}", _ct))!;
    }

    private static JsonArray Rows(JsonObject run, string node, string port = "main") =>
        JsonNode.Parse(NodeRun(run, node)!["outputSampleJson"]!.GetValue<string>())![port]!["items"]!.AsArray();

    [Fact(DisplayName = "Webhook run completes after the caller disconnects")]
    public async Task WebhookRunCompletesAfterDisconnect()
    {
        using var reached = new SemaphoreSlim(0);
        using var release = new ManualResetEventSlim();
        using var api = new MockHttpServer
        {
            Respond = _ =>
            {
                reached.Release();
                release.Wait(TimeSpan.FromSeconds(10));
                return "[]";
            }
        };
        var (admin, id, url) = await HookAsync(null, Node("slow", "fetch", Http(api.BaseUrl)));
        using var caller = new CancellationTokenSource();

        var call = factory.CreateClient().PostAsJsonAsync(url, new { id = 1 }, caller.Token);
        (await reached.WaitAsync(TimeSpan.FromSeconds(10), _ct)).Should().BeTrue();
        await caller.CancelAsync();
        await call.Invoking(c => c).Should().ThrowAsync<OperationCanceledException>();
        release.Set();

        JsonObject run;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        do
        {
            await Task.Delay(50, _ct);
            run = await LastRunAsync(admin, id);
        } while (run["status"]!.GetValue<string>() == "Running" && DateTime.UtcNow < deadline);
        run["status"]!.GetValue<string>().Should().Be("Success");
    }

    [Fact(DisplayName = "Webhook returns 500 for a failed run and 202 for a run awaiting approval")]
    public async Task StatusCodeFollowsTheRun()
    {
        var (_, _, failing) = await HookAsync(null, Node("get", "fetch", Http("http://127.0.0.1:1/secret-host")));
        var (_, _, waiting) = await HookAsync(null, Node("ask", "approval"));
        var caller = factory.CreateClient();

        var failed = await caller.PostAsJsonAsync(failing, new { id = 1 }, _ct);
        var held = await caller.PostAsJsonAsync(waiting, new { id = 1 }, _ct);

        failed.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await failed.Content.ReadAsStringAsync(_ct);
        body.Should().Contain("executionId").And.NotContain("secret-host");
        held.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Theory(DisplayName = "Fetch retries a 503 for PUT and for POST with an idempotency key")]
    [InlineData("POST", false, 1)]
    [InlineData("POST", true, 2)]
    [InlineData("PUT", false, 2)]
    public async Task FetchRetriesRepeatableRequests(string method, bool withKey, int expected)
    {
        var calls = 0;
        using var api = new MockHttpServer
        {
            Handle = (_, response) =>
            {
                response.StatusCode = Interlocked.Increment(ref calls) == 1 ? 503 : 200;
                return "{}";
            }
        };
        var admin = await factory.CreateAdminClientAsync();
        var config = Http(api.BaseUrl, method);
        config["Body"] = "{}";
        if (withKey)
            config["Settings"]!["headerList"] = new JsonArray(new JsonObject { ["name"] = "Idempotency-Key", ["value"] = "order-1" });
        var id = await CreateChainAsync(admin, Node("send", "fetch", config));

        await RunAsync(admin, id);

        calls.Should().Be(expected);
    }

    [Fact(DisplayName = "If and Switch read nested values")]
    public async Task BranchesReadNestedValues()
    {
        var (admin, id, url) = await HookAsync(null,
            Node("route", "switch", new JsonObject { ["Column"] = "customer.type", ["Cases"] = new JsonArray(new JsonObject { ["Value"] = "b2b" }) }));

        (await factory.CreateClient().PostAsJsonAsync(url, new { customer = new { type = "b2b" } }, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        Rows(await LastRunAsync(admin, id), "route", "b2b").Should().ContainSingle();

        (admin, id, url) = await HookAsync(null, Node("check", "if", new JsonObject { ["Column"] = "customer.type", ["Operator"] = "equals", ["Value"] = "b2b" }));
        (await factory.CreateClient().PostAsJsonAsync(url, new { customer = new { type = "b2b" } }, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        Rows(await LastRunAsync(admin, id), "check", "true").Should().ContainSingle();
    }

    [Fact(DisplayName = "Webhook returns 400 for duplicate JSON keys")]
    public async Task DuplicateJsonKeysReturnBadRequest()
    {
        var (_, _, url) = await HookAsync();

        var response = await factory.CreateClient().PostAsync(url, new StringContent("""{"id":1,"id":2}""", Encoding.UTF8, "application/json"), _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("invalid_body");
    }

    [Fact(DisplayName = "Webhook reads form fields as one row and parses JSON labelled as a form")]
    public async Task FormFieldsBecomeARow()
    {
        var (admin, id, url) = await HookAsync();
        var caller = factory.CreateClient();

        (await caller.PostAsync(url, new FormUrlEncodedContent([new("order", "7"), new("tag", "a"), new("tag", "b")]), _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var row = Rows(await LastRunAsync(admin, id), "hook").Should().ContainSingle().Subject!;
        row["order"]!.GetValue<string>().Should().Be("7");
        row["tag"]!.AsArray().Should().HaveCount(2);

        (await caller.PostAsync(url, new StringContent("""{"order":"a=b"}""", Encoding.UTF8, "application/x-www-form-urlencoded"), _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        Rows(await LastRunAsync(admin, id), "hook")[0]!["order"]!.GetValue<string>().Should().Be("a=b");

        (await caller.PostAsync(url, new MultipartFormDataContent { { new StringContent("8"), "order" } }, _ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        JsonObject run;
        do
        {
            await Task.Delay(50, _ct);
            run = await LastRunAsync(admin, id);
        } while (run["status"]!.GetValue<string>() == "Running");
        Rows(run, "hook")[0]!["order"]!.GetValue<string>().Should().Be("8");
    }

    [Fact(DisplayName = "Webhook call limit follows the setting")]
    public async Task CallLimitFollowsTheSetting()
    {
        var (_, _, url) = await HookAsync(new JsonObject { ["MaxPerHour"] = 2 });
        var caller = factory.CreateClient();

        (await caller.PostAsync(url, null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await caller.PostAsync(url, null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await caller.PostAsync(url, null, _ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact(DisplayName = "Scheduled workflows run in parallel")]
    public async Task ScheduledWorkflowsRunInParallel()
    {
        using var api = new MockHttpServer
        {
            Respond = _ =>
            {
                Thread.Sleep(2000);
                return "[]";
            }
        };
        var admin = await factory.CreateAdminClientAsync();
        JsonObject Tick() => Node("tick", "schedule", new JsonObject { ["Repeat"] = "Interval", ["EveryMinutes"] = 5 });
        async Task<string> CreateAsync(JsonArray nodes, JsonArray edges) =>
            (await (await admin.PostAsJsonAsync("/api/workflows", new JsonObject { ["name"] = $"Tick {Guid.NewGuid():N}", ["active"] = true, ["nodes"] = nodes, ["edges"] = edges }, _ct))
                .Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
        var slow = await CreateAsync([Tick(), Node("get", "fetch", Http(api.BaseUrl))], [Edge("tick", "get")]);
        var fast = await CreateAsync([Tick()], []);

        await factory.Services.GetRequiredService<WorkflowScheduler>().RunDueAsync(DateTime.UtcNow.AddMinutes(6), _ct);

        var slowEnd = (await LastRunAsync(admin, slow))["completedAt"]!.GetValue<DateTime>();
        (await LastRunAsync(admin, fast))["completedAt"]!.GetValue<DateTime>().Should().BeBefore(slowEnd.AddSeconds(-1));
        foreach (var id in new[] { slow, fast })
            await admin.DeleteAsync($"/api/workflows/{id}", _ct);
    }
}
