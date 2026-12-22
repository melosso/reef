using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class SecretsApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static JsonObject Secret(string host, string value = "s3cret-value", string type = "Bearer", string? keyName = null) =>
        new() { ["name"] = $"Secret {Guid.NewGuid():N}", ["type"] = type, ["value"] = value, ["host"] = host, ["keyName"] = keyName };

    private static JsonObject Fetch(string url, string secretId, JsonObject? settings = null)
    {
        settings ??= new JsonObject();
        settings["url"] = url;
        settings["authType"] = "Secret";
        return TestWorkflows.Node("api", "fetch", new JsonObject { ["From"] = "Http", ["SecretId"] = secretId, ["Settings"] = settings });
    }

    private async Task<string> CreateAsync(HttpClient client, JsonObject secret) =>
        await EmailProfiles.IdOfAsync(await client.PostAsJsonAsync("/api/secrets", secret, _ct));

    [Theory(DisplayName = "Fetch signs in with a saved secret on its own host")]
    [InlineData("Bearer", null, "Bearer s3cret-value")]
    [InlineData("ApiKey", "X-Api-Key", "s3cret-value")]
    [InlineData("ApiKeyQuery", "key", "s3cret-value")]
    public async Task FetchUsesTheSecret(string type, string? keyName, string expected)
    {
        using var api = new MockHttpServer();
        string? sent = null;
        api.Handle = (request, _) =>
        {
            sent = type switch { "Bearer" => request.Headers["Authorization"], "ApiKey" => request.Headers[keyName!], _ => request.QueryString[keyName!] };
            return "[]";
        };
        var client = await factory.CreateAdminClientAsync();
        var workflow = await TestWorkflows.CreateChainAsync(client, Fetch(api.BaseUrl + "orders", await CreateAsync(client, Secret(api.BaseUrl, type: type, keyName: keyName))));

        var run = await TestWorkflows.RunAsync(client, workflow);

        run["status"]!.GetValue<string>().Should().Be("Success", run.ToJsonString());
        sent.Should().Be(expected);
        run.ToJsonString().Should().NotContain("s3cret-value");
        (await client.GetStringAsync($"/api/workflows/{workflow}", _ct)).Should().NotContain("s3cret-value");
    }

    [Fact(DisplayName = "Secret never leaves for another host, also after a redirect or with extra settings")]
    public async Task SecretStaysOnItsHost()
    {
        using var other = new MockHttpServer();
        using var api = new MockHttpServer();
        api.Handle = (_, response) =>
        {
            response.StatusCode = 302;
            response.Headers["Location"] = other.BaseUrl;
            return "";
        };
        var client = await factory.CreateAdminClientAsync();
        var secret = await CreateAsync(client, Secret(api.BaseUrl, type: "ApiKey", keyName: "X-Api-Key"));
        var direct = await TestWorkflows.CreateChainAsync(client, Fetch(other.BaseUrl, secret, new JsonObject { ["allowedHost"] = other.BaseUrl.TrimEnd('/') }));
        var redirected = await TestWorkflows.CreateChainAsync(client, Fetch(api.BaseUrl, secret));

        var run = await TestWorkflows.RunAsync(client, direct);
        var second = await TestWorkflows.RunAsync(client, redirected);

        run["errorMessage"]!.GetValue<string>().Should().Contain("may only be sent to");
        second["status"]!.GetValue<string>().Should().Be("Failed");
        api.RequestCount.Should().BePositive();
        other.RequestCount.Should().Be(0);
    }

    [Fact]
    public async Task ResponsesNeverContainTheValue()
    {
        var client = await factory.CreateAdminClientAsync();
        var secret = Secret("api.example.com");
        var id = await CreateAsync(client, secret);

        var single = (await client.GetFromJsonAsync<JsonObject>($"/api/secrets/{id}", _ct))!;
        single["value"]!.GetValue<string>().Should().BeEmpty();
        single["host"]!.GetValue<string>().Should().Be("https://api.example.com");
        (await client.GetStringAsync("/api/secrets", _ct)).Should().NotContain("s3cret-value").And.NotContain("PWENC");
        (await factory.CreateClient().GetAsync("/api/secrets", _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/secrets", secret, _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ChangingTheHostNeedsTheValueAgain()
    {
        var client = await factory.CreateAdminClientAsync();
        var secret = Secret("api.example.com");
        var id = await CreateAsync(client, secret);
        secret["value"] = "";

        secret["name"] = secret["name"]!.GetValue<string>() + " renamed";
        (await client.PutAsJsonAsync($"/api/secrets/{id}", secret, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        secret["host"] = "evil.example.net";
        var moved = await client.PutAsJsonAsync($"/api/secrets/{id}", secret, _ct);

        moved.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await moved.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]![0]!["field"]!.GetValue<string>().Should().Be("Value");
        (await client.PostAsJsonAsync("/api/secrets", Secret("https://user@api.example.com"), _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UsedSecretsCannotBeDeleted()
    {
        var client = await factory.CreateAdminClientAsync();
        var id = await CreateAsync(client, Secret("api.example.com"));
        var workflow = await TestWorkflows.CreateChainAsync(client, Fetch("https://api.example.com/orders", id));

        (await client.DeleteAsync($"/api/secrets/{id}", _ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.DeleteAsync($"/api/workflows/{workflow}", _ct)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"/api/secrets/{id}", _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
