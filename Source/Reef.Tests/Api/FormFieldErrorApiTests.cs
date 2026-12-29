using System.Text.Json.Nodes;
using FluentAssertions;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class FormFieldErrorApiTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory(DisplayName = "A refused form names the field to correct")]
    [InlineData("POST", "/api/admin/users", """{"username":"","password":"First-Pass-123","role":"User"}""", "Username")]
    [InlineData("POST", "/api/admin/users", """{"username":"fielduser","password":"abc","role":"User"}""", "Password")]
    [InlineData("POST", "/api/admin/api-keys", """{"name":""}""", "Name")]
    [InlineData("PUT", "/api/admin/oidc-settings", """{"name":"Pocket ID","authority":"nowhere","clientId":"reef"}""", "Authority")]
    [InlineData("PUT", "/api/admin/oidc-settings", """{"name":"Pocket ID","authority":"https://idp.example.com","clientId":""}""", "ClientId")]
    [InlineData("PUT", "/api/account/profile", """{"email":"nobody"}""", "Email")]
    [InlineData("POST", "/api/auth/change-password", """{"currentPassword":"wrong","newPassword":"Second-Pass-123"}""", "CurrentPassword")]
    public async Task RefusedFormNamesField(string method, string url, string body, string field)
    {
        var client = await factory.CreateAdminClientAsync();
        using var request = new HttpRequestMessage(new(method), url) { Content = JsonContent.Create(JsonNode.Parse(body)) };

        var response = await client.SendAsync(request, _ct);

        ((int)response.StatusCode).Should().BeInRange(400, 409);
        var errors = (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]!.AsArray();
        errors.Should().ContainSingle().Which!["field"]!.GetValue<string>().Should().Be(field);
        errors[0]!["message"]!.GetValue<string>().Should().NotBeEmpty();
    }

    [Fact(DisplayName = "A taken username names the username field")]
    public async Task TakenUsernameNamesField()
    {
        var client = await factory.CreateAdminClientAsync();
        var user = new { username = $"user{Guid.NewGuid():N}"[..16], password = "First-Pass-123", role = "User" };
        (await client.PostAsJsonAsync("/api/admin/users", user, _ct)).EnsureSuccessStatusCode();

        var again = await client.PostAsJsonAsync("/api/admin/users", user, _ct);

        (await again.Content.ReadFromJsonAsync<JsonObject>(_ct))!["errors"]![0]!["field"]!.GetValue<string>().Should().Be("Username");
    }
}
