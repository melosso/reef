using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Reef.Core.PublicIds;
using Reef.Core.Workflows.Models;
using Reef.Core.Workflows.Triggers;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class TriggerDeliveryTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Http(string url) => new() { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = url } };

    private async Task<(HttpClient Admin, string Id, string Url)> HookAsync(JsonObject config, params JsonObject[] steps)
    {
        var admin = await factory.CreateAdminClientAsync();
        var id = await CreateHookAsync(admin, config, steps);
        var token = await admin.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct);
        return (admin, id, (await token.Content.ReadFromJsonAsync<JsonObject>(_ct))!["url"]!.GetValue<string>());
    }

    private async Task<HttpClient> CreateUserAsync(HttpClient admin)
    {
        var login = new { username = $"user{Guid.NewGuid():N}"[..16], password = "User-Pass-123" };
        (await admin.PostAsJsonAsync("/api/admin/users", new { login.username, login.password, role = "User" }, _ct)).EnsureSuccessStatusCode();
        var client = factory.CreateClient();
        var token = (await (await client.PostAsJsonAsync("/api/auth/login", login, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private async Task<HttpResponseMessage> SendAsync(string url, string body, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);
        return await factory.CreateClient().SendAsync(request, _ct);
    }

    private async Task<string> RunIdAsync(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["executionId"]!.GetValue<string>();

    private async Task<List<JsonObject>> FinishedRunsAsync(HttpClient admin, string id, int count)
    {
        for (var i = 0; i < 200; i++)
        {
            var runs = (await admin.GetFromJsonAsync<JsonArray>($"/api/workflows/{id}/executions", _ct))!;
            if (runs.Count >= count && runs.All(r => r!["status"]!.GetValue<string>() is not ("Running" or "Queued")))
                return [.. runs.Select(r => r!.AsObject())];
            await Task.Delay(50, _ct);
        }
        throw new TimeoutException("The runs did not finish");
    }

    [Fact(DisplayName = "Retry sends the saved webhook request again")]
    public async Task RetryUsesTheSavedRequest()
    {
        var (admin, id, url) = await HookAsync(new JsonObject { ["KeepRequest"] = true });
        var first = await RunIdAsync(await SendAsync(url, """{"order":7}""", ("Authorization", "Bearer abc"), ("X-Shop", "north")));

        var retried = await admin.PostAsync($"/api/workflow-executions/{first}/retry", null, _ct);

        retried.StatusCode.Should().Be(HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(_ct));
        var runs = await FinishedRunsAsync(admin, id, 2);
        runs.Should().HaveCount(2).And.OnlyContain(r => r["hasRequest"]!.GetValue<bool>());
        var view = (await admin.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{runs[0]["id"]}/request", _ct))!;
        view["text"]!.GetValue<string>().Should().Contain("\"order\"").And.Contain("7");
        view["headers"]!["X-Shop"]!.GetValue<string>().Should().Be("north");
        view["headers"]!.AsObject().ContainsKey("Authorization").Should().BeFalse();
    }

    [Fact(DisplayName = "Requests are not saved by default")]
    public async Task RequestsAreNotSavedByDefault()
    {
        var (admin, _, url) = await HookAsync(new JsonObject());
        var run = await RunIdAsync(await SendAsync(url, "{}"));

        (await admin.GetAsync($"/api/workflow-executions/{run}/request", _ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsync($"/api/workflow-executions/{run}/retry", null, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "A repeated key returns the first run and a changed body returns 409")]
    public async Task RepeatedKeyReturnsTheFirstRun()
    {
        var (admin, id, url) = await HookAsync(new JsonObject { ["KeepRequest"] = true });
        var key = ("Idempotency-Key", "order-7");

        var first = await RunIdAsync(await SendAsync(url, """{"order":7}""", key));
        var second = await RunIdAsync(await SendAsync(url, """{"order":7}""", key));
        var changed = await SendAsync(url, """{"order":8}""", key);

        second.Should().Be(first);
        changed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await FinishedRunsAsync(admin, id, 1)).Should().ContainSingle();
    }

    [Fact(DisplayName = "A repeated key runs again after a failed run")]
    public async Task RepeatedKeyRunsAgainAfterFailure()
    {
        using var api = new MockHttpServer();
        api.SetResponse(400, "no");
        var (admin, id, url) = await HookAsync(new JsonObject { ["KeepRequest"] = true }, Node("get", "fetch", Http(api.BaseUrl)));
        var key = ("Idempotency-Key", "order-9");

        (await SendAsync(url, "{}", key)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        api.SetResponse(200, "[]");
        (await SendAsync(url, "{}", key)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(url, "{}", key)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await FinishedRunsAsync(admin, id, 2)).Should().HaveCount(2);
    }

    [Fact(DisplayName = "An immediate answer returns 202 and runs the saved request")]
    public async Task ImmediateAnswerQueuesTheRequest()
    {
        var (admin, id, url) = await HookAsync(new JsonObject { ["KeepRequest"] = true, ["Respond"] = "Immediately" });

        (await SendAsync(url, """{"order":1}""")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await SendAsync(url, """{"order":2}""")).StatusCode.Should().Be(HttpStatusCode.Accepted);

        (await FinishedRunsAsync(admin, id, 2)).Should().OnlyContain(r => r["status"]!.GetValue<string>() == "Success");
    }

    [Fact(DisplayName = "Webhook accepts a valid signature and refuses a wrong or expired one")]
    public async Task SignatureIsChecked()
    {
        var (_, _, url) = await HookAsync(new JsonObject { ["Signature"] = "HmacSha256", ["SignatureSecret"] = "s3cret", ["SignatureHeader"] = "X-Sign", ["TimestampHeader"] = "X-Time" });
        const string body = """{"order":7}""";
        static string Sign(string text) => Convert.ToHexStringLower(HMACSHA256.HashData("s3cret"u8, Encoding.UTF8.GetBytes(text)));
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var old = DateTimeOffset.UtcNow.AddMinutes(-6).ToUnixTimeSeconds().ToString();

        (await SendAsync(url, body, ("X-Time", now), ("X-Sign", "sha256=" + Sign($"{now}.{body}")))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(url, body, ("X-Time", now), ("X-Sign", Sign(body)))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(url, body, ("X-Time", old), ("X-Sign", Sign($"{old}.{body}")))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(url, body)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(url.Replace("/webhooks/workflows/", "/webhooks/"), "{}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "A request without a required field is refused and listed")]
    public async Task MissingFieldIsRefusedAndListed()
    {
        var (admin, id, url) = await HookAsync(new JsonObject { ["RequiredFields"] = "customer.email, order" });

        (await SendAsync(url, """{"order":7,"customer":{"email":"a@example.com"}}""")).StatusCode.Should().Be(HttpStatusCode.OK);
        var refused = await SendAsync(url, """{"order":7,"customer":{"name":"private-name"}}""");

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync(_ct)).Should().Contain("customer.email");
        var listed = await admin.GetStringAsync($"/api/workflows/{id}/webhooks/hook/rejections", _ct);
        listed.Should().Contain("customer.email").And.NotContain("private-name");
    }

    [Fact(DisplayName = "Hidden fields are masked in step data and in the saved request")]
    public async Task HiddenFieldsAreMasked()
    {
        var (admin, _, url) = await HookAsync(new JsonObject { ["KeepRequest"] = true, ["RedactFields"] = "customer.email" }, Node("ask", "wait", new JsonObject { ["Amount"] = 0.1, ["Unit"] = "Seconds" }));
        var user = await CreateUserAsync(admin);
        var run = await RunIdAsync(await SendAsync(url, """{"order":7,"customer":{"email":"ada@example.com"}}"""));

        (await user.GetStringAsync($"/api/workflow-executions/{run}", _ct)).Should().NotContain("ada@example.com").And.Contain("[hidden]");
        (await user.GetStringAsync($"/api/workflow-executions/{run}/request", _ct)).Should().NotContain("ada@example.com").And.Contain("[hidden]");
        (await user.GetAsync($"/api/workflow-executions/{run}/request?reveal=true", _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await user.GetAsync($"/api/workflow-executions/{run}/request/body", _ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.GetStringAsync($"/api/workflow-executions/{run}/request?reveal=true", _ct)).Should().Contain("ada@example.com");
        (await admin.GetStringAsync($"/api/workflow-executions/{run}/request/body", _ct)).Should().Be("""{"order":7,"customer":{"email":"ada@example.com"}}""");
        (await admin.GetStringAsync("/api/admin/audit-logs", _ct)).Should().Contain("RequestRevealed");
    }

    [Fact(DisplayName = "Whole request input adds headers, query and the raw body")]
    public async Task WholeRequestBecomesOneRow()
    {
        var (admin, _, url) = await HookAsync(new JsonObject { ["Input"] = "Request" });

        var id = await RunIdAsync(await SendAsync(url + "?shop=north", """[{"order":7}]""", ("X-Event", "created"), ("Cookie", "a=b")));

        var run = (await admin.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{id}", _ct))!;
        var row = JsonNode.Parse(NodeRun(run, "hook")!["outputSampleJson"]!.GetValue<string>())!["main"]!["items"]!.AsArray().Should().ContainSingle().Subject!;
        row["body"]![0]!["order"]!.GetValue<int>().Should().Be(7);
        row["rawBody"]!.GetValue<string>().Should().Be("""[{"order":7}]""");
        row["query"]!["shop"]!.GetValue<string>().Should().Be("north");
        row["headers"]!["X-Event"]!.GetValue<string>().Should().Be("created");
        row["headers"]!.AsObject().ContainsKey("Cookie").Should().BeFalse();
    }

    [Fact(DisplayName = "A saved upload runs again with the same file")]
    public async Task SavedUploadIsReplayed()
    {
        var (admin, id, url) = await HookAsync(new JsonObject { ["KeepRequest"] = true }, Node("read", "parse", new JsonObject { ["Format"] = "CSV" }));
        var form = new MultipartFormDataContent { { new StringContent("order\n7\n8\n"), "file", "orders.csv" } };

        (await factory.CreateClient().PostAsync(url, form, _ct)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var first = (await FinishedRunsAsync(admin, id, 1))[0]["id"]!.GetValue<string>();
        (await admin.PostAsync($"/api/workflow-executions/{first}/retry", null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        foreach (var run in await FinishedRunsAsync(admin, id, 2))
            NodeRun((await admin.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{run["id"]}", _ct))!, "read")!["rowCount"]!.GetValue<int>().Should().Be(2);
    }

    [Fact(DisplayName = "Interrupted deliveries run again while attempts remain")]
    public async Task InterruptedDeliveriesResume()
    {
        var (admin, id, _) = await HookAsync(new JsonObject { ["KeepRequest"] = true });
        var store = factory.Services.GetRequiredService<TriggerDeliveryStore>();
        factory.Services.GetRequiredService<PublicIdMap>().TryToId("Workflows", id, out var workflowId).Should().BeTrue();
        TriggerDelivery Interrupted(int attempts) => new() { WorkflowId = (int)workflowId, NodeId = "hook", Status = TriggerDeliveryStatus.Running, Attempts = attempts, MaxAttempts = 2, ReceivedAt = DateTime.UtcNow };
        var request = new TriggerRequest("application/json", new(), new(), "{}"u8.ToArray());
        var (first, _) = await store.AddAsync(Interrupted(1), request, _ct);
        var (spent, _) = await store.AddAsync(Interrupted(2), request, _ct);

        await store.ResetInterruptedAsync();

        var runs = await FinishedRunsAsync(admin, id, 3);
        runs.Select(r => r["status"]!.GetValue<string>()).Should().BeEquivalentTo("Success", "Failed", "Failed");
        (await store.GetAsync(first.Id, _ct))!.Status.Should().Be(TriggerDeliveryStatus.Retried);
        (await store.GetAsync(spent.Id, _ct))!.Status.Should().Be(TriggerDeliveryStatus.Failed);
    }

    [Fact(DisplayName = "A later message waits until the tries of an earlier one end")]
    public async Task RetriesKeepTheOrder()
    {
        using var api = new MockHttpServer();
        api.SetResponse(400, "no");
        var (admin, id, _) = await HookAsync(new JsonObject { ["KeepRequest"] = true }, Node("get", "fetch", Http(api.BaseUrl)));
        var store = factory.Services.GetRequiredService<TriggerDeliveryStore>();
        factory.Services.GetRequiredService<PublicIdMap>().TryToId("Workflows", id, out var workflowId).Should().BeTrue();
        foreach (var tries in new[] { 3, 1 })
            await store.AddAsync(new TriggerDelivery { WorkflowId = (int)workflowId, NodeId = "hook", OrderKey = "a", MaxAttempts = tries }, new TriggerRequest("application/json", new(), new(), "{}"u8.ToArray()), _ct);

        await FinishedRunsAsync(admin, id, 4);

        (await store.CountAsync((int)workflowId, "hook", TriggerDeliveryStatus.Failed, _ct)).Should().Be(2);
        (await store.CountAsync((int)workflowId, "hook", TriggerDeliveryStatus.Retried, _ct)).Should().Be(2);
        var ends = (await FinishedRunsAsync(admin, id, 4)).OrderBy(r => r["startedAt"]!.GetValue<DateTime>()).ToList();
        var last = (await admin.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{ends[^1]["id"]}/request", _ct))!;
        last["attempts"]!.GetValue<int>().Should().Be(1);
    }

    [Fact(DisplayName = "Deleting a run deletes its saved request")]
    public async Task DeletedRunDeletesTheRequest()
    {
        var (admin, _, url) = await HookAsync(new JsonObject { ["KeepRequest"] = true });
        var run = await RunIdAsync(await SendAsync(url, "{}", ("Idempotency-Key", "once")));

        (await admin.DeleteAsync($"/api/workflow-executions/{run}", _ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await RunIdAsync(await SendAsync(url, "{}", ("Idempotency-Key", "once")))).Should().NotBe(run);
    }
}
