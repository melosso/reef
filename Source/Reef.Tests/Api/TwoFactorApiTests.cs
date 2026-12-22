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

    private async Task<(HttpClient Client, string Name, string Secret)> UserWithAuthenticatorAsync()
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
        return (user, name, secret);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RememberMeOnlyTakesEffectAfterVerification(bool rememberMe)
    {
        var (_, username, secret) = await UserWithAuthenticatorAsync();
        using var browser = factory.CreateClient();
        using var login = await browser.PostAsJsonAsync("/api/auth/login", new { username, password = Password, rememberMe }, _ct);
        login.Headers.Contains("Set-Cookie").Should().BeFalse();
        var mfaSessionId = (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["mfaSessionId"]!.GetValue<string>();
        var code = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp();
        using var verified = await browser.PostAsJsonAsync("/api/auth/mfa", new { mfaSessionId, code }, _ct);
        verified.EnsureSuccessStatusCode();
        var cookie = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(verified.Headers.GetValues("Set-Cookie").Single());
        cookie.Expires.HasValue.Should().Be(rememberMe);
    }

    private async Task<string> MfaSessionAsync(HttpClient browser, string username)
    {
        using var login = await browser.PostAsJsonAsync("/api/auth/login", new { username, password = Password }, _ct);
        return (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["mfaSessionId"]!.GetValue<string>();
    }

    [Fact]
    public async Task WrongCodeKeepsTheSessionAndACodeWorksOnce()
    {
        var (_, username, secret) = await UserWithAuthenticatorAsync();
        using var browser = factory.CreateClient();
        var mfaSessionId = await MfaSessionAsync(browser, username);
        var code = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp();

        (await browser.PostAsJsonAsync("/api/auth/mfa", new { mfaSessionId, code = "WRONG1" }, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await browser.PostAsJsonAsync("/api/auth/mfa", new { mfaSessionId, code }, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await browser.PostAsJsonAsync("/api/auth/mfa", new { mfaSessionId, code }, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact(DisplayName = "Five wrong codes block the account even after a new password sign-in")]
    public async Task WrongCodesAddUpAcrossSessions()
    {
        var (_, username, secret) = await UserWithAuthenticatorAsync();
        using var browser = factory.CreateClient();
        for (var i = 0; i < 5; i++)
            (await browser.PostAsJsonAsync("/api/auth/mfa", new { mfaSessionId = await MfaSessionAsync(browser, username), code = "WRONG1" }, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var code = new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp();
        (await browser.PostAsJsonAsync("/api/auth/mfa", new { mfaSessionId = await MfaSessionAsync(browser, username), code }, _ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task EmailCodesAreLimitedPerAccount()
    {
        var (user, username, _) = await UserWithAuthenticatorAsync();
        (await user.PostAsJsonAsync("/api/account/mfa/disable", new { password = Password }, _ct)).EnsureSuccessStatusCode();
        await using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(factory.DataFolder, "Reef.db")}"))
            await Dapper.SqlMapper.ExecuteAsync(db, "UPDATE Users SET MfaEnabled = 1, MfaMethod = 'email' WHERE Username = @username", new { username });
        using var browser = factory.CreateClient();
        var mfaSessionId = await MfaSessionAsync(browser, username);

        for (var i = 0; i < 4; i++)
            (await browser.PostAsJsonAsync("/api/auth/resend-otp", new { mfaSessionId }, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await browser.PostAsJsonAsync("/api/auth/resend-otp", new { mfaSessionId }, _ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await browser.PostAsJsonAsync("/api/auth/login", new { username, password = Password }, _ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    private async Task<bool> IsOnAsync(HttpClient user) =>
        (await user.GetFromJsonAsync<JsonObject>("/api/account/profile", _ct))!["mfaEnabled"]!.GetValue<bool>();

    [Fact]
    public async Task TurningOffTwoFactorNeedsThePassword()
    {
        var (user, _, _) = await UserWithAuthenticatorAsync();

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
        var (user, _, _) = await UserWithAuthenticatorAsync();

        var response = await user.PostAsJsonAsync("/api/account/mfa/email/enable", new { }, _ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(_ct)).Should().Contain("Disable the authenticator app first");
    }
}
