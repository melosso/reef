using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class RequiredPasswordApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact(DisplayName = "An account must change its password before it can use Reef")]
    public async Task RequiredChange()
    {
        var admin = await factory.CreateAdminClientAsync();
        var name = $"user{Guid.NewGuid():N}"[..16];
        (await admin.PostAsJsonAsync("/api/admin/users", new { username = name, password = "First-Pass-123", role = "User" }, _ct)).EnsureSuccessStatusCode();
        await using var db = new SqliteConnection(factory.Services.GetRequiredService<DatabaseConfig>().ConnectionString);
        await db.ExecuteAsync("UPDATE Users SET PasswordChangeRequired = 1 WHERE Username = @name", new { name });

        var user = await SignInAsync(name, "First-Pass-123");
        var refused = await user.GetAsync("/api/workflows", _ct);
        var change = await user.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = "First-Pass-123", newPassword = "Second-Pass-123" }, _ct);

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await refused.Content.ReadFromJsonAsync<JsonObject>(_ct))!["passwordChangeRequired"]!.GetValue<bool>().Should().BeTrue();
        change.StatusCode.Should().Be(HttpStatusCode.OK, await change.Content.ReadAsStringAsync(_ct));
        (await (await SignInAsync(name, "Second-Pass-123")).GetAsync("/api/workflows", _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<HttpClient> SignInAsync(string username, string password)
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password }, _ct);
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>());
        return client;
    }
}
