using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;

namespace Reef.Tests.Api;

[Collection(ApiCollection.Name)]
public class BrowserSessionTests(ReefApiFactory factory)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private HttpClient Browser() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://reef.example"),
        HandleCookies = false,
        AllowAutoRedirect = false
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyOptedInSessionsPersistAndLogoutRevokesEveryIssuedToken(bool rememberMe)
    {
        var (username, _) = await factory.SeededAdminAsync();
        using var client = Browser();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password = ReefApiFactory.AdminPassword, rememberMe }, _ct);
        login.EnsureSuccessStatusCode();
        var cookie = SetCookieHeaderValue.Parse(login.Headers.GetValues("Set-Cookie").Single());
        cookie.HttpOnly.Should().BeTrue();
        cookie.Secure.Should().BeTrue();
        cookie.SameSite.Should().Be(SameSiteMode.Lax);
        if (rememberMe)
            cookie.Expires.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(7), TimeSpan.FromMinutes(1));
        else
            cookie.Expires.Should().BeNull();

        client.DefaultRequestHeaders.Add("Cookie", $"{cookie.Name}={cookie.Value}");
        (await client.GetAsync("/workflows", _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/workflows", _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var refresh = await client.PostAsync("/api/auth/refresh", null, _ct);
        refresh.EnsureSuccessStatusCode();
        refresh.Headers.Contains("Set-Cookie").Should().BeFalse();
        var tokens = new[] { await Token(login), await Token(refresh) };

        using var other = await factory.CreateAdminClientAsync();
        (await client.PostAsync("/api/auth/logout", null, _ct)).EnsureSuccessStatusCode();
        (await client.PostAsync("/api/auth/refresh", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/workflows", _ct)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        foreach (var token in tokens)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            (await client.GetAsync("/api/workflows", _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.PostAsync("/api/auth/refresh", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        (await other.GetAsync("/api/workflows", _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact(DisplayName = "A reload keeps the session behind a proxy with basic authentication")]
    public async Task RefreshBehindBasicAuthentication()
    {
        var (username, _) = await factory.SeededAdminAsync();
        using var client = Browser();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password = ReefApiFactory.AdminPassword }, _ct);
        login.EnsureSuccessStatusCode();
        var cookie = SetCookieHeaderValue.Parse(login.Headers.GetValues("Set-Cookie").Single());

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", "cHJveHk6cHJveHk=");
        (await client.PostAsync("/api/auth/refresh", null, _ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Add("Cookie", $"{cookie.Name}={cookie.Value}");
        (await client.PostAsync("/api/auth/refresh", null, _ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<string> Token(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>(_ct))!["token"]!.GetValue<string>();
}
