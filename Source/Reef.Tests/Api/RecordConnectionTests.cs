using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using static Reef.Tests.Api.TestWorkflows;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public sealed class RecordConnectionTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private const string Settings = "Url=https://example.test/app;Table=orders;Token=sample-token";

    [Fact]
    public async Task PublicTrailBaseViewWithoutCursorsUsesOffsets()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections", new
        {
            name = $"View {Guid.NewGuid():N}",
            type = "TrailBase",
            connectionString = "Url=\"https://example.test/app\";Table=\"public_orders\";Token=\"\"",
            hash = ""
        }, _ct));
        var workflow = await CreateChainAsync(client, Node("read", "query",
            new JsonObject { ["ConnectionId"] = id, ["Query"] = "SELECT * FROM public_orders" }));

        var run = await RunAsync(client, workflow);

        run["status"]!.ToString().Should().Be("Success", run.ToJsonString());
        NodeRun(run, "read")!["rowCount"]!.GetValue<int>().Should().Be(2);
    }

    [Theory]
    [InlineData("Baseport")]
    [InlineData("TrailBase")]
    public async Task SavedConnectionReadsPagesAndWritesFilteredRows(string type)
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/connections",
            new { name = $"{type} {Guid.NewGuid():N}", type, connectionString = Settings, hash = "" }, _ct));

        var stored = await client.GetFromJsonAsync<JsonObject>($"/api/connections/{id}", _ct);
        stored!["connectionString"]!.ToString().Should().BeEmpty();
        stored["type"]!.ToString().Should().Be(type);
        var test = await client.PostAsJsonAsync("/api/connections/test", new { type, connectionId = id, connectionString = "" }, _ct);
        var result = await test.Content.ReadFromJsonAsync<JsonObject>(_ct);
        result!["success"]!.GetValue<bool>().Should().BeTrue(result.ToJsonString());

        factory.Records.Created.Clear();
        var query = "SELECT name, sum(price) AS total, max(later) AS flag FROM records WHERE name = 'O''Brien'";
        var workflow = await CreateChainAsync(client,
            Node("read", "query", new JsonObject { ["ConnectionId"] = id, ["Query"] = query }),
            Node("save", "write", new JsonObject { ["ConnectionId"] = id, ["To"] = "Database", ["Table"] = "orders", ["Load"] = "Insert" }));
        var run = await RunAsync(client, workflow);
        run["status"]!.ToString().Should().Be("Success", run.ToJsonString());
        var row = factory.Records.Created.Should().ContainSingle().Which;
        row["name"]!.ToString().Should().Be("O'Brien");
        row["total"]!.GetValue<int>().Should().Be(30);
        row["flag"]!.GetValue<int>().Should().Be(1);

        var replace = await CreateChainAsync(client,
            Node("read", "query", new JsonObject { ["ConnectionId"] = id, ["Query"] = "SELECT * FROM orders" }),
            Node("replace", "write", new JsonObject { ["ConnectionId"] = id, ["To"] = "Database", ["Table"] = "orders", ["Load"] = "FullReplace" }));
        var failed = await RunAsync(client, replace);
        failed["status"]!.ToString().Should().Be("Failed");
        failed.ToJsonString().Should().Contain("Insert new only");
        factory.Records.Created.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Baseport")]
    [InlineData("TrailBase")]
    public async Task TestDoesNotExposeRemoteErrorsOrTokens(string type)
    {
        var client = await factory.CreateAdminClientAsync();
        var test = await client.PostAsJsonAsync("/api/connections/test",
            new { type, connectionString = Settings.Replace("sample-token", "secret-token") }, _ct);
        var result = await test.Content.ReadFromJsonAsync<JsonObject>(_ct);
        result!["success"]!.GetValue<bool>().Should().BeFalse();
        result.ToJsonString().Should().Contain("401").And.NotContain("Private error").And.NotContain("secret-token");
    }

    [Theory]
    [InlineData("Baseport", "Url=https://example.test;Table=orders")]
    [InlineData("TrailBase", "Url=https://example.test;Table=../private")]
    [InlineData("TrailBase", "Url=http://169.254.169.254;Table=orders")]
    [InlineData("Baseport", "Url=https://example.test?token=secret;Table=orders;Token=secret")]
    public async Task RejectsInvalidSettingsBeforeSaving(string type, string connectionString)
    {
        var client = await factory.CreateAdminClientAsync();
        var response = await client.PostAsJsonAsync("/api/connections",
            new { type, name = "Invalid", connectionString, hash = "" }, _ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("ConnectionString").And.NotContain("secret");
    }
}
