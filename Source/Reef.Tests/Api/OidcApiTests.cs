using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Web;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using OtpNet;
using Reef.Tests.Helpers;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class OidcApiTests(ReefApiFactory factory)
{
    private const string Password = "Secret-Pass-123";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private HttpClient Browser() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task ConfigureAsync(FakeIdentityProvider provider, bool enabled) =>
        (await (await factory.CreateAdminClientAsync()).PutAsJsonAsync("/api/admin/oidc-settings",
            new { isEnabled = enabled, name = "Test", authority = provider.Authority, clientId = FakeIdentityProvider.ClientId, scopes = "openid email", usernameClaim = "", emailClaim = "", createAccounts = false }, _ct)).EnsureSuccessStatusCode();

    private async Task<string> StartAsync(HttpClient browser, FakeIdentityProvider provider)
    {
        var query = HttpUtility.ParseQueryString((await browser.GetAsync("/api/auth/oidc/start", _ct)).Headers.Location!.Query);
        provider.Nonce = query["nonce"]!;
        return $"/api/auth/oidc/callback?code=x&state={query["state"]}";
    }

    [Fact(DisplayName = "Single sign-on asks for the second factor of the account")]
    public async Task SingleSignOnAsksForTheSecondFactor()
    {
        await using var provider = await FakeIdentityProvider.StartAsync();
        await ConfigureAsync(provider, true);
        try
        {
            provider.Email = $"user{Guid.NewGuid():N}@example.com";
            var admin = await factory.CreateAdminClientAsync();
            (await admin.PostAsJsonAsync("/api/admin/users", new { username = provider.Email, password = Password, role = "User" }, _ct)).EnsureSuccessStatusCode();

            using var before = Browser();
            var signedIn = await before.GetAsync(await StartAsync(before, provider), _ct);
            signedIn.Headers.Location!.ToString().Should().Be("/workflows");

            var user = factory.CreateClient();
            var login = await user.PostAsJsonAsync("/api/auth/login", new { username = provider.Email, password = Password }, _ct);
            user.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>());
            var setup = await user.PostAsJsonAsync("/api/account/mfa/totp/setup", new { }, _ct);
            var totp = new Totp(Base32Encoding.ToBytes((await setup.Content.ReadFromJsonAsync<JsonObject>(_ct))!["secretBase32"]!.GetValue<string>()));
            (await user.PostAsJsonAsync("/api/account/mfa/totp/confirm", new { code = totp.ComputeTotp() }, _ct)).EnsureSuccessStatusCode();

            using var browser = Browser();
            var challenged = await browser.GetAsync(await StartAsync(browser, provider), _ct);
            challenged.Headers.TryGetValues("Set-Cookie", out var cookies);
            (cookies ?? []).Should().NotContain(c => c.StartsWith("reef_token="));
            var location = challenged.Headers.Location!.ToString();
            location.Should().StartWith("/login?mfa=").And.EndWith("&method=totp");
            var mfaSessionId = HttpUtility.ParseQueryString(location[location.IndexOf('?')..])["mfa"];
            (await browser.PostAsJsonAsync("/api/auth/mfa", new { mfaSessionId, code = totp.ComputeTotp() }, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await ConfigureAsync(provider, false);
        }
    }

    [Fact]
    public async Task CallbackIsRefusedInAnotherBrowser()
    {
        await using var provider = await FakeIdentityProvider.StartAsync();
        await ConfigureAsync(provider, true);
        try
        {
            provider.Email = (await factory.SeededAdminAsync()).Username;
            using var attacker = Browser();
            using var victim = Browser();

            var response = await victim.GetAsync(await StartAsync(attacker, provider), _ct);

            response.Headers.Location!.ToString().Should().Be("/login?sso=failed");
        }
        finally
        {
            await ConfigureAsync(provider, false);
        }
    }
}
