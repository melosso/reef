using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using FluentAssertions;
using OtpNet;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class TwoFactorApiTests(ReefApiFactory factory)
{
    private const string Password = "Secret-Pass-123";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private async Task<HttpClient> UserWithAuthenticatorAsync()
    {
        var admin = await factory.CreateAdminClientAsync();
        var name = $"user{Guid.NewGuid():N}"[..16];
        (await admin.PostAsJsonAsync("/api/admin/users", new { username = name, password = Password, role = "User" }, _ct)).EnsureSuccessStatusCode();
        var user = factory.CreateClient();
        var login = await user.PostAsJsonAsync("/api/auth/login", new { username = name, password = Password }, _ct);
        var token = (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>();
        user.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await user.PutAsJsonAsync("/api/account/profile", new { displayName = name, email = $"{name}@example.com" }, _ct)).EnsureSuccessStatusCode();

        var setup = await user.PostAsJsonAsync("/api/account/mfa/totp/setup", new { }, _ct);
        var secret = (await setup.Content.ReadFromJsonAsync<JsonObject>(_ct))!["secretBase32"]!.GetValue<string>();
        var code = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp();
        (await user.PostAsJsonAsync("/api/account/mfa/totp/confirm", new { code }, _ct)).EnsureSuccessStatusCode();
        return user;
    }

    private async Task<bool> IsOnAsync(HttpClient user) =>
        (await user.GetFromJsonAsync<JsonObject>("/api/account/profile", _ct))!["mfaEnabled"]!.GetValue<bool>();

    [Fact]
    public async Task TurningOffTwoFactorNeedsThePassword()
    {
        var user = await UserWithAuthenticatorAsync();

        (await user.PostAsJsonAsync("/api/account/mfa/disable", new { password = "wrong" }, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await user.PostAsJsonAsync("/api/account/mfa/disable", new { }, _ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await user.DeleteAsync("/api/account/mfa", _ct)).IsSuccessStatusCode.Should().BeFalse();
        (await IsOnAsync(user)).Should().BeTrue();

        (await user.PostAsJsonAsync("/api/account/mfa/disable", new { password = Password }, _ct)).EnsureSuccessStatusCode();
        (await IsOnAsync(user)).Should().BeFalse();
    }

    [Fact]
    public async Task AnActiveMethodCannotBeSwappedWithoutTurningItOff()
    {
        var user = await UserWithAuthenticatorAsync();

        var response = await user.PostAsJsonAsync("/api/account/mfa/email/enable", new { }, _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("Disable the authenticator app first");
    }
}
