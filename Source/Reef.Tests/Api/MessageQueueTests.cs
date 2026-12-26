using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class MessageQueueTests(ReefApiFactory factory)
{
    public static readonly TheoryData<string> Brokers = ["RabbitMQ", "Kafka"];
    private static readonly JsonObject Broken = new() { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = "http://127.0.0.1:1/" } };
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<string> ConnectAsync(HttpClient admin, string type, string settings)
    {
        var response = await admin.PostAsJsonAsync("/api/connections", new { name = $"Queue {Guid.NewGuid():N}", type, connectionString = settings, isActive = true, tags = "", hash = "" }, _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private async Task<(HttpClient Admin, string Id)> ListenAsync(string type, TestQueue queue, JsonObject settings, params JsonObject[] steps)
    {
        var admin = await factory.CreateAdminClientAsync();
        var config = settings.DeepClone().AsObject();
        config["ConnectionId"] = await ConnectAsync(admin, type, queue.Settings);
        config["Queue"] = queue.Name;
        return (admin, await CreateChainAsync(admin, Node("inbox", "queue", config), true, steps));
    }

    private async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        for (var i = 0; i < 300; i++)
        {
            var value = await read();
            if (done(value))
                return value;
            await Task.Delay(100, _ct);
        }
        throw new TimeoutException($"Last value was {await read()}");
    }

    private Task<JsonArray> RunsAsync(HttpClient admin, string id, int count) => UntilAsync(
        async () => (await admin.GetFromJsonAsync<JsonArray>($"/api/workflows/{id}/executions", _ct))!,
        runs => runs.Count >= count && runs.All(r => r!["status"]!.GetValue<string>() is not ("Running" or "Queued")));

    private async Task<JsonObject> StatusAsync(HttpClient admin, string id) => (await admin.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}/queues/inbox/status", _ct))!;

    [Theory(DisplayName = "A queue message starts a run and stays readable"), MemberData(nameof(Brokers))]
    public async Task MessageStartsRun(string type)
    {
        TestQueue.Require(type);
        var queue = await new TestQueue(type).CreateAsync(_ct);
        await queue.SendAsync("""{"id":7}""", _ct);
        var (admin, id) = await ListenAsync(type, queue, []);

        var run = (await RunsAsync(admin, id, 1)).Should().ContainSingle().Subject!;
        run["status"]!.GetValue<string>().Should().Be("Success");
        var request = await admin.GetFromJsonAsync<JsonObject>($"/api/workflow-executions/{run["id"]}/request", _ct);
        request!["text"]!.GetValue<string>().Should().Contain("\"id\": 7");
        (await StatusAsync(admin, id))["state"]!.GetValue<string>().Should().Be("Listening");
    }

    [Theory(DisplayName = "A failing message is tried again and then sent to the failed queue"), MemberData(nameof(Brokers))]
    public async Task FailingMessageReachesFailedQueue(string type)
    {
        TestQueue.Require(type);
        var queue = await new TestQueue(type).CreateAsync(_ct);
        var failed = await new TestQueue(type).CreateAsync(_ct);
        var (admin, id) = await ListenAsync(type, queue, new() { ["Tries"] = 2, ["RetrySeconds"] = 1, ["FailedQueue"] = failed.Name }, Node("call", "fetch", Broken.DeepClone().AsObject()));
        await queue.SendAsync("""{"id":8}""", _ct);

        var (body, headers) = await failed.ReadAsync(_ct);
        body.Should().Be("""{"id":8}""");
        headers["x-reef-attempts"].Should().Be("2");
        headers["x-reef-error"].Should().NotBeEmpty();
        var runs = await RunsAsync(admin, id, 2);
        runs.Should().HaveCount(2).And.OnlyContain(r => r!["status"]!.GetValue<string>() == "Failed");
        (await StatusAsync(admin, id))["failed"]!.GetValue<int>().Should().Be(1);
        var again = await admin.PostAsync($"/api/workflow-executions/{runs[0]!["id"]}/retry", null, _ct);
        again.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory(DisplayName = "An unreadable message fails once and later messages run"), MemberData(nameof(Brokers))]
    public async Task UnreadableMessageDoesNotBlock(string type)
    {
        TestQueue.Require(type);
        var queue = await new TestQueue(type).CreateAsync(_ct);
        await queue.SendAsync("{bad", _ct);
        await queue.SendAsync("""{"id":9}""", _ct);
        var (admin, id) = await ListenAsync(type, queue, []);

        var runs = await RunsAsync(admin, id, 2);
        runs.Select(r => r!["status"]!.GetValue<string>()).Should().BeEquivalentTo("Failed", "Success");
    }

    [Theory(DisplayName = "Rows arrive in the queue as messages"), MemberData(nameof(Brokers))]
    public async Task RowsArriveAsMessages(string type)
    {
        TestQueue.Require(type);
        var admin = await factory.CreateAdminClientAsync();
        var queue = await new TestQueue(type).CreateAsync(_ct);
        var id = await CreateHookAsync(admin, null, Node("out", "publish", new() { ["ConnectionId"] = await ConnectAsync(admin, type, queue.Settings), ["Queue"] = queue.Name }));
        var token = await (await admin.PostAsync($"/api/workflows/{id}/webhooks/hook/token", null, _ct)).Content.ReadFromJsonAsync<JsonObject>(_ct);
        (await factory.CreateClient().PostAsJsonAsync(token!["url"]!.GetValue<string>(), new { id = 5 }, _ct)).EnsureSuccessStatusCode();

        (await queue.ReadAsync(_ct)).Body.Should().Be("""{"id":5}""");
    }

    [Theory(DisplayName = "The trigger reports a queue that does not exist"), MemberData(nameof(Brokers))]
    public async Task MissingQueueIsReported(string type)
    {
        TestQueue.Require(type);
        var (admin, id) = await ListenAsync(type, new TestQueue(type), []);
        var status = await UntilAsync(() => StatusAsync(admin, id), s => s["state"]!.GetValue<string>() == "Retrying");
        status["error"]!.GetValue<string>().Should().Contain("does not exist");
    }

    [Fact(DisplayName = "Different messages with the same id all run")]
    public async Task ReusedIdsRun()
    {
        TestQueue.Require("RabbitMQ");
        var queue = await new TestQueue("RabbitMQ").CreateAsync(_ct);
        await queue.SendAsync("""{"id":1}""", _ct, "same");
        await queue.SendAsync("""{"id":2}""", _ct, "same");
        await queue.SendAsync("""{"id":2}""", _ct, "same");
        var (admin, id) = await ListenAsync("RabbitMQ", queue, []);
        (await RunsAsync(admin, id, 3)).Should().HaveCount(3);
    }

    [Theory(DisplayName = "Broken queue settings are refused")]
    [InlineData("RabbitMQ", "http://localhost", "amqp://")]
    [InlineData("Kafka", "Username=reef", "server")]
    [InlineData("Kafka", "Servers=localhost:9092;plugin.library.paths=/tmp/evil.so", "Remove")]
    public async Task BrokenSettingsAreRefused(string type, string settings, string hint)
    {
        var admin = await factory.CreateAdminClientAsync();
        var response = await admin.PostAsJsonAsync("/api/connections", new { name = $"Bad {Guid.NewGuid():N}", type, connectionString = settings, isActive = true, tags = "", hash = "" }, _ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["message"]!.GetValue<string>().Should().Contain(hint);
    }
}
