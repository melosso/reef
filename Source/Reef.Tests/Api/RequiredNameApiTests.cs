using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class RequiredNameApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/connections", """{ "name": " ", "type": "Sqlite", "connectionString": "", "hash": "" }""")]
    [InlineData("/api/destinations", """{ "name": " " }""")]
    [InlineData("/api/templates", """{ "name": " " }""")]
    [InlineData("/api/jobs", """{ "name": " " }""")]
    public async Task BlankNameIsRejectedWithAFieldError(string route, string body)
    {
        var admin = await factory.CreateAdminClientAsync();

        var response = await admin.PostAsync(route, new StringContent(body, System.Text.Encoding.UTF8, "application/json"), _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]![0]!["field"]!.GetValue<string>().Should().Be("Name");
    }

    [Theory]
    [InlineData("/api/connections", """{ "name": "$", "type": "Sqlite", "connectionString": "Data Source=x.db", "hash": "" }""")]
    [InlineData("/api/secrets", """{ "name": "$", "type": "Bearer", "value": "v", "host": "api.example.com" }""")]
    [InlineData("/api/destinations", """{ "name": "$" }""")]
    [InlineData("/api/templates", """{ "name": "$" }""")]
    [InlineData("/api/jobs", """{ "name": "$" }""")]
    [InlineData("/api/workflows", """{ "name": "$", "nodes": [], "edges": [] }""")]
    public async Task VeryLongNameIsRejectedWithAFieldError(string route, string body)
    {
        var admin = await factory.CreateAdminClientAsync();

        var response = await admin.PostAsync(route, new StringContent(body.Replace("$", new string('W', 201)), System.Text.Encoding.UTF8, "application/json"), _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]!.AsArray().Single(e => e!["field"]?.GetValue<string>() == "Name");
        error!["message"]!.GetValue<string>().Should().Contain("at most 200 characters");
    }

    [Fact]
    public async Task BodyWithoutRequiredMembersIsABadRequest()
    {
        var admin = await factory.CreateAdminClientAsync();

        var response = await admin.PostAsync("/api/connections", new StringContent("""{ "name": "Shop" }""", System.Text.Encoding.UTF8, "application/json"), _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
