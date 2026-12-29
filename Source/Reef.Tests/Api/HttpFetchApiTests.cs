using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class HttpFetchApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<(HttpStatusCode Status, JsonNode Body)> TestAsync(JsonObject settings, JsonObject config, params JsonNode[] rows)
    {
        var client = await factory.CreateAdminClientAsync();
        config["From"] = "Http";
        config["Settings"] = settings;
        var id = await TestWorkflows.CreateChainAsync(client, TestWorkflows.Node("api", "fetch", config));
        var test = await client.PostAsJsonAsync($"/api/workflows/{id}/nodes/api/test", new JsonArray(rows), _ct);
        return (test.StatusCode, JsonNode.Parse(await test.Content.ReadAsStringAsync(_ct))!);
    }

    private static int[] Ids((HttpStatusCode Status, JsonNode Body) test)
    {
        test.Status.Should().Be(HttpStatusCode.OK, test.Body.ToJsonString());
        return [.. test.Body["outputs"]!["main"]!["items"]!.AsArray().Select(i => i!["id"]!.GetValue<int>())];
    }

    [Theory]
    [InlineData("Page", "page", "1,2,3,4")]
    [InlineData("Offset", "skip", "0,2,4,5")]
    public async Task CountedPagesStopAtTheFirstEmptyPage(string type, string parameter, string expected)
    {
        using var api = new MockHttpServer();
        var asked = new List<string>();
        api.Handle = (request, _) =>
        {
            var value = int.Parse(request.QueryString[parameter]!);
            asked.Add(request.QueryString[parameter]!);
            request.QueryString["limit"].Should().Be("2");
            var skip = type == "Page" ? (value - 1) * 2 : value;
            return new JsonObject { ["data"] = new JsonArray([.. Enumerable.Range(1, 5).Skip(skip).Take(2).Select(i => (JsonNode)new JsonObject { ["id"] = i })]) }.ToJsonString();
        };

        var test = await TestAsync(new() { ["url"] = api.BaseUrl }, new()
        {
            ["RecordsPath"] = "data",
            ["Pagination"] = new JsonObject { ["Type"] = type, ["PageParam"] = parameter, ["LimitParam"] = "limit", ["Limit"] = 2 }
        });

        Ids(test).Should().Equal(1, 2, 3, 4, 5);
        string.Join(',', asked).Should().Be(expected);
    }

    [Theory]
    [InlineData("", "GET")]
    [InlineData("Body", "POST")]
    public async Task CursorFromTheLastRecordLeadsToTheNextPage(string sendIn, string method)
    {
        using var api = new MockHttpServer();
        api.Handle = (request, _) =>
        {
            var after = sendIn == "Body" ? JsonNode.Parse(api.LastRequestBody!)!["page"]?["after"]?.ToString() : request.QueryString["page.after"];
            return after is null ? """{"data":[{"id":1},{"id":2}],"has_more":true}""" : after == "2" ? """{"data":[{"id":3}],"has_more":false}""" : "[]";
        };

        var test = await TestAsync(new() { ["url"] = api.BaseUrl }, new()
        {
            ["Method"] = method, ["Body"] = """{"filter":"open"}""", ["RecordsPath"] = "data",
            ["Pagination"] = new JsonObject { ["Type"] = "Cursor", ["CursorPath"] = "data.-1.id", ["CursorParam"] = "page.after", ["HasMorePath"] = "has_more", ["SendIn"] = sendIn }
        });

        Ids(test).Should().Equal(1, 2, 3);
        api.RequestCount.Should().Be(2);
        if (sendIn == "Body")
            api.LastRequestBody.Should().Contain("open");
    }

    [Fact]
    public async Task NextUrlOnAnotherHostGetsNoCredentials()
    {
        using var other = new MockHttpServer();
        other.SetResponse(200, """{"data":[{"id":2}]}""");
        using var api = new MockHttpServer();
        api.SetResponse(200, $$"""{"data":[{"id":1}],"next":"{{other.BaseUrl}}more"}""");

        var test = await TestAsync(new() { ["url"] = api.BaseUrl, ["authType"] = "Bearer", ["authToken"] = "secret" }, new()
        {
            ["RecordsPath"] = "data", ["Pagination"] = new JsonObject { ["Type"] = "Link", ["NextLinkPath"] = "next" }
        });

        Ids(test).Should().Equal(1, 2);
        api.LastAuthorizationHeader.Should().Be("Bearer secret");
        other.LastAuthorizationHeader.Should().BeNull();
    }

    [Fact]
    public async Task RepeatedAndCappedPagesWarn()
    {
        using var api = new MockHttpServer();
        api.SetResponse(200, """[{"id":1}]""");
        JsonObject Paged(int max) => new() { ["Pagination"] = new JsonObject { ["Type"] = "Page", ["PageParam"] = "page", ["MaxPages"] = max } };

        var repeated = await TestAsync(new() { ["url"] = api.BaseUrl }, Paged(10));
        var capped = await TestAsync(new() { ["url"] = api.BaseUrl }, Paged(1));

        Ids(repeated).Should().Equal(1);
        repeated.Body["warning"]!.GetValue<string>().Should().Contain("repeats page 1");
        Ids(capped).Should().Equal(1);
        capped.Body["warning"]!.GetValue<string>().Should().Contain("Increase Max pages");
    }

    [Fact]
    public async Task RequestSendsQueryHeadersFormAndBasicCredentials()
    {
        using var api = new MockHttpServer();
        string? query = null, header = null;
        api.Handle = (request, _) =>
        {
            (query, header) = (request.Url!.Query, request.Headers["X-Tenant"]);
            return """{"id":1}""";
        };

        var test = await TestAsync(new()
        {
            ["url"] = api.BaseUrl + "orders?a=1", ["authType"] = "Basic", ["authToken"] = "user:pass", ["contentType"] = "application/x-www-form-urlencoded",
            ["query"] = new JsonArray(new JsonObject { ["name"] = "customer", ["value"] = "{{ json.name }}" }, new JsonObject { ["name"] = "limit", ["value"] = 5 }),
            ["headerList"] = new JsonArray(new JsonObject { ["name"] = "X-Tenant", ["value"] = "{{ json.tenant }}" })
        }, new() { ["Method"] = "POST", ["Body"] = "state=open" }, new JsonObject { ["name"] = "A & B", ["tenant"] = "north" });

        Ids(test).Should().Equal(1);
        query.Should().Be("?a=1&customer=A%20%26%20B&limit=5");
        header.Should().Be("north");
        api.LastMethod.Should().Be("POST");
        api.LastRequestBody.Should().Be("state=open");
        api.LastContentTypeHeader.Should().StartWith("application/x-www-form-urlencoded");
        api.LastAuthorizationHeader.Should().Be("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("user:pass")));
    }

    [Fact]
    public async Task FailedRequestShowsWhatTheApiAnswered()
    {
        using var api = new MockHttpServer();
        api.SetResponse(422, """{"error":"customer is unknown"}""");

        var test = await TestAsync(new() { ["url"] = api.BaseUrl }, new() { ["Method"] = "POST" });

        test.Status.Should().Be(HttpStatusCode.BadRequest);
        test.Body["message"]!.GetValue<string>().Should().Contain("422").And.Contain("customer is unknown");
        api.LastMethod.Should().Be("POST");
    }

    [Fact]
    public async Task OldPaginationJsonReadsAsFields()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await TestWorkflows.CreateChainAsync(client, TestWorkflows.Node("api", "fetch", new() { ["From"] = "Http", ["Settings"] = new JsonObject { ["url"] = "http://localhost" } }));
        await using (var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False"))
        {
            await db.OpenAsync(_ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = """UPDATE Workflows SET DocumentJson = json_set(DocumentJson, '$.nodes[1].config.Paginate', json('true'), '$.nodes[1].config.Pagination', '{"type":"Page","pageParam":"p"}') WHERE Ulid = @id""";
            cmd.Parameters.AddWithValue("@id", id);
            (await cmd.ExecuteNonQueryAsync(_ct)).Should().Be(1);
        }

        var config = (await client.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!["nodes"]![1]!["config"]!.AsObject();

        config.ContainsKey("Paginate").Should().BeFalse();
        JsonNode.DeepEquals(config["Pagination"], JsonNode.Parse("""{"Type":"Page","PageParam":"p","StartPage":0}""")).Should().BeTrue(config.ToJsonString());
    }
}
