using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Reef.Tests.Templates;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class DestinationSecretMaskingTests(ReefApiFactory factory)
{
    private const string Password = "Secret-Pass-123";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private sealed record Captured(Dictionary<string, string> Headers);

    private static MockHttpServer Server(Captured captured)
    {
        var server = new MockHttpServer();
        server.Handle = (request, _) =>
        {
            foreach (var key in request.Headers.AllKeys)
                captured.Headers[key!] = request.Headers[key]!;
            return "ok";
        };
        return server;
    }

    private async Task<HttpClient> CreateUserAsync()
    {
        var admin = await factory.CreateAdminClientAsync();
        var name = $"user{Guid.NewGuid():N}"[..16];
        (await admin.PostAsJsonAsync("/api/admin/users", new { username = name, password = Password, role = "User" }, _ct)).EnsureSuccessStatusCode();

        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = name, password = Password }, _ct);
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<string> CreateHttpDestinationAsync(HttpClient client, string url, string headerValue)
    {
        var config = JsonSerializer.Serialize(new
        {
            Url = url,
            AuthType = "ApiKey",
            AuthToken = "token-value",
            Headers = new Dictionary<string, string> { ["X-Api-Key"] = headerValue },
            CustomProperties = new Dictionary<string, string> { ["tenant"] = "600" }
        });
        var created = await client.PostAsJsonAsync("/api/destinations",
            new { name = $"Hook {Guid.NewGuid():N}", type = "Http", configurationJson = config, isActive = true }, _ct);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!["id"]!.GetValue<string>();
    }

    private async Task<string?> ScalarAsync(string sql)
    {
        await using var db = new SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")};Pooling=False");
        await db.OpenAsync(_ct);
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        return (string?)await command.ExecuteScalarAsync(_ct);
    }

    [Fact]
    public async Task HeaderValuesAreMaskedInTheApiButStillReachTheTarget()
    {
        var admin = await factory.CreateAdminClientAsync();
        var user = await CreateUserAsync();
        var captured = new Captured(new(StringComparer.OrdinalIgnoreCase));
        using var server = Server(captured);

        var id = await CreateHttpDestinationAsync(admin, server.BaseUrl + "collect", "sk_live_1");

        foreach (var client in new[] { admin, user })
        {
            var single = await client.GetFromJsonAsync<JsonObject>($"/api/destinations/{id}", _ct);
            single!["configurationJson"]!.GetValue<string>().Should().Contain("\"X-Api-Key\":\"[SECRET]\"");
            single["configurationJson"]!.GetValue<string>().Should().Contain("\"tenant\":\"[SECRET]\"");

            var all = await client.GetFromJsonAsync<JsonArray>("/api/destinations", _ct);
            all!.First(d => d!["id"]!.GetValue<string>() == id)!["configurationJson"]!.GetValue<string>()
                .Should().Contain("[SECRET]");
        }

        var test = await admin.PostAsJsonAsync($"/api/destinations/{id}/test?expectedUrl={Uri.EscapeDataString(server.BaseUrl + "collect")}", new { }, _ct);
        var testBody = await test.Content.ReadAsStringAsync(_ct);
        test.StatusCode.Should().Be(HttpStatusCode.OK, testBody);
        captured.Headers["X-Api-Key"].Should().Be("sk_live_1");
    }

    [Fact]
    public async Task SavingAMaskedConfigurationKeepsTheStoredSecrets()
    {
        var admin = await factory.CreateAdminClientAsync();
        var captured = new Captured(new(StringComparer.OrdinalIgnoreCase));
        using var server = Server(captured);
        var url = server.BaseUrl + "collect";
        var id = await CreateHttpDestinationAsync(admin, url, "sk_live_2");

        var masked = (await admin.GetFromJsonAsync<JsonObject>($"/api/destinations/{id}", _ct))!;
        var save = await admin.PutAsJsonAsync($"/api/destinations/{id}", new
        {
            id,
            name = masked["name"]!.GetValue<string>() + " renamed",
            type = "Http",
            description = "",
            configurationJson = masked["configurationJson"]!.GetValue<string>(),
            isActive = true
        }, _ct);
        save.EnsureSuccessStatusCode();

        var test = await admin.PostAsJsonAsync($"/api/destinations/{id}/test?expectedUrl={Uri.EscapeDataString(url)}", new { }, _ct);
        test.StatusCode.Should().Be(HttpStatusCode.OK, await test.Content.ReadAsStringAsync(_ct));
        captured.Headers["X-Api-Key"].Should().Be("sk_live_2");
    }

    [Fact]
    public async Task TestNamesTheTargetBeforeSendingTheSecret()
    {
        var admin = await factory.CreateAdminClientAsync();
        using var server = Server(new Captured(new(StringComparer.OrdinalIgnoreCase)));
        var url = server.BaseUrl + "collect";
        var id = await CreateHttpDestinationAsync(admin, url, "sk_live_3");

        var unconfirmed = await admin.PostAsJsonAsync($"/api/destinations/{id}/test?expectedUrl=http://127.0.0.1:1/elsewhere", new { }, _ct);
        unconfirmed.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var result = (await unconfirmed.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        result["targetUrl"]!.GetValue<string>().Should().Be(url);
        result["message"]!.GetValue<string>().Should().Contain(url);
    }

    [Fact]
    public async Task EndpointHeadersAreEncryptedAtRestAndMasked()
    {
        var admin = await factory.CreateAdminClientAsync();
        var id = await CreateHttpDestinationAsync(admin, "https://example.test/hook", "sk_live_4");

        var headers = """{"X-Tenant":"600","X-Api-Key":"sk_live_endpoint"}""";
        var created = await admin.PostAsJsonAsync($"/api/destinations/{id}/endpoints",
            new { name = "Collect", extraHeaders = headers }, _ct);
        created.EnsureSuccessStatusCode();
        var endpoint = (await created.Content.ReadFromJsonAsync<JsonObject>(_ct))!;
        var endpointId = endpoint["id"]!.GetValue<string>();
        endpoint["extraHeaders"]!.GetValue<string>().Should().Contain("[SECRET]");

        var stored = await ScalarAsync($"SELECT ExtraHeaders FROM DestinationEndpoints WHERE Id = (SELECT Id FROM DestinationEndpoints WHERE Ulid = '{endpointId}')");
        stored.Should().Contain("PWENC:").And.NotContain("[SECRET]");

        var masked = (await admin.GetFromJsonAsync<JsonArray>($"/api/destinations/{id}/endpoints", _ct))!
            .First(e => e!["id"]!.GetValue<string>() == endpointId)!["extraHeaders"]!.GetValue<string>();
        masked.Should().Contain("\"X-Api-Key\":\"[SECRET]\"");

        (await admin.PutAsJsonAsync($"/api/destinations/{id}/endpoints/{endpointId}",
            new { id = endpointId, destinationId = id, name = "Collect renamed", extraHeaders = masked }, _ct))
            .EnsureSuccessStatusCode();

        var after = await ScalarAsync($"SELECT ExtraHeaders FROM DestinationEndpoints WHERE Ulid = '{endpointId}'");
        after.Should().Contain("PWENC:").And.NotContain("[SECRET]");
    }

    [Fact]
    public async Task WorkflowHeaderValuesAreMaskedAndSurviveASave()
    {
        var admin = await factory.CreateAdminClientAsync();
        var captured = new Captured(new(StringComparer.OrdinalIgnoreCase));
        using var server = Server(captured);
        var config = new JsonObject
        {
            ["From"] = "Http",
            ["Settings"] = new JsonObject
            {
                ["url"] = server.BaseUrl + "collect",
                ["headers"] = new JsonObject { ["X-Api-Key"] = "sk_live_workflow" }
            }
        };
        var id = await TestWorkflows.CreateChainAsync(admin, TestWorkflows.Node("f1", "fetch", config));

        var document = (await admin.GetFromJsonAsync<JsonObject>($"/api/workflows/{id}", _ct))!;
        var settings = document["nodes"]!.AsArray().First(n => n!["id"]!.GetValue<string>() == "f1")!["config"]!["Settings"]!;
        settings["headers"]!["X-Api-Key"]!.GetValue<string>().Should().Be("[SECRET]");

        document["name"] = document["name"]!.GetValue<string>() + " renamed";
        (await admin.PutAsJsonAsync($"/api/workflows/{id}", document, _ct)).EnsureSuccessStatusCode();

        await TestWorkflows.RunAsync(admin, id);
        captured.Headers["X-Api-Key"].Should().Be("sk_live_workflow");
    }
}
