using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Tests.Templates;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

// Runs a release download workflow against a fake GitHub: accepted error responses, split out, wait and errors per row
[Collection(ApiCollection.Name)]
public class ReleaseDownloadWorkflowTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Fetch(string id, string url, params (string Key, JsonNode Value)[] more)
    {
        var config = new JsonObject
        {
            ["From"] = "Http",
            ["Settings"] = new JsonObject { ["url"] = url, ["headers"] = new JsonObject { ["User-Agent"] = "reef-release-check" } }
        };
        foreach (var (key, value) in more)
            config[key] = value;
        return Node(id, "fetch", config);
    }

    private static JsonArray Items(JsonObject run, string id, string port = "main") =>
        JsonNode.Parse(NodeRun(run, id)!["outputSampleJson"]!.GetValue<string>())![port]!["items"]!.AsArray();

    [Fact(DisplayName = "Downloads one file per project and skips projects without a release")]
    public async Task ReleasesDownloadPerProject()
    {
        using var github = new MockHttpServer();
        var requests = new ConcurrentQueue<string>();
        var agents = new ConcurrentBag<string?>();
        github.Handle = (request, response) =>
        {
            var path = request.Url!.AbsolutePath;
            requests.Enqueue(path);
            agents.Add(request.UserAgent);
            response.ContentType = path.StartsWith("/download") ? "application/octet-stream" : "application/json";
            if (path == "/users/acme/repos")
                return """[{"name":"reef"},{"name":"empty"},{"name":"portway"}]""";
            if (path.StartsWith("/download"))
                return $"binary of {path}";
            if (path.Contains("/empty/"))
            {
                response.StatusCode = 404;
                return """{"message":"Not Found"}""";
            }
            var name = path.Split('/')[3];
            return $$"""{"tag_name":"v1","assets":[{"name":"{{name}}_x64.zip","browser_download_url":"{{github.BaseUrl}}download/{{name}}_x64.zip"}]}""";
        };
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateChainAsync(client,
            Fetch("repos", $"{github.BaseUrl}users/acme/repos"),
            Fetch("release", github.BaseUrl + "repos/acme/{{ json.name }}/releases/latest", ("RunPerRow", true), ("NeverError", true)),
            Node("assets", "splitout", new JsonObject { ["Field"] = "assets", ["Include"] = "Selected", ["IncludeFields"] = "tag_name", ["DestinationField"] = "asset" }),
            Node("pause", "wait", new JsonObject { ["Amount"] = 0.2, ["Unit"] = "Seconds" }),
            Fetch("download", "{{ json.asset.browser_download_url }}", ("RunPerRow", true), ("Response", "File"), ("FullResponse", true)));

        var run = await RunAsync(client, id);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        Items(run, "release").Should().HaveCount(3, "a 404 is returned as a normal response");
        Items(run, "assets").Select(i => i!["tag_name"]!.GetValue<string>()).Should().Equal("v1", "v1");
        var pause = NodeRun(run, "pause")!;
        (pause["completedAt"]!.GetValue<DateTime>() - pause["startedAt"]!.GetValue<DateTime>()).TotalMilliseconds.Should().BeGreaterThan(150);
        requests.Where(p => p.StartsWith("/download")).Should().Equal("/download/reef_x64.zip", "/download/portway_x64.zip");
        Items(run, "download").Select(i => i!["statusCode"]!.GetValue<int>()).Should().Equal(200, 200);
        JsonNode.Parse(NodeRun(run, "download")!["outputSampleJson"]!.GetValue<string>())!["main"]!["files"]!.AsArray().Should().HaveCount(2);
        agents.Should().AllBe("reef-release-check");
    }

    [Theory(DisplayName = "One failed row follows the error setting and keeps the others")]
    [InlineData("Fail", "Failed", 0, 0)]
    [InlineData("Continue", "Success", 3, 0)]
    [InlineData("ErrorOutput", "Success", 2, 1)]
    public async Task FailedRowFollowsErrorSetting(string onError, string status, int main, int errors)
    {
        using var api = new MockHttpServer();
        api.Handle = (request, response) =>
        {
            response.ContentType = "application/json";
            if (request.Url!.AbsolutePath == "/list")
                return """[{"id":1},{"id":2},{"id":3}]""";
            response.StatusCode = request.Url.AbsolutePath == "/2" ? 404 : 200;
            return """{"ok":true}""";
        };
        var client = await factory.CreateAdminClientAsync();
        var nodes = new JsonArray(Node("start", "manual"), Fetch("list", $"{api.BaseUrl}list"),
            Fetch("each", api.BaseUrl + "{{ json.id }}", ("RunPerRow", true), ("OnError", onError)), Node("after", "splitout", new JsonObject { ["Field"] = "ok" }));
        var edges = new JsonArray(Edge("start", "list"), Edge("list", "each"));
        if (onError == "ErrorOutput")
            nodes.Add(Node("failed", "splitout", new JsonObject { ["Field"] = "error" }));
        edges.Add(Edge("each", "after"));
        if (onError == "ErrorOutput")
            edges.Add(Edge("each", "failed", "error"));
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/workflows", new JsonObject { ["name"] = $"Rows {Guid.NewGuid():N}", ["nodes"] = nodes, ["edges"] = edges }, _ct));

        var run = await RunAsync(client, id);

        run["status"]!.GetValue<string>().Should().Be(status, run.ToJsonString());
        if (status == "Failed")
            return;
        var each = NodeRun(run, "each")!;
        each["status"]!.GetValue<string>().Should().Be("Warning");
        each["errorMessage"]!.GetValue<string>().Should().StartWith("1 of 3 rows failed, first:").And.Contain("404");
        Items(run, "each").Should().HaveCount(main);
        var failed = onError == "ErrorOutput" ? Items(run, "each", "error") : Items(run, "each");
        failed.Count(i => i!["error"] is not null).Should().Be(1);
        failed.Single(i => i!["error"] is not null)!["id"]!.GetValue<int>().Should().Be(2);
        if (errors > 0)
            NodeRun(run, "failed")!["rowCount"]!.GetValue<int>().Should().Be(errors);
    }

    [Fact]
    public async Task SplitOutReadsTextList()
    {
        var client = await factory.CreateAdminClientAsync();
        var connectionId = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"Split {Guid.NewGuid():N}", type = "Sqlite", connectionString = $"Data Source={Path.Combine(factory.DataFolder, $"split-{Guid.NewGuid():N}.db")}", isActive = true, hash = "" }, _ct));
        var id = await CreateChainAsync(client,
            Node("rows", "query", new JsonObject { ["ConnectionId"] = connectionId, ["Query"] = "SELECT 7 AS OrderId, '[\"a\",\"b\"]' AS Tags" }),
            Node("tags", "splitout", new JsonObject { ["Field"] = "Tags", ["Include"] = "All" }));

        var run = await RunAsync(client, id);

        Items(run, "tags").Select(i => $"{i!["OrderId"]}{i["Tags"]}").Should().Equal("7a", "7b");
    }

    [Theory]
    [InlineData(0, "Seconds")]
    [InlineData(2, "Hours")]
    public async Task WaitRefusesAnAmountOutsideItsRange(double amount, string unit)
    {
        var client = await factory.CreateAdminClientAsync();
        var nodes = new JsonArray(Node("start", "manual"), Node("pause", "wait", new JsonObject { ["Amount"] = amount, ["Unit"] = unit }));
        var created = await client.PostAsJsonAsync("/api/workflows", new JsonObject { ["name"] = $"Wait {Guid.NewGuid():N}", ["nodes"] = nodes, ["edges"] = new JsonArray(Edge("start", "pause")) }, _ct);
        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await created.Content.ReadAsStringAsync(_ct)).Should().Contain("at most 1 hour");
    }

    [Fact]
    public async Task LegacyContinueOnErrorMaps()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateChainAsync(client, Fetch("call", "http://127.0.0.1:1/"));
        await using (var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE Workflows SET DocumentJson = json_set(DocumentJson, '$.nodes[1].config.ContinueOnError', json('true')) WHERE Ulid = @id";
            cmd.Parameters.AddWithValue("@id", id);
            (await cmd.ExecuteNonQueryAsync(_ct)).Should().Be(1);
        }

        var config = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!["nodes"]![1]!["config"]!.AsObject();

        config["OnError"]!.GetValue<string>().Should().Be("Continue");
        config.ContainsKey("ContinueOnError").Should().BeFalse();
    }
}
